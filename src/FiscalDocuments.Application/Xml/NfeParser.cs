using System.Xml.Linq;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Xml;

/// <summary>NF-e 4.00, modelo 55, com ou sem o envelope nfeProc.</summary>
public sealed class NfeParser : IFiscalDocumentParser
{
    private static readonly XNamespace Ns = "http://www.portalfiscal.inf.br/nfe";

    public bool CanParse(XElement root) => root.Name == Ns + "nfeProc" || root.Name == Ns + "NFe";

    public ParsedDocument Parse(XElement root)
    {
        var (info, key) = SefazEnvelope.Open(root, "NFe", "infNFe", version: "4.00", model: "55");
        var ide = info.Child("ide");
        var emit = info.Child("emit");
        var totals = info.Child("total/ICMSTot");
        var issuer = emit.IssuerCnpj();
        var number = ide.Integer("nNF");
        var series = ide.Integer("serie");
        SefazEnvelope.EnsureKeyMatches(key, issuer, "55", series, number);

        var itemCount = info.Elements(Ns + "det").Count();
        if (itemCount == 0)
        {
            throw new DocumentValidationException("A NF-e não contém itens.");
        }

        return new ParsedDocument(
            DocumentType.NFE,
            "NF-e 4.00",
            key.Value,
            issuer,
            emit.Text("xNome"),
            info.OptionalChild("dest").Recipient(),
            ide.Timestamp("dhEmi"),
            emit.Text("enderEmit/UF"),
            number,
            series.ToString(System.Globalization.CultureInfo.InvariantCulture),
            totals.Decimal("vNF"),
            new NfeDetails(
                ide.Text("natOp"),
                itemCount,
                totals.Decimal("vProd"),
                totals.Decimal("vICMS"),
                SefazEnvelope.AuthorizationProtocol(root, "protNFe", "chNFe", key)));
    }
}
