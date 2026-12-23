using System.Text;
using FiscalDocuments.Application.Xml;
using FiscalDocuments.Domain;
using FiscalDocuments.Tests.Shared;

namespace FiscalDocuments.UnitTests;

public class FiscalXmlReaderTests
{
    private readonly FiscalXmlReader _reader = new([new NfeParser(), new CteParser(), new NationalNfseParser()]);

    [Test]
    public async Task Extracts_nfe()
    {
        var document = await Parse(SampleXml.Nfe());

        document.Type.ShouldBe(DocumentType.NFE);
        document.Layout.ShouldBe("NF-e 4.00");
        document.FiscalKey.Length.ShouldBe(44);
        document.Issuer.Value.ShouldBe(SampleXml.IssuerCnpj);
        document.IssuerName.ShouldBe("Comercial Exemplo Ltda");
        document.Recipient.ShouldBe(new Recipient(TaxIdKind.CNPJ, "12ABC34501DE35", "Cliente Exemplo S.A."));
        document.IssuedAt.ShouldBe(new DateTimeOffset(2026, 11, 10, 14, 30, 0, TimeSpan.FromHours(-3)));
        document.Uf.ShouldBe("SP");
        document.Number.ShouldBe(1001);
        document.Series.ShouldBe("1");
        document.TotalAmount.ShouldBe(1250.50m);
        document.Details.ShouldBe(new NfeDetails("Venda de mercadoria", 2, 1250.50m, 225.09m, "135000000000001"));
    }

    [Test]
    public async Task Extracts_cte()
    {
        var document = await Parse(SampleXml.Cte());

        document.Type.ShouldBe(DocumentType.CTE);
        document.Uf.ShouldBe("PR");
        document.Number.ShouldBe(2001);
        document.TotalAmount.ShouldBe(890.75m);
        document.Details.ShouldBe(new CteDetails("6353", "Rodoviário", "Curitiba", "PR", "São Paulo", "SP", 15000m, "141000000000001"));
    }

    [Test]
    public async Task Extracts_national_nfse_and_minimizes_personal_data()
    {
        var document = await Parse(SampleXml.Nfse());

        document.Type.ShouldBe(DocumentType.NFSE);
        document.Layout.ShouldBe("NFS-e Nacional 1.00");
        document.FiscalKey.Length.ShouldBe(50);
        document.Number.ShouldBe(3001);
        document.TotalAmount.ShouldBe(500m);
        document.Recipient.ShouldBe(new Recipient(TaxIdKind.CPF, "***.456.789-**", null));
        document.Details.ShouldBe(new NfseDetails("3550308", "010701", "3001", new DateOnly(2026, 11, 15), 500m));
    }

    [Test]
    public async Task Accepts_nfe_without_authorization_envelope()
    {
        var xml = SampleXml.Nfe();
        var start = xml.IndexOf("<NFe>", StringComparison.Ordinal);
        var end = xml.IndexOf("</NFe>", StringComparison.Ordinal) + "</NFe>".Length;
        var bare = xml[start..end].Replace("<NFe>", "<NFe xmlns=\"http://www.portalfiscal.inf.br/nfe\">", StringComparison.Ordinal);

        var document = await Parse(bare);

        document.Details.ShouldBeOfType<NfeDetails>().AuthorizationProtocol.ShouldBeNull();
    }

    [TestCase("<root/>", Description = "XML qualquer")]
    [TestCase("<NFe><infNFe/></NFe>", Description = "Raiz de NF-e sem o namespace oficial")]
    [TestCase("<CompNfse xmlns=\"http://www.abrasf.org.br/nfse.xsd\"/>", Description = "NFS-e ABRASF, não suportada")]
    [TestCase("<NFSe xmlns=\"http://www.sped.fazenda.gov.br/nfse\" versao=\"2.00\"/>")]
    public async Task Rejects_unknown_layouts(string xml) =>
        await Should.ThrowAsync<UnsupportedLayoutException>(() => Parse(xml));

    [TestCase("versao=\"4.00\" Id", "versao=\"3.10\" Id")]
    [TestCase("<mod>55</mod>", "<mod>65</mod>", Description = "NFC-e")]
    public async Task Rejects_unsupported_nfe_version_or_model(string original, string replacement) =>
        await Should.ThrowAsync<UnsupportedLayoutException>(() => Parse(Replace(SampleXml.Nfe(), original, replacement)));

