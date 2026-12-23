using System.Linq.Expressions;
using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Application.Documents;
using FiscalDocuments.Domain;
using FiscalDocuments.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace FiscalDocuments.Infrastructure.Persistence;

internal sealed class DocumentQueries(FiscalDbContext db, ContentProtector protector) : IDocumentQueries
{
    public async Task<PagedResult<DocumentListItem>> ListAsync(DocumentFilter filter, CancellationToken cancellationToken)
    {
        var query = db.Documents.AsNoTracking();
        if (filter.IssuedFrom is { } from)
        {
            query = query.Where(d => d.IssuedAt >= from);
        }

        if (filter.IssuedUntil is { } until)
        {
            query = query.Where(d => d.IssuedAt < until);
        }

        if (filter.Cnpj is { } cnpj)
        {
            var value = cnpj.Value;
            query = query.Where(d => d.IssuerCnpj == value || d.RecipientTaxId == value);
        }

        if (filter.Uf is { } uf)
        {
            query = query.Where(d => d.Uf == uf);
        }

        if (filter.Type is { } type)
        {
            query = query.Where(d => d.Type == type);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(d => d.Status == status);
        }

        var total = await query.LongCountAsync(cancellationToken);
        var items = await Sort(query, filter)
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .Select(d => new DocumentListItem(
                d.Id, d.Type, d.IssuerCnpj, d.IssuerName, d.IssuedAt, d.Uf, d.Number, d.Series, d.TotalAmount, d.Status, d.ReceivedAt))
            .ToListAsync(cancellationToken);

        return new PagedResult<DocumentListItem>(items, filter.Page, filter.PageSize, total);
    }

    public async Task<DocumentResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        return document is null ? null : DocumentResponse.From(document);
    }

    public Task<ProcessingSummaryResponse?> GetSummaryAsync(Guid id, CancellationToken cancellationToken) =>
        db.Summaries.AsNoTracking()
            .Where(s => s.DocumentId == id && db.Documents.Any(d => d.Id == id))
            .Select(s => new ProcessingSummaryResponse(
                s.DocumentId, s.EventId, s.DocumentType, s.IssuerCnpj, s.IssuerName, s.IssuedAt, s.TotalAmount, s.Result, s.Text, s.ConsumedAt))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<byte[]?> GetOriginalXmlAsync(Guid id, CancellationToken cancellationToken)
    {
        var cipherText = await db.Contents.AsNoTracking()
            .Where(c => c.DocumentId == id && db.Documents.Any(d => d.Id == id))
            .Select(c => c.CipherText)
            .SingleOrDefaultAsync(cancellationToken);
        return cipherText is null ? null : protector.Unprotect(id, cipherText);
    }

    private static IOrderedQueryable<FiscalDocument> Sort(IQueryable<FiscalDocument> query, DocumentFilter filter)
    {
        // O desempate por Id mantém a paginação estável.
        return filter.Sort switch
        {
            DocumentSort.IssuedAt => By(d => d.IssuedAt),
            DocumentSort.TotalAmount => By(d => d.TotalAmount),
            DocumentSort.Number => By(d => d.Number),
            _ => By(d => d.ReceivedAt),
        };

        IOrderedQueryable<FiscalDocument> By<TKey>(Expression<Func<FiscalDocument, TKey>> key) => filter.Descending
            ? query.OrderByDescending(key).ThenByDescending(d => d.Id)
            : query.OrderBy(key).ThenBy(d => d.Id);
    }
}
