using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Messaging;

/// <summary>Contrato público do evento. Mudanças incompatíveis exigem uma nova <see cref="Version"/>.</summary>
public sealed record DocumentProcessedEvent(
    Guid EventId,
    string EventType,
    Guid DocumentId,
    string DocumentType,
    DateTimeOffset OccurredAt,
    int Version,
    string CorrelationId)
{
    public const string TypeName = "FiscalDocument.Processed";
    public const int CurrentVersion = 1;

    public static DocumentProcessedEvent For(FiscalDocument document, string correlationId) => new(
        Guid.CreateVersion7(document.ReceivedAt),
        TypeName,
        document.Id,
        document.Type.ToString(),
        document.ReceivedAt,
        CurrentVersion,
        correlationId);
}
