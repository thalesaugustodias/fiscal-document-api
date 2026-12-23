using System.Text.Json;
using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Application.Messaging;
using FiscalDocuments.Domain;
using FiscalDocuments.Infrastructure.Messaging;
using FiscalDocuments.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FiscalDocuments.Infrastructure.Persistence;

internal sealed class DocumentStore(FiscalDbContext db, ContentProtector protector) : IDocumentStore
{
    public async Task<bool> TryAddAsync(
        FiscalDocument document,
        ReadOnlyMemory<byte> originalXml,
        DocumentProcessedEvent processedEvent,
        CancellationToken cancellationToken)
    {
        db.Documents.Add(document);
        db.Contents.Add(new DocumentContent
        {
            DocumentId = document.Id,
            CipherText = protector.Protect(document.Id, originalXml.Span),
        });
        db.Outbox.Add(new OutboxMessage
        {
            Id = processedEvent.EventId,
            Type = processedEvent.EventType,
            RoutingKey = Topology.RoutingKeyFor(document.Type),
            Payload = JsonSerializer.Serialize(processedEvent, EventJson.Options),
            CorrelationId = processedEvent.CorrelationId,
            OccurredAt = processedEvent.OccurredAt,
            NextAttemptAt = processedEvent.OccurredAt,
        });

        try
        {
            // Um único SaveChanges é uma única transação: ou tudo é gravado, ou nada.
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolationOf(FiscalDbContext.FiscalKeyIndex))
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<FiscalDocument?> FindByFiscalKeyAsync(string fiscalKey, CancellationToken cancellationToken) =>
        db.Documents.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(d => d.FiscalKey == fiscalKey, cancellationToken);

    public Task<FiscalDocument?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        db.Documents.SingleOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new DocumentConflictException("version_conflict", "O documento foi alterado por outra operação. Consulte-o novamente.");
        }
    }
}

internal static class DbExceptionExtensions
{
    public static bool IsUniqueViolationOf(this DbUpdateException exception, string constraint) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres
        && postgres.ConstraintName == constraint;
}
