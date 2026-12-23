using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Xml;

public sealed class FiscalXmlReader(IEnumerable<IFiscalDocumentParser> parsers)
{
    private const int MaxDepth = 64;

    public async Task<(ParsedDocument Document, string ContentHash)> ReadAsync(ReadOnlyMemory<byte> xml, CancellationToken cancellationToken)
    {
        var root = await LoadAsync(xml, cancellationToken);
        var parser = parsers.FirstOrDefault(p => p.CanParse(root))
            ?? throw new UnsupportedLayoutException(
                "Layout não suportado. São aceitos: NF-e 4.00 (modelo 55), CT-e 4.00 (modelo 57) e NFS-e do Padrão Nacional 1.x.");

        return (parser.Parse(root), ComputeHash(root));
    }

    private static async Task<XElement> LoadAsync(ReadOnlyMemory<byte> xml, CancellationToken cancellationToken)
    {
        // DTD proibido e sem resolver: bloqueia XXE e expansão de entidades antes de qualquer processamento.
        var settings = new XmlReaderSettings
        {
            Async = true,
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        };

        try
        {
            await EnsureDepthAsync(xml, settings, cancellationToken);

            using var stream = new MemoryStream(xml.ToArray(), writable: false);
            using var reader = XmlReader.Create(stream, settings);
            var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
            return document.Root!;
        }
        catch (XmlException)
        {
            // A mensagem original pode conter trechos do documento; por isso não é repassada.
            throw new InvalidXmlException("O arquivo não é um XML bem-formado ou contém construções proibidas, como DTD.");
        }
    }

    private static async Task EnsureDepthAsync(ReadOnlyMemory<byte> xml, XmlReaderSettings settings, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(xml.ToArray(), writable: false);
        using var reader = XmlReader.Create(stream, settings);
        while (await reader.ReadAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.Depth > MaxDepth)
            {
                throw new InvalidXmlException($"O XML excede a profundidade máxima de {MaxDepth} níveis.");
            }
        }
    }

    /// <summary>Hash do XML sem comentários nem espaços de formatação: reindentar o arquivo não o torna "diferente".</summary>
    private static string ComputeHash(XElement root) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting))));
}