    [TestCase("<natOp>Venda de mercadoria</natOp>", "", "ide/natOp")]
    [TestCase("<vNF>1250.50</vNF>", "<vNF>1.250,50</vNF>", "ICMSTot/vNF")]
    [TestCase("<vNF>1250.50</vNF>", "<vNF>-1</vNF>", "ICMSTot/vNF")]
    [TestCase("2026-11-10T14:30:00-03:00", "10/11/2026", "ide/dhEmi")]
    [TestCase("<CNPJ>11222333000181</CNPJ>", "<CNPJ>11222333000182</CNPJ>", "emit/CNPJ")]
    [TestCase("<nNF>1001</nNF>", "<nNF>1002</nNF>", "chave de acesso")]
    [TestCase("<serie>1</serie>", "<serie>2</serie>", "chave de acesso")]
    [TestCase("<cStat>100</cStat>", "<cStat>302</cStat>", "não foi autorizado")]
    public async Task Rejects_inconsistent_nfe_naming_the_field(string original, string replacement, string expectedMessage)
    {
        var exception = await Should.ThrowAsync<DocumentValidationException>(() => Parse(Replace(SampleXml.Nfe(), original, replacement)));
        exception.Message.ShouldContain(expectedMessage);
    }

    [Test]
    public async Task Rejects_access_key_with_wrong_check_digit()
    {
        var xml = SampleXml.Nfe();
        var key = (await Parse(xml)).FiscalKey;
        var wrongDigit = key[^1] == '9' ? '0' : (char)(key[^1] + 1);

        await Should.ThrowAsync<DocumentValidationException>(() => Parse(xml.Replace(key, key[..^1] + wrongDigit, StringComparison.Ordinal)));
    }

    [Test]
    public async Task Rejects_nfse_whose_key_belongs_to_another_number() =>
        await Should.ThrowAsync<DocumentValidationException>(() => Parse(Replace(SampleXml.Nfse(), "<nNFSe>3001<", "<nNFSe>3002<")));

    [TestCase("")]
    [TestCase("não é xml")]
    [TestCase("<NFe>")]
    public async Task Rejects_malformed_xml(string xml) => await Should.ThrowAsync<InvalidXmlException>(() => Parse(xml));

    [Test]
    public async Task Rejects_external_entities_without_leaking_file_contents()
    {
        var secret = Path.GetTempFileName();
        await File.WriteAllTextAsync(secret, "conteudo-secreto");
        try
        {
            var xml = $"<!DOCTYPE r [<!ENTITY x SYSTEM \"{new Uri(secret)}\">]><r>&x;</r>";
            var exception = await Should.ThrowAsync<InvalidXmlException>(() => Parse(xml));
            exception.ToString().ShouldNotContain("conteudo-secreto");
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [Test]
    public async Task Rejects_entity_expansion()
    {
        const string Bomb = "<!DOCTYPE r [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;\">]><r>&c;</r>";
        await Should.ThrowAsync<InvalidXmlException>(() => Parse(Bomb));
    }

    [Test]
    public async Task Rejects_excessive_nesting()
    {
        var xml = string.Concat(Enumerable.Repeat("<a>", 5000)) + string.Concat(Enumerable.Repeat("</a>", 5000));
        await Should.ThrowAsync<InvalidXmlException>(() => Parse(xml));
    }

    [Test]
    public async Task Content_hash_ignores_formatting_but_not_data()
    {
        var original = SampleXml.Nfe();
        var minified = string.Concat(original.Split('\n').Select(line => line.Trim()));

        var hash = await Hash(original);

        (await Hash(minified)).ShouldBe(hash);
        (await Hash(Replace(original, "<xProd>Produto de exemplo A", "<xProd>Outro produto"))).ShouldNotBe(hash);
    }

    private static string Replace(string xml, string original, string replacement)
    {
        xml.ShouldContain(original);
        return xml.Replace(original, replacement, StringComparison.Ordinal);
    }

    private async Task<ParsedDocument> Parse(string xml) => (await _reader.ReadAsync(Encoding.UTF8.GetBytes(xml), CancellationToken.None)).Document;

    private async Task<string> Hash(string xml) => (await _reader.ReadAsync(Encoding.UTF8.GetBytes(xml), CancellationToken.None)).ContentHash;
}
