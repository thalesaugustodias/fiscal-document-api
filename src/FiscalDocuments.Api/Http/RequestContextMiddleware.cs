namespace FiscalDocuments.Api.Http;

/// <summary>Define o correlation id da requisição, inclui-o nos logs e aplica os cabeçalhos de segurança.</summary>
public sealed class RequestContextMiddleware(RequestDelegate next, ILogger<RequestContextMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";
    private const int MaxLength = 64;
    private static readonly object ItemKey = new();

    public static string GetCorrelationId(HttpContext context) => (string)context.Items[ItemKey]!;

    public async Task InvokeAsync(HttpContext context)
    {
        var provided = context.Request.Headers[HeaderName].ToString();
        var correlationId = IsSafe(provided) ? provided : Guid.NewGuid().ToString("N");
        context.Items[ItemKey] = correlationId;

        // OnStarting: o tratamento de exceções limpa os cabeçalhos definidos antes dele.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers[HeaderName] = correlationId;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object?> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }

    // O valor vai para logs e mensagens, então só um conjunto restrito de caracteres é aceito.
    private static bool IsSafe(string value) =>
        value.Length is > 0 and <= MaxLength && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
