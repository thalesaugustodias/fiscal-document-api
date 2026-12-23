using System.Xml.Linq;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Xml;

/// <summary>
/// NFS-e do Padrão Nacional (Sefin Nacional/ADN), versões 1.x. Layouts municipais próprios e ABRASF
/// usam outros namespaces e são recusados como layout não suportado.
/// </summary>
public sealed class NationalNfseParser : IFiscalDocumentParser
{
    private const string IdPrefix = "NFS";
    private const int KeyLength = 50;

    private static readonly XNamespace Ns = "http://www.sped.fazenda.gov.br/nfse";

    public bool CanParse(XElement root) => root.Name == Ns + "NFSe";

    public ParsedDocument Parse(XElement root)
    {
        var version = root.Attribute("versao")?.Value;
        if (version is null || !version.StartsWith("1.", StringComparison.Ordinal) || version.Length > 5)
        {
            throw new UnsupportedLayoutException("Versão de layout não suportada para NFS-e; esperada: 1.x.");
        }

        var info = root.Child("infNFSe");
        var emit = info.Child("emit");
        var issuer = emit.IssuerCnpj();
        var number = info.Integer("nNFSe");
        var key = ReadKey(info, issuer, number);
        var dps = info.Child("DPS/infDPS");

        return new ParsedDocument(
            DocumentType.NFSE,
            $"NFS-e Nacional {version}",
            key,
            issuer,
            emit.Text("xNome"),
            dps.OptionalChild("toma").Recipient(),
            info.Timestamp("dhProc"),
            emit.Text("enderNac/UF"),
            number,
            Series: dps.OptionalText("serie"),
            info.Decimal("valores/vLiq"),
            new NfseDetails(
                key[..7],
                dps.Text("serv/cServ/cTribNac"),
                dps.Text("nDPS"),
                dps.Date("dCompet"),
                dps.Decimal("valores/vServPrest/vServ")));
    }

    /// <summary>
    /// Chave de 50 posições: município(7) ambiente(1) tipo de inscrição(1) inscrição(14) número(13)
    /// ano/mês(4) código(9) DV(1). O DV não é recalculado; ver limitações no README.
    /// </summary>
    private static string ReadKey(XElement info, Cnpj issuer, long number)
    {
        var id = info.Attribute("Id")?.Value;
        if (id is null
            || id.Length != IdPrefix.Length + KeyLength
            || !id.StartsWith(IdPrefix, StringComparison.Ordinal)
            || !id[IdPrefix.Length..].All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c))
            || !id[^27..].All(char.IsAsciiDigit)
            || !id[3..10].All(char.IsAsciiDigit))
        {
            throw new DocumentValidationException("O atributo Id de infNFSe deve conter 'NFS' e uma chave de 50 posições.");
        }

        var key = id[IdPrefix.Length..];
        if (key[9..23] != issuer.Value
            || long.Parse(key.AsSpan(23, 13), System.Globalization.CultureInfo.InvariantCulture) != number)
        {
            throw new DocumentValidationException("A chave da NFS-e não corresponde ao emitente ou ao número do documento.");
        }

        return key;
    }
}
