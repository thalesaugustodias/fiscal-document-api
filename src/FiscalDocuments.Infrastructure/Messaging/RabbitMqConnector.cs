using RabbitMQ.Client;

namespace FiscalDocuments.Infrastructure.Messaging;

internal static class RabbitMqConnector
{
    public static Task<IConnection> ConnectAsync(RabbitMqOptions options, string name, CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            Uri = new Uri(options.Uri),

            // A reconexão é feita por quem usa a conexão, em um laço único que também cobre a primeira tentativa.
            AutomaticRecoveryEnabled = false,
            RequestedHeartbeat = TimeSpan.FromSeconds(15),
        };
        return factory.CreateConnectionAsync(name, cancellationToken);
    }
}
