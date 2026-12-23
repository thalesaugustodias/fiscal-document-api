using System.Collections.Concurrent;
using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Domain;

namespace FiscalDocuments.IntegrationTests;

internal sealed class FaultPlan
{
    private readonly ConcurrentDictionary<string, int> _remaining = [];
    private readonly ConcurrentDictionary<Guid, int> _attempts = [];

    public void FailNext(string fiscalKey, int times) => _remaining[fiscalKey] = times;

    public int AttemptsFor(Guid documentId) => _attempts.GetValueOrDefault(documentId);

    public void Apply(FiscalDocument document)
    {
        _attempts.AddOrUpdate(document.Id, 1, (_, count) => count + 1);
        if (_remaining.TryGetValue(document.FiscalKey, out var left) && left > 0)
        {
            _remaining[document.FiscalKey] = left - 1;
            throw new TimeoutException("Falha temporária simulada.");
        }
    }
}

/// <summary>Usa o repositório real e injeta falhas temporárias antes da gravação.</summary>
internal sealed class FaultySummaryStore(ISummaryStore inner, FaultPlan plan) : ISummaryStore
{
    public async Task<FiscalDocument?> FindDocumentAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await inner.FindDocumentAsync(id, cancellationToken);
        if (document is not null)
        {
            plan.Apply(document);
        }

        return document;
    }

    public Task<bool> TryCompleteAsync(ProcessingSummary summary, CancellationToken cancellationToken) => inner.TryCompleteAsync(summary, cancellationToken);

    public Task MarkFailedAsync(Guid id, CancellationToken cancellationToken) => inner.MarkFailedAsync(id, cancellationToken);
}
