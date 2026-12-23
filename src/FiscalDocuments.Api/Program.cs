using System.Text.Json.Serialization;
using FiscalDocuments.Api.Endpoints;
using FiscalDocuments.Api.Http;
using FiscalDocuments.Api.Security;
using FiscalDocuments.Application;
using FiscalDocuments.Infrastructure;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
});

builder.WebHost.ConfigureKestrel(kestrel =>
{
    // Folga para os cabeçalhos do multipart; o limite exato do arquivo é verificado no endpoint.
    kestrel.Limits.MaxRequestBodySize = builder.Configuration.GetValue<long>(DocumentEndpoints.UploadLimitKey) + (64 * 1024);
    kestrel.AddServerHeader = false;
});

builder.Services.AddDocumentUseCases();
builder.Services.AddApiInfrastructure(builder.Configuration);
builder.Services.AddApiKeySecurity(builder.Configuration);

builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions["correlationId"] = RequestContextMiddleware.GetCorrelationId(context.HttpContext);
    context.ProblemDetails.Extensions.Remove("traceId");
});
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.RespectRequiredConstructorParameters = true;
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Fiscal Documents API",
        Version = "v1",
        Description = "Ingestão e consulta de NF-e 4.00, CT-e 4.00 e NFS-e do Padrão Nacional.",
    });
    options.AddSecurityDefinition(ApiKeyHandler.SchemeName, new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Name = ApiKeyHandler.HeaderName,
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference(ApiKeyHandler.SchemeName, document)] = [],
    });
});

var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.MigrateDatabaseAsync();
}

app.UseMiddleware<RequestContextMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Configuration.GetValue<bool>("Swagger:Enabled"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapDocumentEndpoints();
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

await app.RunAsync();

/// <summary>Exposto para os testes de integração.</summary>
public partial class Program;
