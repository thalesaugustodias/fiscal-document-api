using FiscalDocuments.Application;
using FiscalDocuments.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
});

// Maior que o tempo que o consumidor espera pelas mensagens em andamento.
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(30));
builder.Services.AddSummaryUseCase();
builder.Services.AddWorkerInfrastructure(builder.Configuration);

await builder.Build().RunAsync();
