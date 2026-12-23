namespace FiscalDocuments.Domain;

internal static class Modulo11
{
    /// <summary>Módulo 11 com pesos de 2 a 9 da direita para a esquerda, usado no CNPJ e na chave de acesso.</summary>
    public static int CheckDigit(ReadOnlySpan<char> characters)
    {
        var sum = 0;
        var weight = 2;
        for (var i = characters.Length - 1; i >= 0; i--)
        {
            sum += (characters[i] - '0') * weight;
            weight = weight == 9 ? 2 : weight + 1;
        }

        var remainder = sum % 11;
        return remainder < 2 ? 0 : 11 - remainder;
    }
}
