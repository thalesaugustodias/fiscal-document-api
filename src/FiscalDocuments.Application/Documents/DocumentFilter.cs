using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Documents;

public enum DocumentSort
{
    ReceivedAt,
    IssuedAt,
    TotalAmount,
    Number,
}

/// <summary>Filtro já validado. <see cref="IssuedUntil"/> é exclusivo.</summary>
public sealed record DocumentFilter(
    int Page,
    int PageSize,
    DateTimeOffset? IssuedFrom,
    DateTimeOffset? IssuedUntil,
    Cnpj? Cnpj,
    string? Uf,
    DocumentType? Type,
    ProcessingStatus? Status,
    DocumentSort Sort,
    bool Descending)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    // Limita o OFFSET: páginas profundas custam caro e não têm uso legítimo nesta API.
    public const int MaxPage = 10_000;
}
