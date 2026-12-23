using System.Text.Json.Serialization;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Documents;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalItems)
{
    public int TotalPages => (int)Math.Ceiling(TotalItems / (double)PageSize);
}

public sealed record DocumentListItem(
    Guid Id,
    DocumentType Type,
    string IssuerCnpj,
    string IssuerName,
    DateTimeOffset IssuedAt,
    string Uf,
    long Number,
    string? Series,
    decimal TotalAmount,
    ProcessingStatus Status,
    DateTimeOffset ReceivedAt);

public sealed record RecipientResponse(TaxIdKind TaxIdKind, string TaxId, string? Name);

public sealed record DocumentResponse(
    Guid Id,
    DocumentType Type,
    string Layout,
    string FiscalKey,
    string IssuerCnpj,
    string IssuerName,
    RecipientResponse? Recipient,
    DateTimeOffset IssuedAt,
    string Uf,
    long Number,
    string? Series,
    decimal TotalAmount,
    DocumentDetails Details,
    ProcessingStatus Status,
    string? Notes,
    string? InternalReference,
    DateTimeOffset ReceivedAt,
    DateTimeOffset UpdatedAt,
    int Version)
{
    public static DocumentResponse From(FiscalDocument d) => new(
        d.Id,
        d.Type,
        d.Layout,
        d.FiscalKey,
        d.IssuerCnpj,
        d.IssuerName,
        d.RecipientTaxId is null ? null : new RecipientResponse(d.RecipientTaxIdKind!.Value, d.RecipientTaxId, d.RecipientName),
        d.IssuedAt,
        d.Uf,
        d.Number,
        d.Series,
        d.TotalAmount,
        d.Details,
        d.Status,
        d.Notes,
        d.InternalReference,
        d.ReceivedAt,
        d.UpdatedAt,
        d.Version);
}

public sealed record ProcessingSummaryResponse(
    Guid DocumentId,
    Guid EventId,
    DocumentType DocumentType,
    string IssuerCnpj,
    string IssuerName,
    DateTimeOffset IssuedAt,
    decimal TotalAmount,
    string Result,
    string Text,
    DateTimeOffset ConsumedAt);

/// <summary>
/// Substitui as anotações internas. Todos os campos são obrigatórios (aceitam nulo) e campos desconhecidos são
/// recusados, para que a tentativa de alterar um dado fiscal gere erro em vez de ser ignorada.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateDocumentRequest(string? Notes, string? InternalReference, int Version);
