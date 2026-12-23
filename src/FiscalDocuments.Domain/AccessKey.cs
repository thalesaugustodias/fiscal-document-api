namespace FiscalDocuments.Domain;

/// <summary>
/// Chave de acesso de 44 posições da NF-e e do CT-e:
/// cUF(2) AAMM(4) CNPJ(14) modelo(2) série(3) número(9) tpEmis(1) código(8) DV(1).
/// </summary>
public sealed record AccessKey
{
    public const int Length = 44;

    private AccessKey(string value) => Value = value;

    public string Value { get; }

    public string IssuerId => Value[6..20];

    public string Model => Value[20..22];

    public int Series => int.Parse(Value.AsSpan(22, 3), System.Globalization.CultureInfo.InvariantCulture);

    public long Number => long.Parse(Value.AsSpan(25, 9), System.Globalization.CultureInfo.InvariantCulture);

    public static AccessKey Parse(string? value)
    {
        if (value is null
            || value.Length != Length
            || !value[..6].All(char.IsAsciiDigit)
            || !value[6..18].All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c))
            || !value[18..].All(char.IsAsciiDigit))
        {
            throw new DocumentValidationException("A chave de acesso deve ter 44 posições no formato fiscal.");
        }

        if (Modulo11.CheckDigit(value.AsSpan(0, Length - 1)) != value[^1] - '0')
        {
            throw new DocumentValidationException("O dígito verificador da chave de acesso é inválido.");
        }

        return new AccessKey(value);
    }

    public override string ToString() => Value;
}
