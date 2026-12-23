using System.Xml.Linq;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Xml;

/// <summary>CT-e 4.00, modelo 57, com ou sem o envelope cteProc.</summary>
public sealed class CteParser : IFiscalDocumentParser
{
    private static readonly XNamespace Ns = "http://www.portalfiscal.inf.br/cte";

    public bool CanParse(XElement root) => root.Name == Ns + "cteProc" || root.Name == Ns + "CTe";

    public ParsedDocument Parse(XElement root)
    {
        var (info, key) = SefazEnvelope.Open(root, "CTe", "infCte", version: "4.00", model: "57");
        var ide = info.Child("ide");
        var emit = info.Child("emit");
        var issuer = emit.IssuerCnpj();
        var number = ide.Integer("nCT");
        var series = ide.Integer("serie");
        SefazEnvelope.EnsureKeyMatches(key, issuer, "57", series, number);

        return new ParsedDocument(
            DocumentType.CTE,
            "CT-e 4.00",
            key.Value,
            issuer,
            emit.Text("xNome"),
            info.OptionalChild("dest").Recipient(),
            ide.Timestamp("dhEmi"),
            emit.Text("enderEmit/UF"),
            number,
            series.ToString(System.Globalization.CultureInfo.InvariantCulture),
            info.Decimal("vPrest/vTPrest"),
            new CteDetails(
                ide.Text("CFOP"),
                DescribeModal(ide),
                ide.Text("xMunIni"),
                ide.Text("UFIni"),
                ide.Text("xMunFim"),
                ide.Text("UFFim"),
                info.OptionalDecimal("infCTeNorm/infCarga/vCarga"),
                SefazEnvelope.AuthorizationProtocol(root, "protCTe", "chCTe", key)));
    }

    private static string DescribeModal(XElement ide) => ide.Text("modal") switch
    {
        "01" => "Rodoviário",
        "02" => "Aéreo",
        "03" => "Aquaviário",
        "04" => "Ferroviário",
        "05" => "Dutoviário",
        "06" => "Multimodal",
        _ => throw XmlFields.Invalid(ide, "modal"),
    };
}
