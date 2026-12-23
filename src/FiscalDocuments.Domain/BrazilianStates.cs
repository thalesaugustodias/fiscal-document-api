namespace FiscalDocuments.Domain;

public static class BrazilianStates
{
    private static readonly HashSet<string> Codes =
    [
        "AC", "AL", "AM", "AP", "BA", "CE", "DF", "ES", "GO", "MA", "MG", "MS", "MT", "PA",
        "PB", "PE", "PI", "PR", "RJ", "RN", "RO", "RR", "RS", "SC", "SE", "SP", "TO",
    ];

    public static bool IsValid(string? uf) => uf is not null && Codes.Contains(uf);
}
