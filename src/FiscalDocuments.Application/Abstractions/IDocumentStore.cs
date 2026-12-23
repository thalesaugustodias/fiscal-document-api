using FiscalDocuments.Application.Documents;
using FiscalDocuments.Application.Messaging;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Abstractions;

public interface IDocumentStore
{
    /// <summary>
    /// Grava documento, XML cifrado e evento de Outbox em uma única transação.
    /// Retorna <c>false</c>, sem gravar nada, se a chave fiscal já existir. A decisão é da restrição única do banco,
    /// portanto é segura para requisições simultâneas.
    /// </summary>
    Task<bool> TryAddAsync(FiscalDocument document, ReadOnlyMemory<byte> originalXml, DocumentProcessedEvent processedEvent, CancellationToken cancellationToken);

    /// <summary>Busca pela chave fiscal, incluindo documentos excluídos logicamente.</summary>
    Task<FiscalDocument?> FindByFiscalKeyAsync(string fiscalKey, CancellationToken cancellationToken);

    /// <summary>Busca para alteração; não retorna documentos excluídos.</summary>
    Task<FiscalDocument?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IDocumentQueries
{
    Task<PagedResult<DocumentListItem>> ListAsync(DocumentFilter filter, CancellationToken cancellationToken);

    Task<DocumentResponse?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<ProcessingSummaryResponse?> GetSummaryAsync(Guid id, CancellationToken cancellationToken);

    Task<byte[]?> GetOriginalXmlAsync(Guid id, CancellationToken cancellationToken);
}

public interface ISummaryStore
{
    /// <summary>Busca o documento, incluindo os excluídos logicamente.</summary>
    Task<FiscalDocument?> FindDocumentAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Grava o resumo e conclui o documento em uma transação. Retorna <c>false</c> se o resumo já existia,
    /// o que torna a reentrega da mesma mensagem inofensiva.
    /// </summary>
    Task<bool> TryCompleteAsync(ProcessingSummary summary, CancellationToken cancellationToken);

    /// <summary>Marca como falho apenas se o documento ainda não foi concluído.</summary>
    Task MarkFailedAsync(Guid id, CancellationToken cancellationToken);
}
