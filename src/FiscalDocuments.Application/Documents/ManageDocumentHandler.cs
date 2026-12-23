using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Domain;
using Microsoft.Extensions.Logging;

namespace FiscalDocuments.Application.Documents;

public sealed class ManageDocumentHandler(IDocumentStore store, TimeProvider clock, ILogger<ManageDocumentHandler> logger)
{
    public async Task<DocumentResponse> UpdateAsync(Guid id, UpdateDocumentRequest request, CancellationToken cancellationToken)
    {
        var document = await store.FindForUpdateAsync(id, cancellationToken) ?? throw new DocumentNotFoundException(id);
        document.UpdateAnnotations(request.Notes, request.InternalReference, request.Version, clock.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Anotações do documento {DocumentId} atualizadas para a versão {Version}", id, document.Version);
        return DocumentResponse.From(document);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await store.FindForUpdateAsync(id, cancellationToken) ?? throw new DocumentNotFoundException(id);
        document.Delete(clock.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Documento {DocumentId} excluído logicamente", id);
    }
}
