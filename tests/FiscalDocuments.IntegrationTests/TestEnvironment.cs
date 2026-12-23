using System.Net.Http.Headers;
using System.Security.Cryptography;
using FiscalDocuments.Application;
using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Infrastructure;
using FiscalDocuments.Infrastructure.Messaging;
using FiscalDocuments.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace FiscalDocuments.IntegrationTests;

/// <summary>
/// PostgreSQL e RabbitMQ reais, API e Worker em execução. Por padrão usa Testcontainers; sem Docker, informe
/// TEST_POSTGRES (connection string) e TEST_RABBITMQ (URI amqp). Cada execução usa banco e filas próprios.
/// </summary>
[SetUpFixture]
internal sealed class TestEnvironment
{
    private static readonly string RunId = Guid.NewGuid().ToString("N")[..8];
    private static PostgreSqlContainer? _postgresContainer;
    private static RabbitMqContainer? _rabbitContainer;
    private static Uri _brokerUri = null!;
    private static WebApplicationFactory<Program> _factory = null!;
    private static IHost _worker = null!;

    public static string WriterKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    public static string ReaderKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    public static FaultPlan Faults { get; } = new();

    public static TcpForwarder Broker { get; private set; } = null!;

    public static Topology Topology { get; private set; } = null!;

    public static HttpClient CreateClient(string? apiKey)
    {
        var client = _factory.CreateClient();
        if (apiKey is not null)
        {
            client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        }

        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public static async Task<T> WithDbAsync<T>(Func<FiscalDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<FiscalDbContext>());
    }

    /// <summary>Conexão direta ao broker, sem passar pelo encaminhador que simula quedas.</summary>
    public static Task<IConnection> ConnectToBrokerAsync() => new ConnectionFactory { Uri = _brokerUri }.CreateConnectionAsync();

    [OneTimeSetUp]
    public async Task StartAsync()
    {
        var postgres = Environment.GetEnvironmentVariable("TEST_POSTGRES");
        if (postgres is null)
        {
            _postgresContainer = new PostgreSqlBuilder("postgres:17-alpine").Build();
            await _postgresContainer.StartAsync();
            postgres = _postgresContainer.GetConnectionString();
        }

        var rabbit = Environment.GetEnvironmentVariable("TEST_RABBITMQ");
        if (rabbit is null)
        {
            _rabbitContainer = new RabbitMqBuilder("rabbitmq:4-alpine").Build();
            await _rabbitContainer.StartAsync();
            rabbit = _rabbitContainer.GetConnectionString();
        }

        _brokerUri = new Uri(rabbit);
        Broker = new TcpForwarder(_brokerUri.Host, _brokerUri.Port > 0 ? _brokerUri.Port : 5672);
        Broker.Start();

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = await CreateDatabaseAsync(postgres),
            ["RabbitMq:Uri"] = new UriBuilder(_brokerUri) { Host = "127.0.0.1", Port = Broker.Port }.Uri.ToString(),
            ["RabbitMq:Prefix"] = $"test.{RunId}",
            ["RabbitMq:MaxRetries"] = "2",
            ["RabbitMq:RetryBaseDelay"] = "00:00:00.200",
            ["RabbitMq:RetryBackoffFactor"] = "2",
            ["RabbitMq:OutboxPollingInterval"] = "00:00:00.100",
            ["RabbitMq:ReconnectMaxDelay"] = "00:00:01",
            ["ContentProtection:Key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Authentication:WriterKey"] = WriterKey,
            ["Authentication:ReaderKey"] = ReaderKey,
            ["Database:MigrateOnStartup"] = "true",
            ["Swagger:Enabled"] = "true",
        };
        Topology = new Topology(new RabbitMqOptions
        {
            Prefix = $"test.{RunId}",
            MaxRetries = 2,
            RetryBaseDelay = TimeSpan.FromMilliseconds(200),
            RetryBackoffFactor = 2,
        });

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");

            // Mesma verificação que o ambiente Development faz: falha se algum serviço não puder ser construído.
            web.UseDefaultServiceProvider(provider => provider.ValidateOnBuild = provider.ValidateScopes = true);
            foreach (var (key, value) in settings)
            {
                web.UseSetting(key, value);
            }
        });
        _factory.CreateClient().Dispose();

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Logging.AddConsole().SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSummaryUseCase();
        builder.Services.AddWorkerInfrastructure(builder.Configuration);

        // Substitui o repositório por um decorador que envolve o original.
        var original = builder.Services.Single(d => d.ServiceType == typeof(ISummaryStore)).ImplementationType!;
        builder.Services.AddScoped<ISummaryStore>(sp =>
            new FaultySummaryStore((ISummaryStore)ActivatorUtilities.CreateInstance(sp, original), Faults));
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }));
        _worker = builder.Build();
        await _worker.StartAsync();
    }

    [OneTimeTearDown]
    public async Task StopAsync()
    {
        if (_worker is not null)
        {
            await _worker.StopAsync();
            _worker.Dispose();
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (Topology is not null)
        {
            await DeleteTopologyAsync();
        }

        if (Broker is not null)
        {
            await Broker.DisposeAsync();
        }

        if (_postgresContainer is not null)
        {
            await _postgresContainer.DisposeAsync();
        }

        if (_rabbitContainer is not null)
        {
            await _rabbitContainer.DisposeAsync();
        }
    }

    private static async Task<string> CreateDatabaseAsync(string serverConnectionString)
    {
        var database = $"fiscal_test_{RunId}";
        await using var connection = new NpgsqlConnection(serverConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE {database}";
        await command.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = database }.ConnectionString;
    }

    private static async Task DeleteTopologyAsync()
    {
        await using var connection = await ConnectToBrokerAsync();
        await using var channel = await connection.CreateChannelAsync();
        foreach (var queue in new[] { Topology.SummaryQueue, Topology.DeadLetterQueue, Topology.RetryQueue(1), Topology.RetryQueue(2) })
        {
            await channel.QueueDeleteAsync(queue);
        }

        await channel.ExchangeDeleteAsync(Topology.Exchange);
    }
}
