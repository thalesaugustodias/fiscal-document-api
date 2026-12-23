using System.Text.Json;
using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Application.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FiscalDocuments.Infrastructure.Messaging;

/// <summary>
/// Consome eventos e gera resumos. O ACK só ocorre após o commit no banco. Falhas temporárias passam por filas de
/// espera com backoff exponencial; falhas permanentes e tentativas esgotadas vão para a DLQ.
/// </summary>
internal sealed class SummaryConsumer(
    IServiceScopeFactory scopes,
    IOptions<RabbitMqOptions> options,
    TimeProvider clock,
    ILogger<SummaryConsumer> logger) : BackgroundService
{
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(20);

    private readonly Topology _topology = new(options.Value);
    private int _inFlight;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeUntilDisconnectedAsync(() => failures = 0, stoppingToken);
                logger.LogWarning("Conexão com o RabbitMQ perdida; reconectando");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Não foi possível consumir do RabbitMQ");
            }

            var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures++), options.Value.ReconnectMaxDelay.TotalSeconds));
            await Task.Delay(delay, clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task ConsumeUntilDisconnectedAsync(Action onConnected, CancellationToken stoppingToken)
    {
        await using var connection = await RabbitMqConnector.ConnectAsync(options.Value, "fiscal-documents-worker", stoppingToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true,
                consumerDispatchConcurrency: options.Value.Concurrency),
            stoppingToken);
        await _topology.DeclareAsync(channel, stoppingToken);
        await channel.BasicQosAsync(0, options.Value.PrefetchCount, global: false, stoppingToken);

        // O desligamento para de receber, mas deixa as mensagens em andamento terminarem.
        using var processing = new CancellationTokenSource();
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.ChannelShutdownAsync += (_, _) =>
        {
            disconnected.TrySetResult();
            return Task.CompletedTask;
        };

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.UnregisteredAsync += (_, _) =>
        {
            disconnected.TrySetResult();
            return Task.CompletedTask;
        };
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            Interlocked.Increment(ref _inFlight);
            try
            {
                await HandleDeliveryAsync(channel, delivery, processing.Token);
            }
            catch (Exception exception)
            {
                // Sem ACK, o broker reentrega a mensagem quando o canal fechar; por isso ele é reiniciado.
                logger.LogError(exception, "Falha ao confirmar ou reagendar a mensagem {MessageId}", delivery.BasicProperties.MessageId);
                disconnected.TrySetResult();
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        };

        var consumerTag = await channel.BasicConsumeAsync(_topology.SummaryQueue, autoAck: false, consumer, stoppingToken);
        onConnected();
        logger.LogInformation("Consumindo a fila {Queue}", _topology.SummaryQueue);

        try
        {
            await disconnected.Task.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            if (channel.IsOpen)
            {
                await channel.BasicCancelAsync(consumerTag, noWait: false, CancellationToken.None);
            }

            await DrainAsync();
            throw;
        }
        finally
        {
            await processing.CancelAsync();
        }
    }

    private async Task DrainAsync()
    {
        var deadline = clock.GetUtcNow() + DrainTimeout;
        while (Volatile.Read(ref _inFlight) > 0 && clock.GetUtcNow() < deadline)
        {
            await Task.Delay(50, CancellationToken.None);
        }

        logger.LogInformation("Consumidor encerrado; mensagens em andamento: {InFlight}", Volatile.Read(ref _inFlight));
    }

    private async Task HandleDeliveryAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken cancellationToken)
    {
        using var logScope = logger.BeginScope(new Dictionary<string, object?>
        {
            ["CorrelationId"] = delivery.BasicProperties.CorrelationId,
            ["MessageId"] = delivery.BasicProperties.MessageId,
        });

        DocumentProcessedEvent? processedEvent = null;
        try
        {
            processedEvent = Deserialize(delivery.Body.Span);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<GenerateSummaryHandler>().HandleAsync(processedEvent, cancellationToken);
        }
        catch (InvalidMessageException exception)
        {
            logger.LogError(exception, "Mensagem inválida; enviada à DLQ sem novas tentativas");
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, cancellationToken);
            return;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            await RetryOrDeadLetterAsync(channel, delivery, processedEvent, exception, cancellationToken);
            return;
        }

        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, CancellationToken.None);
    }

    private async Task RetryOrDeadLetterAsync(
        IChannel channel, BasicDeliverEventArgs delivery, DocumentProcessedEvent? processedEvent, Exception exception, CancellationToken cancellationToken)
    {
        var retry = RetryCount(delivery.BasicProperties) + 1;
        if (retry > options.Value.MaxRetries)
        {
            logger.LogError(exception, "Tentativas esgotadas após {Retries} repetições; mensagem enviada à DLQ", options.Value.MaxRetries);
            await MarkFailedAsync(processedEvent, cancellationToken);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, cancellationToken);
            return;
        }

        logger.LogWarning(exception, "Falha temporária; repetição {Retry} em {Delay}", retry, _topology.RetryDelay(retry));
        var properties = new BasicProperties(delivery.BasicProperties)
        {
            DeliveryMode = DeliveryModes.Persistent,
            Headers = new Dictionary<string, object?> { [Topology.RetryCountHeader] = retry },
        };

        // Publica a cópia (com confirmação) antes do ACK: uma queda no meio duplica a mensagem, mas não a perde.
        await channel.BasicPublishAsync(
            exchange: string.Empty, _topology.RetryQueue(retry), mandatory: true, properties, delivery.Body, cancellationToken);
        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, cancellationToken);
    }

    private async Task MarkFailedAsync(DocumentProcessedEvent? processedEvent, CancellationToken cancellationToken)
    {
        if (processedEvent is null)
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ISummaryStore>().MarkFailedAsync(processedEvent.DocumentId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // O status é informativo; a DLQ é o registro confiável e a mensagem deve chegar lá de qualquer forma.
            logger.LogError(exception, "Não foi possível marcar o documento {DocumentId} como falho", processedEvent.DocumentId);
        }
    }

    private static DocumentProcessedEvent Deserialize(ReadOnlySpan<byte> body)
    {
        try
        {
            return JsonSerializer.Deserialize<DocumentProcessedEvent>(body, EventJson.Options)
                ?? throw new InvalidMessageException("O corpo da mensagem é nulo.");
        }
        catch (JsonException exception)
        {
            throw new InvalidMessageException("O corpo da mensagem não é um evento válido.", exception);
        }
    }

    private static int RetryCount(IReadOnlyBasicProperties properties) =>
        properties.Headers?.TryGetValue(Topology.RetryCountHeader, out var value) == true && value is int count ? count : 0;
}
