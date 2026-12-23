using FiscalDocuments.Application.Documents;
using FiscalDocuments.Application.Messaging;
using FiscalDocuments.Application.Xml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FiscalDocuments.Application;

public static class DependencyInjection
{
    /// <summary>Casos de uso da API: ingestão e gestão de documentos.</summary>
    public static IServiceCollection AddDocumentUseCases(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IFiscalDocumentParser, NfeParser>();
        services.AddSingleton<IFiscalDocumentParser, CteParser>();
        services.AddSingleton<IFiscalDocumentParser, NationalNfseParser>();
        services.AddSingleton<FiscalXmlReader>();
        services.AddScoped<IngestDocumentHandler>();
        services.AddScoped<ManageDocumentHandler>();
        return services;
    }

    /// <summary>Caso de uso do Worker: geração do resumo a partir do evento.</summary>
    public static IServiceCollection AddSummaryUseCase(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<GenerateSummaryHandler>();
        return services;
    }
}
