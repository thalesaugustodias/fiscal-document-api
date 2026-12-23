using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Infrastructure.Health;
using FiscalDocuments.Infrastructure.Messaging;
using FiscalDocuments.Infrastructure.Persistence;
using FiscalDocuments.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FiscalDocuments.Infrastructure;

public static class DependencyInjection
{
    /// <summary>API: persistência, consultas e publicação do Outbox.</summary>
    public static IServiceCollection AddApiInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddCore(configuration);
        services.AddSingleton(CreateProtector(configuration));
        services.AddScoped<IDocumentStore, DocumentStore>();
        services.AddScoped<IDocumentQueries, DocumentQueries>();
        services.AddHostedService<OutboxPublisher>();
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"])
            .AddCheck<OutboxHealthCheck>("outbox", tags: ["ready"]);
        return services;
    }

    /// <summary>Worker: consumo de eventos. Não recebe a chave que decifra os XMLs, pois não precisa dela.</summary>
    public static IServiceCollection AddWorkerInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddCore(configuration);
        services.AddScoped<ISummaryStore, SummaryStore>();
        services.AddHostedService<SummaryConsumer>();
        return services;
    }

    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<FiscalDbContext>().Database.MigrateAsync(cancellationToken);
    }

    private static void AddCore(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Database");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Configure a variável ConnectionStrings__Database.");
        }

        services.AddDbContext<FiscalDbContext>(options => options.UseNpgsql(connectionString));
        services.AddOptions<RabbitMqOptions>()
            .Bind(configuration.GetSection(RabbitMqOptions.SectionName))
            .Validate(o => o.IsValid(), "Configuração de RabbitMq ausente ou inválida; verifique RabbitMq__Uri.")
            .ValidateOnStart();
    }

    private static ContentProtector CreateProtector(IConfiguration configuration)
    {
        var key = new byte[ContentProtector.KeySize];
        if (!Convert.TryFromBase64String(configuration["ContentProtection:Key"] ?? string.Empty, key, out var written)
            || written != ContentProtector.KeySize)
        {
            throw new InvalidOperationException("ContentProtection__Key deve conter 32 bytes em Base64 (openssl rand -base64 32).");
        }

        return new ContentProtector(key);
    }
}
