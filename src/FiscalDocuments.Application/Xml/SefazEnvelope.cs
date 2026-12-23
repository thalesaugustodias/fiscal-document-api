using System.Xml.Linq;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Xml;

/// <summary>Regras comuns a NF-e e CT-e: envelope com protocolo, versão e consistência da chave de acesso.</summary>
internal static class SefazEnvelope
{
    // Séries 890 a 909 são emitidas pelo fisco ou por terceiros: a chave traz o CNPJ de quem emitiu o arquivo.
    private const int FirstThirdPartySeries = 890;

    public static (XElement Info, AccessKey Key) Open(XElement root, string documentName, string infoName, string version, string model)
    {
        var document = root.Name.LocalName == documentName ? root : root.Child(documentName);
        var info = document.Child(infoName);
        if (info.Attribute("versao")?.Value != version)
        {
            throw new UnsupportedLayoutException($"Versão de layout não suportada para {documentName}; esperada: {version}.");
        }

        var actualModel = info.Text("ide/mod");
        if (actualModel != model)
        {
            throw new UnsupportedLayoutException($"Modelo fiscal não suportado para {documentName}; esperado: {model}.");
        }

        var id = info.Attribute("Id")?.Value;
        if (id is null || !id.StartsWith(documentName, StringComparison.Ordinal))
        {
            throw new DocumentValidationException($"O atributo Id de {infoName} está ausente ou é inválido.");
        }

        return (info, AccessKey.Parse(id[documentName.Length..]));
    }

    public static void EnsureKeyMatches(AccessKey key, Cnpj issuer, string model, long series, long number)
    {
        var issuerMatches = key.IssuerId == issuer.Value || series >= FirstThirdPartySeries;
        if (!issuerMatches || key.Model != model || key.Series != series || key.Number != number)
        {
            throw new DocumentValidationException("A chave de acesso não corresponde ao emitente, modelo, série ou número do documento.");
        }
    }

    /// <summary>Número do protocolo de autorização, quando o XML veio no envelope "proc" para a mesma chave.</summary>
    public static string? AuthorizationProtocol(XElement root, string protocolElement, string keyElement, AccessKey key)
    {
        var protocol = root.OptionalChild($"{protocolElement}/infProt");
        if (protocol is null)
        {
            return null;
        }

        if (protocol.Text(keyElement) != key.Value)
        {
            throw new DocumentValidationException("O protocolo de autorização pertence a outra chave de acesso.");
        }

        // 100: autorizado o uso; 150: autorizado fora de prazo.
        if (protocol.Text("cStat") is not ("100" or "150"))
        {
            throw new DocumentValidationException("O protocolo indica que o documento não foi autorizado.");
        }

        return protocol.Text("nProt");
    }
}
