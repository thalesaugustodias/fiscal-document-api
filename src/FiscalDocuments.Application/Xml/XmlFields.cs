using System.Globalization;
using System.Xml.Linq;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Xml;

/// <summary>Leitura de campos com erros que citam o caminho do elemento, mas nunca o valor recebido.</summary>
internal static class XmlFields
{
    private const int MaxTextLength = 300;

    public static XElement Child(this XElement parent, string path) =>
        parent.OptionalChild(path) ?? throw new DocumentValidationException($"Elemento obrigatório ausente: {parent.Name.LocalName}/{path}.");

    public static XElement? OptionalChild(this XElement parent, string path)
    {
        var current = parent;
        foreach (var name in path.Split('/'))
        {
            current = current.Element(parent.Name.Namespace + name);
            if (current is null)
            {
                return null;
            }
        }

        return current;
    }

    public static string Text(this XElement parent, string path) =>
        parent.OptionalText(path) ?? throw new DocumentValidationException($"Campo obrigatório ausente: {parent.Name.LocalName}/{path}.");

    public static string? OptionalText(this XElement parent, string path)
    {
        var value = parent.OptionalChild(path)?.Value.Trim();
        if (value?.Length > MaxTextLength)
        {
            throw Invalid(parent, path);
        }

        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static decimal Decimal(this XElement parent, string path) =>
        parent.OptionalDecimal(path) ?? throw new DocumentValidationException($"Campo obrigatório ausente: {parent.Name.LocalName}/{path}.");

    public static decimal? OptionalDecimal(this XElement parent, string path)
    {
        var text = parent.OptionalText(path);
        if (text is null)
        {
            return null;
        }

        // Limite de numeric(18,2) no banco.
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value < 1e16m
            ? value
            : throw Invalid(parent, path);
    }

    public static long Integer(this XElement parent, string path) =>
        long.TryParse(parent.Text(path), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : throw Invalid(parent, path);

    public static DateTimeOffset Timestamp(this XElement parent, string path)
    {
        var text = parent.Text(path);
        string[] formats = ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss'Z'"];
        return DateTimeOffset.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            ? value
            : throw Invalid(parent, path);
    }

    public static DateOnly Date(this XElement parent, string path) =>
        DateOnly.TryParseExact(parent.Text(path), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            ? value
            : throw Invalid(parent, path);

    public static Cnpj IssuerCnpj(this XElement issuer) =>
        Cnpj.TryParse(issuer.Text("CNPJ"), out var cnpj) ? cnpj : throw Invalid(issuer, "CNPJ");

    /// <summary>Destinatário com CNPJ ou CPF. Estrangeiros (idEstrangeiro/NIF) resultam em <c>null</c>.</summary>
    public static Recipient? Recipient(this XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        if (element.OptionalText("CNPJ") is { } cnpjText)
        {
            return Cnpj.TryParse(cnpjText, out var cnpj)
                ? Domain.Recipient.Company(cnpj, element.OptionalText("xNome"))
                : throw Invalid(element, "CNPJ");
        }

        return element.OptionalText("CPF") is { } cpf ? Domain.Recipient.Person(cpf) : null;
    }

    public static DocumentValidationException Invalid(XElement parent, string path) =>
        new($"Valor inválido no campo {parent.Name.LocalName}/{path}.");
}
