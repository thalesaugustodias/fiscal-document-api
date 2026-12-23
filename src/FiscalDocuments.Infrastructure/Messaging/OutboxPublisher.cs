using System.Text;
using FiscalDocuments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace FiscalDocuments.Infrastructure.Messaging;

/// <summary>
/// Publica os eventos pendentes do Outbox com confirmação do broker. Entrega pelo menos uma vez: uma queda entre
/// a confirmação e o commit republica o evento, e o consumidor idempotente descarta a repetição.
/// </summary>
internal sealed class OutboxPublisher(
    IServiceScopeFactory scopes,
    IOptions<RabbitMqOptions> options,
    TimeProvider clock,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    private const int BatchSize = 50;
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromMinutes(1);

    private readonly Topology _topology = new(options.Value);
    private IConnection? _connection;
    private IChannel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var published = 0;
            try
            {
                published = await PublishBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // Ex.: banco indisponível ou migrações ainda não aplicadas. O serviço segue tentando.
                logger.LogError(exception, "Falha ao processar o Outbox; nova tentativa em {Delay}", options.Value.OutboxPollingInterval);
            }

            if (published < BatchSize)
            {
                await Task.Delay(options.Value.OutboxPollingInterval, clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await DisconnectAsync();
    }

    private async Task<int> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FiscalDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // SKIP LOCKED permite várias instâncias da API sem que duas publiquem a mesma linha.
        var now = clock.GetUtcNow();
        var messages = await db.Outbox.FromSql(
            $"""
            SELECT * FROM outbox_messages
            WHERE published_at IS NULL AND next_attempt_at <= {now}
            ORDER BY next_attempt_at
            LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken);

        var published = 0;
        foreach (var message in messages)
        {
            message.Attempts++;
            try
            {
                await PublishAsync(message, cancellationToken);
                message.PublishedAt = clock.GetUtcNow();
                message.LastError = null;
                published++;
                logger.LogInformation(
                    "Evento {EventId} publicado em {RoutingKey} (correlação {CorrelationId})", message.Id, message.RoutingKey, message.CorrelationId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                var backoff = Backoff(message.Attempts);
                message.LastError = exception.GetType().Name;
                message.NextAttemptAt = clock.GetUtcNow() + backoff;
                logger.LogWarning(
                    exception, "Falha ao publicar o evento {EventId} (tentativa {Attempt}); nova tentativa em {Delay}", message.Id, message.Attempts, backoff);
                await DisconnectAsync();

                // Provável indisponibilidade do broker: as demais mensagens ficam para o próximo ciclo.
                break;
            }
        }

        // Sem cancelamento: eventos já confirmados pelo broker devem ser marcados mesmo durante o desligamento.
        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
        return published;
    }

    private async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var channel = await GetChannelAsync(cancellationToken);
        var properties = new BasicProperties
        {
            MessageId = message.Id.ToString(),
            CorrelationId = message.CorrelationId,
            Type = message.Type,
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent,
            Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds()),
        };

        // Com o rastreamento de confirmações, a chamada só termina após o ack do broker e lança em nack ou
        // mensagem não roteável (mandatory).
        await channel.BasicPublishAsync(
            _topology.Exchange, message.RoutingKey, mandatory: true, properties, Encoding.UTF8.GetBytes(message.Payload), cancellationToken);
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        await DisconnectAsync();
        _connection = await RabbitMqConnector.ConnectAsync(options.Value, "fiscal-documents-outbox", cancellationToken);
        _channel = await _connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
        await _topology.DeclareAsync(_channel, cancellationToken);
        logger.LogInformation("Publicador conectado ao RabbitMQ");
        return _channel;
    }

    private async Task DisconnectAsync()
    {
        var (channel, connection) = (_channel, _connection);
        (_channel, _connection) = (null, null);
        try
        {
            if (channel is not null)
            {
                await channel.DisposeAsync();
            }

            if (connection is not null)
            {
                await connection.DisposeAsync();
            }
        }
        catch (Exception exception)
        {
            // A conexão já está sendo descartada; o erro só interessa para diagnóstico.
            logger.LogDebug(exception, "Erro ao encerrar a conexão com o RabbitMQ");
        }
    }

    private static TimeSpan Backoff(int attempts)
    {
        var delay = TimeSpan.FromSeconds(Math.Pow(2, Math.Min(attempts, 6)));
        return delay < MaxBackoff ? delay : MaxBackoff;
    }
}
