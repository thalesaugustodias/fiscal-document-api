using FiscalDocuments.Api.Http;
using FiscalDocuments.Api.Security;
using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Application.Documents;
using FiscalDocuments.Domain;
using Microsoft.AspNetCore.Mvc;

namespace FiscalDocuments.Api.Endpoints;

public sealed record IngestResponse(Guid Id, DocumentType Type, string FiscalKey, ProcessingStatus Status, DateTimeOffset ReceivedAt, bool Duplicate);

public static class DocumentEndpoints
{
    public const string UploadLimitKey = "Upload:MaxBytes";

    public static void MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/documents")
            .WithTags("Documents")
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/", UploadAsync)
            .RequireAuthorization(Policies.Write)

            // Autenticação por cabeçalho, sem cookies: não há superfície para CSRF.
            .DisableAntiforgery()
            .WithSummary("Recebe um XML fiscal (NF-e, CT-e ou NFS-e)")
            .WithDescription("201 para documento novo; 200 com duplicate=true para reenvio idêntico; 409 para mesma chave com conteúdo diferente.")
            .Produces<IngestResponse>(StatusCodes.Status201Created)
            .Produces<IngestResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/", ListAsync)
            .WithSummary("Lista documentos com paginação, filtros e ordenação")
            .Produces<PagedResult<DocumentListItem>>()
            .ProducesValidationProblem();

        group.MapGet("/{id:guid}", GetAsync)
            .WithName("GetDocument")
            .WithSummary("Consulta os detalhes de um documento")
            .Produces<DocumentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:guid}", UpdateAsync)
            .RequireAuthorization(Policies.Write)
            .WithSummary("Atualiza as anotações internas; dados fiscais são imutáveis")
            .WithDescription("'version' é a versão lida em GET. Se o documento mudou desde então, a resposta é 409.")
            .Produces<DocumentResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapDelete("/{id:guid}", DeleteAsync)
            .RequireAuthorization(Policies.Write)
            .WithSummary("Exclui logicamente um documento")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/processing-summary", GetSummaryAsync)
            .WithSummary("Consulta o resumo gerado pelo consumidor do RabbitMQ")
            .Produces<ProcessingSummaryResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/xml", GetXmlAsync)
            .RequireAuthorization(Policies.Write)
            .WithSummary("Baixa o XML original (exige a chave de escrita)")
            .Produces(StatusCodes.Status200OK, contentType: "application/xml")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> UploadAsync(
        IFormFile file, IngestDocumentHandler handler, IConfiguration configuration, HttpContext context, CancellationToken cancellationToken)
    {
        var maxBytes = configuration.GetValue<long>(UploadLimitKey);
        if (file.Length > maxBytes)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, "file_too_large", $"O arquivo excede o limite de {maxBytes} bytes.");
        }

        if (file.Length == 0)
        {
            return Problem(StatusCodes.Status400BadRequest, "empty_file", "O arquivo está vazio.");
        }

        if (!Path.GetExtension(file.FileName).Equals(".xml", StringComparison.OrdinalIgnoreCase))
        {
            return Problem(StatusCodes.Status415UnsupportedMediaType, "unsupported_file", "Envie um arquivo com extensão .xml.");
        }

        var content = new byte[file.Length];
        await using (var stream = file.OpenReadStream())
        {
            await stream.ReadExactlyAsync(content, cancellationToken);
        }

        var (document, created) = await handler.HandleAsync(content, RequestContextMiddleware.GetCorrelationId(context), cancellationToken);
        var response = new IngestResponse(document.Id, document.Type, document.FiscalKey, document.Status, document.ReceivedAt, Duplicate: !created);
        return created ? Results.CreatedAtRoute("GetDocument", new { id = document.Id }, response) : Results.Ok(response);
    }

    private static async Task<IResult> ListAsync([AsParameters] ListDocumentsQuery query, IDocumentQueries queries, CancellationToken cancellationToken) =>
        query.TryBuild(out var filter, out var errors)
            ? Results.Ok(await queries.ListAsync(filter, cancellationToken))
            : Results.ValidationProblem(errors, extensions: [new("code", "invalid_filter")]);

    private static async Task<IResult> GetAsync(Guid id, IDocumentQueries queries, CancellationToken cancellationToken) =>
        Results.Ok(await queries.GetAsync(id, cancellationToken) ?? throw new DocumentNotFoundException(id));

    private static async Task<IResult> UpdateAsync(
        Guid id, [FromBody] UpdateDocumentRequest request, ManageDocumentHandler handler, CancellationToken cancellationToken) =>
        Results.Ok(await handler.UpdateAsync(id, request, cancellationToken));

    private static async Task<IResult> DeleteAsync(Guid id, ManageDocumentHandler handler, CancellationToken cancellationToken)
    {
        await handler.DeleteAsync(id, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> GetSummaryAsync(Guid id, IDocumentQueries queries, CancellationToken cancellationToken)
    {
        if (await queries.GetSummaryAsync(id, cancellationToken) is { } summary)
        {
            return Results.Ok(summary);
        }

        var document = await queries.GetAsync(id, cancellationToken) ?? throw new DocumentNotFoundException(id);
        return Problem(
            StatusCodes.Status404NotFound, "summary_not_available", $"O resumo ainda não foi gerado (status do documento: {document.Status}).");
    }

    private static async Task<IResult> GetXmlAsync(
        Guid id, IDocumentQueries queries, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        var xml = await queries.GetOriginalXmlAsync(id, cancellationToken) ?? throw new DocumentNotFoundException(id);
        loggers.CreateLogger(typeof(DocumentEndpoints)).LogInformation("XML original do documento {DocumentId} acessado", id);
        return Results.File(xml, "application/xml", $"{id}.xml");
    }

    private static IResult Problem(int status, string code, string detail) =>
        Results.Problem(detail, statusCode: status, extensions: [new("code", code)]);
}
