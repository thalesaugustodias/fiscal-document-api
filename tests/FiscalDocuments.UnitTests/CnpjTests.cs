using FiscalDocuments.Domain;

namespace FiscalDocuments.UnitTests;

public class CnpjTests
{
    [TestCase("11222333000181", "11222333000181")]
    [TestCase("11.222.333/0001-81", "11222333000181")]
    [TestCase("12.ABC.345/01DE-35", "12ABC34501DE35", Description = "Exemplo alfanumérico oficial da Receita Federal")]
    [TestCase("12abc34501de35", "12ABC34501DE35")]
    public void Accepts_valid_numbers(string input, string expected) => Cnpj.Parse(input).Value.ShouldBe(expected);

    [TestCase(null)]
    [TestCase("")]
    [TestCase("11222333000182")]
    [TestCase("1122233300018")]
    [TestCase("00000000000000")]
    [TestCase("12ABC34501DEAB")]
    [TestCase("１１２２２３３３０００１８１", Description = "Dígitos Unicode que não são ASCII")]
    public void Rejects_invalid_numbers(string? input) => Cnpj.TryParse(input, out _).ShouldBeFalse();

    [Test]
    public void Masked_form_hides_the_middle() => Cnpj.Parse("11222333000181").Masked.ShouldBe("1122********81");
}
