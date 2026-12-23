namespace FiscalDocuments.Infrastructure.Persistence;

/// <summary>Evento gravado na mesma transação do documento e publicado depois pelo <c>OutboxPublisher</c>.</summary>
public sealed class OutboxMessage
{
    public required Guid Id { get; init; }

    public required string Type { get; init; }

    public required string RoutingKey { get; init; }

    public required string Payload { get; init; }

    public required string CorrelationId { get; init; }

    public required DateTimeOffset OccurredAt { get; init; }

    public required DateTimeOffset NextAttemptAt { get; set; }

    public int Attempts { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public string? LastError { get; set; }
}
