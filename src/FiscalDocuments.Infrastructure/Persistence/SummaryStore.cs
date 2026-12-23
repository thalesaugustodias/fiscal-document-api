using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Domain;
using Microsoft.EntityFrameworkCore;

namespace FiscalDocuments.Infrastructure.Persistence;

internal sealed class SummaryStore(FiscalDbContext db) : ISummaryStore
{
    public Task<FiscalDocument?> FindDocumentAsync(Guid id, CancellationToken cancellationToken) =>
        db.Documents.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<bool> TryCompleteAsync(ProcessingSummary summary, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.Summaries.Add(summary);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolationOf(FiscalDbContext.SummaryPrimaryKey))
        {
            db.ChangeTracker.Clear();
            return false;
        }

        // Não altera Version: ela protege edições de usuários, e o status não é editável por eles.
        await db.Documents.IgnoreQueryFilters()
            .Where(d => d.Id == summary.DocumentId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(d => d.Status, ProcessingStatus.Completed).SetProperty(d => d.UpdatedAt, summary.ConsumedAt),
                cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public Task MarkFailedAsync(Guid id, CancellationToken cancellationToken) =>
        db.Documents.IgnoreQueryFilters()
            .Where(d => d.Id == id && d.Status == ProcessingStatus.Received)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Status, ProcessingStatus.Failed), cancellationToken);
}
