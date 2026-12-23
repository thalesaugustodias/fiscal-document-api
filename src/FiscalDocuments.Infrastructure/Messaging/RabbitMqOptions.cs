namespace FiscalDocuments.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    /// <summary>amqp://usuario:senha@host:porta/vhost — contém credencial, nunca registrar em log.</summary>
    public string Uri { get; set; } = string.Empty;

    /// <summary>Prefixo de exchange e filas. Permite isolar ambientes (e testes) no mesmo broker.</summary>
    public string Prefix { get; set; } = "fiscal.documents";

    public ushort PrefetchCount { get; set; } = 16;

    public ushort Concurrency { get; set; } = 4;

    /// <summary>Novas tentativas após a primeira falha, antes da DLQ.</summary>
    public int MaxRetries { get; set; } = 4;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Com os padrões: 5s, 20s, 80s e 320s.</summary>
    public int RetryBackoffFactor { get; set; } = 4;

    public TimeSpan OutboxPollingInterval { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    public bool IsValid() =>
        System.Uri.TryCreate(Uri, UriKind.Absolute, out var uri)
        && uri.Scheme is "amqp" or "amqps"
        && !string.IsNullOrWhiteSpace(Prefix)
        && PrefetchCount > 0
        && Concurrency > 0
        && MaxRetries is >= 0 and <= 10
        && RetryBaseDelay > TimeSpan.Zero
        && RetryBackoffFactor >= 1
        && OutboxPollingInterval > TimeSpan.Zero
        && ReconnectMaxDelay > TimeSpan.Zero;
}
