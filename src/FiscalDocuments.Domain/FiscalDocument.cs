namespace FiscalDocuments.Domain;

public sealed class FiscalDocument
{
    public const int NotesMaxLength = 1000;
    public const int InternalReferenceMaxLength = 60;

    // Usado pelo EF Core na materialização.
    private FiscalDocument()
    {
    }

    public Guid Id { get; private set; }

    public DocumentType Type { get; private set; }

    public string Layout { get; private set; } = null!;

    /// <summary>Chave fiscal nacional. É a identidade de negócio e a base da idempotência.</summary>
    public string FiscalKey { get; private set; } = null!;

    /// <summary>SHA-256 do XML normalizado. Distingue reenvio de conteúdo divergente para a mesma chave.</summary>
    public string ContentHash { get; private set; } = null!;

    public string IssuerCnpj { get; private set; } = null!;

    public string IssuerName { get; private set; } = null!;

    public TaxIdKind? RecipientTaxIdKind { get; private set; }

    public string? RecipientTaxId { get; private set; }

    public string? RecipientName { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public string Uf { get; private set; } = null!;

    public long Number { get; private set; }

    public string? Series { get; private set; }

    public decimal TotalAmount { get; private set; }

    public DocumentDetails Details { get; private set; } = null!;

    public ProcessingStatus Status { get; private set; }

    public string? Notes { get; private set; }

    public string? InternalReference { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    /// <summary>Controle de concorrência otimista das edições feitas por usuários.</summary>
    public int Version { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    public static FiscalDocument Create(ParsedDocument parsed, string contentHash, DateTimeOffset now)
    {
        if (!BrazilianStates.IsValid(parsed.Uf))
        {
            throw new DocumentValidationException("UF do emitente inválida.");
        }

        if (parsed.TotalAmount < 0)
        {
            throw new DocumentValidationException("O valor total não pode ser negativo.");
        }

        if (parsed.Number <= 0)
        {
            throw new DocumentValidationException("O número do documento deve ser maior que zero.");
        }

        return new FiscalDocument
        {
            Id = Guid.CreateVersion7(now),
            Type = parsed.Type,
            Layout = parsed.Layout,
            FiscalKey = parsed.FiscalKey,
            ContentHash = contentHash,
            IssuerCnpj = parsed.Issuer.Value,
            IssuerName = parsed.IssuerName,
            RecipientTaxIdKind = parsed.Recipient?.Kind,
            RecipientTaxId = parsed.Recipient?.TaxId,
            RecipientName = parsed.Recipient?.Name,
            IssuedAt = parsed.IssuedAt.ToUniversalTime(),
            Uf = parsed.Uf,
            Number = parsed.Number,
            Series = parsed.Series,
            TotalAmount = parsed.TotalAmount,
            Details = parsed.Details,
            Status = ProcessingStatus.Received,
            ReceivedAt = now,
            UpdatedAt = now,
            Version = 1,
        };
    }

    /// <summary>Só anotações internas são editáveis; os dados fiscais vêm do XML e são imutáveis.</summary>
    public void UpdateAnnotations(string? notes, string? internalReference, int expectedVersion, DateTimeOffset now)
    {
        EnsureEditable(expectedVersion);

        notes = Normalize(notes);
        internalReference = Normalize(internalReference);
        if (notes?.Length > NotesMaxLength)
        {
            throw new DocumentValidationException($"'notes' deve ter no máximo {NotesMaxLength} caracteres.");
        }

        if (internalReference?.Length > InternalReferenceMaxLength)
        {
            throw new DocumentValidationException($"'internalReference' deve ter no máximo {InternalReferenceMaxLength} caracteres.");
        }

        Notes = notes;
        InternalReference = internalReference;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>Exclusão lógica: documentos fiscais têm prazo legal de guarda.</summary>
    public void Delete(DateTimeOffset now)
    {
        if (IsDeleted)
        {
            throw new DocumentNotFoundException(Id);
        }

        DeletedAt = now;
        UpdatedAt = now;
        Version++;
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void EnsureEditable(int expectedVersion)
    {
        if (IsDeleted)
        {
            throw new DocumentNotFoundException(Id);
        }

        if (expectedVersion != Version)
        {
            throw new DocumentConflictException(
                "version_conflict",
                $"O documento foi alterado por outra operação (versão atual: {Version}). Consulte-o novamente antes de atualizar.");
        }
    }
}
