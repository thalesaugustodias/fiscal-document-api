using FiscalDocuments.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace FiscalDocuments.Api.Http;

/// <summary>Traduz exceções em Problem Details, sem expor detalhes internos.</summary>
public sealed class ApiExceptionHandler(IProblemDetailsService problemDetails, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        var (status, code, detail) = exception switch
        {
            InvalidXmlException e => (StatusCodes.Status400BadRequest, e.Code, e.Message),
            UnsupportedLayoutException e => (StatusCodes.Status422UnprocessableEntity, e.Code, e.Message),
            DocumentValidationException e => (StatusCodes.Status422UnprocessableEntity, e.Code, e.Message),
            DocumentNotFoundException e => (StatusCodes.Status404NotFound, e.Code, e.Message),
            DocumentConflictException e => (StatusCodes.Status409Conflict, e.Code, e.Message),
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                (StatusCodes.Status413PayloadTooLarge, "file_too_large", "A requisição excede o tamanho máximo permitido."),
            BadHttpRequestException e => (e.StatusCode, "invalid_request", "A requisição está malformada ou contém campos inválidos."),
            _ => (StatusCodes.Status500InternalServerError, "internal_error", "Ocorreu um erro inesperado. Informe o correlationId ao suporte."),
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Erro não tratado em {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            logger.LogInformation("Requisição recusada com {StatusCode} ({Code})", status, code);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ProblemDetails { Status = status, Detail = detail, Extensions = { ["code"] = code } },
        });
    }
}
