using System.ComponentModel;
using System.Globalization;
using FiscalDocuments.Application.Documents;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Api.Endpoints;

/// <summary>Parâmetros recebidos como texto para que todos os erros sejam devolvidos juntos, por campo.</summary>
public sealed record ListDocumentsQuery(
    [property: Description("Página, a partir de 1 (padrão: 1)")] string? Page,
    [property: Description("Itens por página, de 1 a 100 (padrão: 20)")] string? PageSize,
    [property: Description("Emissão a partir de (yyyy-MM-dd, horário de Brasília)")] string? IssuedFrom,
    [property: Description("Emissão até, inclusive (yyyy-MM-dd, horário de Brasília)")] string? IssuedTo,
    [property: Description("CNPJ do emitente ou do destinatário, com ou sem máscara")] string? Cnpj,
    [property: Description("UF do emitente")] string? Uf,
    [property: Description("NFE, CTE ou NFSE")] string? Type,
    [property: Description("Received, Completed ou Failed")] string? Status,
    [property: Description("receivedAt (padrão), issuedAt, totalAmount ou number")] string? SortBy,
    [property: Description("desc (padrão) ou asc")] string? SortDirection)
{
    private static readonly TimeSpan BrasiliaOffset = TimeSpan.FromHours(-3);

    public bool TryBuild(out DocumentFilter filter, out Dictionary<string, string[]> errors)
    {
        var found = new Dictionary<string, string[]>();
        var page = Integer("page", Page, 1, DocumentFilter.MaxPage);
        var pageSize = Integer("pageSize", PageSize, DocumentFilter.DefaultPageSize, DocumentFilter.MaxPageSize);
        var from = Date("issuedFrom", IssuedFrom);
        var to = Date("issuedTo", IssuedTo);
        if (from > to)
        {
            found["issuedTo"] = ["Deve ser igual ou posterior a issuedFrom."];
        }

        Cnpj? cnpj = null;
        if (!string.IsNullOrWhiteSpace(Cnpj) && !Domain.Cnpj.TryParse(Cnpj, out cnpj))
        {
            found["cnpj"] = ["CNPJ inválido."];
        }

        var uf = string.IsNullOrWhiteSpace(Uf) ? null : Uf.Trim().ToUpperInvariant();
        if (uf is not null && !BrazilianStates.IsValid(uf))
        {
            found["uf"] = ["UF inválida."];
        }

        var type = Option<DocumentType>("type", Type);
        var status = Option<ProcessingStatus>("status", Status);
        var sort = Option<DocumentSort>("sortBy", SortBy) ?? DocumentSort.ReceivedAt;
        var descending = !string.Equals(SortDirection, "asc", StringComparison.OrdinalIgnoreCase);
        if (descending && !string.IsNullOrWhiteSpace(SortDirection) && !SortDirection.Equals("desc", StringComparison.OrdinalIgnoreCase))
        {
            found["sortDirection"] = ["Valores aceitos: asc, desc."];
        }

        errors = found;
        filter = new DocumentFilter(page, pageSize, StartOfDay(from), StartOfDay(to?.AddDays(1)), cnpj, uf, type, status, sort, descending);
        return found.Count == 0;

        int Integer(string name, string? text, int fallback, int max)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return fallback;
            }

            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 1 && value <= max)
            {
                return value;
            }

            found[name] = [$"Deve ser um número inteiro de 1 a {max}."];
            return fallback;
        }

        DateOnly? Date(string name, string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
                && value.Year is >= 1900 and <= 9000)
            {
                return value;
            }

            found[name] = ["Data inválida; use yyyy-MM-dd."];
            return null;
        }

        T? Option<T>(string name, string? text)
            where T : struct, Enum
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            foreach (var value in Enum.GetValues<T>())
            {
                if (value.ToString().Equals(text.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }
            }

            found[name] = [$"Valores aceitos: {string.Join(", ", Enum.GetNames<T>())}."];
            return null;
        }
    }

    // Convertido para UTC porque o Npgsql só aceita deslocamento zero em timestamptz.
    private static DateTimeOffset? StartOfDay(DateOnly? date) =>
        date is { } value ? new DateTimeOffset(value, TimeOnly.MinValue, BrasiliaOffset).ToUniversalTime() : null;
}
