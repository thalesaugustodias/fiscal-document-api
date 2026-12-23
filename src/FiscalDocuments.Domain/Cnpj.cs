using System.Diagnostics.CodeAnalysis;

namespace FiscalDocuments.Domain;

/// <summary>
/// CNPJ sem máscara. Aceita o formato numérico e o alfanumérico (12 posições [0-9A-Z] + 2 dígitos verificadores),
/// cujo cálculo usa o valor ASCII do caractere menos 48.
/// </summary>
public sealed record Cnpj
{
    public const int Length = 14;

    private Cnpj(string value) => Value = value;

    public string Value { get; }

    /// <summary>Forma segura para logs: preserva apenas a raiz parcial e os dígitos finais.</summary>
    public string Masked => $"{Value[..4]}********{Value[12..]}";

    public static Cnpj Parse(string? input) =>
        TryParse(input, out var cnpj) ? cnpj : throw new DocumentValidationException("CNPJ inválido.");

    public static bool TryParse(string? input, [NotNullWhen(true)] out Cnpj? cnpj)
    {
        cnpj = null;
        if (input is null || input.Length > 32)
        {
            return false;
        }

        var value = new string([.. input.Trim().Where(c => c is not ('.' or '/' or '-'))]).ToUpperInvariant();
        if (value.Length != Length
            || !value[..12].All(char.IsAsciiLetterOrDigit)
            || !value[12..].All(char.IsAsciiDigit)
            || value.Distinct().Count() == 1)
        {
            return false;
        }

        if (CheckDigit(value.AsSpan(0, 12)) != value[12] - '0' || CheckDigit(value.AsSpan(0, 13)) != value[13] - '0')
        {
            return false;
        }

        cnpj = new Cnpj(value);
        return true;
    }

    public override string ToString() => Value;

    private static int CheckDigit(ReadOnlySpan<char> digits) => Modulo11.CheckDigit(digits);
}
