namespace FiscalDocuments.Domain;

public enum TaxIdKind
{
    CNPJ = 1,
    CPF = 2,
}

/// <summary>
/// Destinatário/tomador. Para pessoa física aplica minimização de dados (LGPD): só o CPF mascarado
/// é mantido e o nome é descartado. O dado integral existe apenas no XML original, cifrado.
/// </summary>
public sealed record Recipient(TaxIdKind Kind, string TaxId, string? Name)
{
    public static Recipient Company(Cnpj cnpj, string? name) => new(TaxIdKind.CNPJ, cnpj.Value, name);

    public static Recipient Person(string cpf)
    {
        if (cpf.Length != 11 || !cpf.All(char.IsAsciiDigit))
        {
            throw new DocumentValidationException("CPF do destinatário inválido.");
        }

        return new Recipient(TaxIdKind.CPF, $"***.{cpf[3..6]}.{cpf[6..9]}-**", null);
    }
}
