namespace FiscalDocuments.Domain;

/// <summary>Violação de regra de negócio. A mensagem é segura para ser exibida ao cliente.</summary>
public class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>O conteúdo não é um XML bem-formado e seguro.</summary>
public sealed class InvalidXmlException(string message) : DomainException("invalid_xml", message);

/// <summary>XML válido, mas de um tipo, versão ou layout que a aplicação não suporta.</summary>
public sealed class UnsupportedLayoutException(string message) : DomainException("unsupported_layout", message);

/// <summary>Layout reconhecido, mas com campos obrigatórios ausentes ou inconsistentes.</summary>
public sealed class DocumentValidationException(string message) : DomainException("invalid_document", message);

public sealed class DocumentNotFoundException(Guid id) : DomainException("document_not_found", $"Documento {id} não encontrado.");

public sealed class DocumentConflictException(string code, string message) : DomainException(code, message);
