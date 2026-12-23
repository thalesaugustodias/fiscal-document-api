using FiscalDocuments.Domain;
using RabbitMQ.Client;

namespace FiscalDocuments.Infrastructure.Messaging;

/// <summary>
/// exchange (topic) → fila de resumo → [falha temporária] fila de espera com TTL → fila de resumo
///                                   → [falha permanente ou tentativas esgotadas] DLQ
/// </summary>
public sealed class Topology(RabbitMqOptions options)
{
    public const string RetryCountHeader = "x-retry-count";

    public string Exchange => options.Prefix;

    public string SummaryQueue => $"{options.Prefix}.summary";

    public string DeadLetterQueue => $"{options.Prefix}.summary.dlq";

    public static string RoutingKeyFor(DocumentType type) => $"fiscal.document.processed.{type.ToString().ToLowerInvariant()}";

    public TimeSpan RetryDelay(int retry) => options.RetryBaseDelay * Math.Pow(options.RetryBackoffFactor, retry - 1);

    // O atraso faz parte do nome: mudar a configuração cria outra fila em vez de conflitar com a existente.
    public string RetryQueue(int retry) => $"{options.Prefix}.summary.retry.{(long)RetryDelay(retry).TotalMilliseconds}ms";

    /// <summary>Idempotente. Publicador e consumidor a executam, então a ordem de inicialização não importa.</summary>
    public async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            DeadLetterQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" },
            cancellationToken: cancellationToken);

        await channel.QueueDeclareAsync(
            SummaryQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-dead-letter-exchange"] = string.Empty,
                ["x-dead-letter-routing-key"] = DeadLetterQueue,
            },
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(SummaryQueue, Exchange, "fiscal.document.processed.*", cancellationToken: cancellationToken);

        for (var retry = 1; retry <= options.MaxRetries; retry++)
        {
            await channel.QueueDeclareAsync(
                RetryQueue(retry),
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-message-ttl"] = (long)RetryDelay(retry).TotalMilliseconds,
                    ["x-dead-letter-exchange"] = string.Empty,
                    ["x-dead-letter-routing-key"] = SummaryQueue,
                },
                cancellationToken: cancellationToken);
        }
    }
}
