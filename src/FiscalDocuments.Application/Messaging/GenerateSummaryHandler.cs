using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Domain;
using Microsoft.Extensions.Logging;

namespace FiscalDocuments.Application.Messaging;

public sealed class GenerateSummaryHandler(ISummaryStore store, TimeProvider clock, ILogger<GenerateSummaryHandler> logger)
{
    public async Task HandleAsync(DocumentProcessedEvent processedEvent, CancellationToken cancellationToken)
    {
        if (processedEvent.EventId == Guid.Empty || processedEvent.DocumentId == Guid.Empty)
        {
            throw new InvalidMessageException("O evento não informa eventId ou documentId.");
        }

        if (processedEvent.EventType != DocumentProcessedEvent.TypeName || processedEvent.Version != DocumentProcessedEvent.CurrentVersion)
        {
            throw new InvalidMessageException("Tipo ou versão de evento não suportado.");
        }

        // O Outbox só publica depois do commit; logo, documento inexistente não é uma condição temporária.
        var document = await store.FindDocumentAsync(processedEvent.DocumentId, cancellationToken)
            ?? throw new InvalidMessageException($"O documento {processedEvent.DocumentId} não existe.");

        if (document.IsDeleted)
        {
            logger.LogInformation("Documento {DocumentId} foi excluído antes do consumo; resumo não gerado", document.Id);
            return;
        }

        var summary = ProcessingSummary.Create(document, processedEvent.EventId, clock.GetUtcNow());
        if (await store.TryCompleteAsync(summary, cancellationToken))
        {
            logger.LogInformation("Resumo gerado para o documento {DocumentId} ({DocumentType})", document.Id, document.Type);
        }
        else
        {
            logger.LogInformation("Resumo do documento {DocumentId} já existia; mensagem repetida ignorada", document.Id);
        }
    }
}
