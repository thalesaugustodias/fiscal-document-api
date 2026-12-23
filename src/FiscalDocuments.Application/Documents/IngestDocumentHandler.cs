using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Application.Messaging;
using FiscalDocuments.Application.Xml;
using FiscalDocuments.Domain;
using Microsoft.Extensions.Logging;

namespace FiscalDocuments.Application.Documents;

public sealed record IngestResult(FiscalDocument Document, bool Created);

public sealed class IngestDocumentHandler(
    FiscalXmlReader reader,
    IDocumentStore store,
    TimeProvider clock,
    ILogger<IngestDocumentHandler> logger)
{
    public async Task<IngestResult> HandleAsync(ReadOnlyMemory<byte> xml, string correlationId, CancellationToken cancellationToken)
    {
        var (parsed, contentHash) = await reader.ReadAsync(xml, cancellationToken);
        var document = FiscalDocument.Create(parsed, contentHash, clock.GetUtcNow());
        var processedEvent = DocumentProcessedEvent.For(document, correlationId);

        if (await store.TryAddAsync(document, xml, processedEvent, cancellationToken))
        {
            logger.LogInformation(
                "Documento {DocumentId} ({DocumentType}) recebido do emitente {IssuerCnpj}",
                document.Id,
                document.Type,
                parsed.Issuer.Masked);
            return new IngestResult(document, Created: true);
        }

        var existing = await store.FindByFiscalKeyAsync(document.FiscalKey, cancellationToken)
            ?? throw new InvalidOperationException("A chave fiscal foi recusada como duplicada, mas o documento não foi encontrado.");

        if (existing.IsDeleted)
        {
            throw new DocumentConflictException("document_deleted", "Este documento já foi recebido e excluído; não é possível reenviá-lo.");
        }

        if (existing.ContentHash != contentHash)
        {
            logger.LogWarning("Conteúdo divergente recebido para o documento {DocumentId}", existing.Id);
            throw new DocumentConflictException(
                "divergent_content",
                $"A chave fiscal já pertence ao documento {existing.Id}, recebido com conteúdo diferente.");
        }

        logger.LogInformation("Reenvio do documento {DocumentId} ignorado", existing.Id);
        return new IngestResult(existing, Created: false);
    }
}
