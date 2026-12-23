namespace FiscalDocuments.Domain;

/// <summary>Dados extraídos e validados de um XML, independentes do layout de origem.</summary>
public sealed record ParsedDocument(
    DocumentType Type,
    string Layout,
    string FiscalKey,
    Cnpj Issuer,
    string IssuerName,
    Recipient? Recipient,
    DateTimeOffset IssuedAt,
    string Uf,
    long Number,
    string? Series,
    decimal TotalAmount,
    DocumentDetails Details);
