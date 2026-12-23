using System.Globalization;

namespace FiscalDocuments.Domain;

/// <summary>Resumo gerado pelo consumidor. Existe no máximo um por documento.</summary>
public sealed class ProcessingSummary
{
    private static readonly CultureInfo PtBr = CreatePtBr();

    private ProcessingSummary()
    {
    }

    public Guid DocumentId { get; private set; }

    public Guid EventId { get; private set; }

    public DocumentType DocumentType { get; private set; }

    public string IssuerCnpj { get; private set; } = null!;

    public string IssuerName { get; private set; } = null!;

    public DateTimeOffset IssuedAt { get; private set; }

    public decimal TotalAmount { get; private set; }

    public string Result { get; private set; } = null!;

    public string Text { get; private set; } = null!;

    public DateTimeOffset ConsumedAt { get; private set; }

    public static ProcessingSummary Create(FiscalDocument document, Guid eventId, DateTimeOffset now) => new()
    {
        DocumentId = document.Id,
        EventId = eventId,
        DocumentType = document.Type,
        IssuerCnpj = document.IssuerCnpj,
        IssuerName = document.IssuerName,
        IssuedAt = document.IssuedAt,
        TotalAmount = document.TotalAmount,
        Result = "Success",
        Text = Describe(document),
        ConsumedAt = now,
    };

    private static string Describe(FiscalDocument document)
    {
        var label = document.Type switch
        {
            DocumentType.NFE => "NF-e",
            DocumentType.CTE => "CT-e",
            DocumentType.NFSE => "NFS-e",
            _ => throw new InvalidOperationException($"Tipo de documento desconhecido: {document.Type}."),
        };
        var series = document.Series is null ? string.Empty : $", série {document.Series}";
        var specifics = document.Details switch
        {
            NfeDetails nfe => $"{nfe.ItemCount} item(ns), ICMS {Money(nfe.IcmsAmount)}",
            CteDetails cte => $"transporte de {cte.OriginCity}/{cte.OriginUf} para {cte.DestinationCity}/{cte.DestinationUf}",
            NfseDetails nfse => $"serviço {nfse.NationalTaxationCode}, competência {nfse.CompetenceDate.ToString("MM/yyyy", PtBr)}",
            _ => throw new InvalidOperationException("Detalhes de documento desconhecidos."),
        };

        return $"{label} nº {document.Number}{series}, emitente {document.IssuerName} ({document.Uf}), "
            + $"valor total {Money(document.TotalAmount)}; {specifics}.";
    }

    private static string Money(decimal value) => "R$ " + value.ToString("N2", PtBr);

    // Formato explícito: o resultado não depende do ICU instalado no servidor.
    private static CultureInfo CreatePtBr()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.NumberFormat.NumberGroupSeparator = ".";
        culture.DateTimeFormat.DateSeparator = "/";
        return CultureInfo.ReadOnly(culture);
    }
}
