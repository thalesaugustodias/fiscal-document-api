using System.Xml.Linq;
using FiscalDocuments.Domain;

namespace FiscalDocuments.Application.Xml;

/// <summary>Um layout fiscal. Para suportar outro, implemente esta interface e registre-a na injeção de dependência.</summary>
public interface IFiscalDocumentParser
{
    /// <summary>Reconhece o layout pelo namespace e pelo elemento raiz, nunca pelo nome do arquivo.</summary>
    bool CanParse(XElement root);

    ParsedDocument Parse(XElement root);
}
