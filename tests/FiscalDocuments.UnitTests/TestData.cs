using FiscalDocuments.Domain;

namespace FiscalDocuments.UnitTests;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    public static ParsedDocument Parsed(string key = "chave-1", string uf = "SP", decimal total = 1234567.8m, long number = 42) => new(
        DocumentType.NFE,
        "NF-e 4.00",
        key,
        Cnpj.Parse("11222333000181"),
        "Comercial Exemplo Ltda",
        null,
        new DateTimeOffset(2026, 11, 30, 22, 0, 0, TimeSpan.FromHours(-3)),
        uf,
        number,
        "1",
        total,
        new NfeDetails("Venda", 3, total, 10m, null));

    public static FiscalDocument Document() => FiscalDocument.Create(Parsed(), "hash", Now);
}
