namespace FiscalDocuments.Infrastructure.Persistence;

/// <summary>XML original compactado e cifrado, em tabela própria para não pesar nas listagens.</summary>
public sealed class DocumentContent
{
    public required Guid DocumentId { get; init; }

    public required byte[] CipherText { get; init; }
}
