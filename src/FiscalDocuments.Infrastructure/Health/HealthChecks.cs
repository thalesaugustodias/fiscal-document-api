using FiscalDocuments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FiscalDocuments.Infrastructure.Health;

internal sealed class DatabaseHealthCheck(FiscalDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Banco de dados inacessível.");
}

/// <summary>
/// Com o Outbox, a API aceita documentos mesmo sem RabbitMQ. Por isso o atraso de publicação deixa o serviço
/// degradado, mas não indisponível.
/// </summary>
internal sealed class OutboxHealthCheck(FiscalDbContext db, TimeProvider clock) : IHealthCheck
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(1);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var limit = clock.GetUtcNow() - Tolerance;
        var delayed = await db.Outbox.AnyAsync(m => m.PublishedAt == null && m.OccurredAt < limit, cancellationToken);
        return delayed ? HealthCheckResult.Degraded("Há eventos aguardando publicação além do esperado.") : HealthCheckResult.Healthy();
    }
}
