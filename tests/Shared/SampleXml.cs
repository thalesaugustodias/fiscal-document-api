using System.Globalization;
using System.Text;

namespace FiscalDocuments.Tests.Shared;

/// <summary>Gera XMLs válidos a partir dos exemplos fictícios de /samples, com outro número e chave recalculada.</summary>
internal static class SampleXml
{
    public const string IssuerCnpj = "11222333000181";

    private static readonly string Directory = Path.Combine(TestContext.CurrentContext.TestDirectory, "samples");

    public static string Nfe(int number = 1001, string issuedAt = "2026-11-10T14:30:00-03:00", string total = "1250.50") =>
        Sefaz("nfe.xml", "NFe", "nNF", 1001, number)
            .Replace("<dhEmi>2026-11-10T14:30:00-03:00", $"<dhEmi>{issuedAt}", StringComparison.Ordinal)
            .Replace("<vNF>1250.50", $"<vNF>{total}", StringComparison.Ordinal);

    public static string Cte(int number = 2001) => Sefaz("cte.xml", "CTe", "nCT", 2001, number);

    public static string Nfse(int number = 3001)
    {
        var xml = File.ReadAllText(Path.Combine(Directory, "nfse-nacional.xml"));
        return xml
            .Replace($"{IssuerCnpj}{3001:D13}", string.Create(CultureInfo.InvariantCulture, $"{IssuerCnpj}{number:D13}"), StringComparison.Ordinal)
            .Replace("<nNFSe>3001<", $"<nNFSe>{number}<", StringComparison.Ordinal);
    }

    public static byte[] Bytes(string xml) => Encoding.UTF8.GetBytes(xml);

    private static string Sefaz(string file, string prefix, string numberElement, int originalNumber, int number)
    {
        var xml = File.ReadAllText(Path.Combine(Directory, file));
        var start = xml.IndexOf($"Id=\"{prefix}", StringComparison.Ordinal) + 4 + prefix.Length;
        var originalKey = xml.Substring(start, 44);
        var body = originalKey[..25] + number.ToString("D9", CultureInfo.InvariantCulture) + originalKey[34..43];
        return xml
            .Replace(originalKey, body + CheckDigit(body), StringComparison.Ordinal)
            .Replace($"<{numberElement}>{originalNumber}<", $"<{numberElement}>{number}<", StringComparison.Ordinal);
    }

    // Implementação independente da de produção, para que um erro lá não se anule aqui.
    private static int CheckDigit(string body)
    {
        var sum = body.Reverse().Select((c, i) => (c - 48) * ((i % 8) + 2)).Sum();
        var digit = 11 - (sum % 11);
        return digit >= 10 ? 0 : digit;
    }
}
