using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace FiscalDocuments.Api.Security;

public sealed class ApiKeyOptions : AuthenticationSchemeOptions
{
    public const int MinimumKeyLength = 32;

    /// <summary>Consulta e listagem.</summary>
    public string ReaderKey { get; set; } = string.Empty;

    /// <summary>Consulta, envio, alteração, exclusão e acesso ao XML original.</summary>
    public string WriterKey { get; set; } = string.Empty;

    public override void Validate()
    {
        base.Validate();
        if (ReaderKey.Length < MinimumKeyLength || WriterKey.Length < MinimumKeyLength || ReaderKey == WriterKey)
        {
            throw new InvalidOperationException(
                $"Authentication__ReaderKey e Authentication__WriterKey devem ser diferentes e ter ao menos {MinimumKeyLength} caracteres.");
        }
    }
}

public sealed class ApiKeyHandler(IOptionsMonitor<ApiKeyOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<ApiKeyOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-Api-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var header) || header.Count != 1)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        // Compara sempre as duas chaves, em tempo constante, para não revelar qual delas chegou perto.
        var provided = Hash(header.ToString());
        var isWriter = CryptographicOperations.FixedTimeEquals(provided, Hash(Options.WriterKey));
        var isReader = CryptographicOperations.FixedTimeEquals(provided, Hash(Options.ReaderKey));
        if (!isWriter && !isReader)
        {
            return Task.FromResult(AuthenticateResult.Fail("Chave de API inválida."));
        }

        var role = isWriter ? Policies.WriterRole : Policies.ReaderRole;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Role, role), new Claim(ClaimTypes.Name, role)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}

public static class Policies
{
    public const string Write = "write";
    public const string WriterRole = "writer";
    public const string ReaderRole = "reader";

    public static IServiceCollection AddApiKeySecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddAuthentication(ApiKeyHandler.SchemeName)
            .AddScheme<ApiKeyOptions, ApiKeyHandler>(ApiKeyHandler.SchemeName, options => configuration.GetSection("Authentication").Bind(options));
        services.AddOptions<ApiKeyOptions>(ApiKeyHandler.SchemeName).ValidateOnStart();
        services.AddAuthorizationBuilder()
            .AddPolicy(Write, policy => policy.RequireAuthenticatedUser().RequireRole(WriterRole))

            // Todo endpoint exige autenticação, salvo os que declararem AllowAnonymous.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return services;
    }
}
