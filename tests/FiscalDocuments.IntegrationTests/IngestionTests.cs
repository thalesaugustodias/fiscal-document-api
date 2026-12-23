using System.Net;
using System.Text;
using FiscalDocuments.Infrastructure.Persistence;
using FiscalDocuments.Tests.Shared;
using Microsoft.EntityFrameworkCore;

namespace FiscalDocuments.IntegrationTests;

internal sealed class IngestionTests : ApiTestBase
{
    [Test]
    public async Task Stores_each_supported_type([Values("NFE", "CTE", "NFSE")] string type)
    {
        var number = NextNumber();
        var xml = type switch { "NFE" => SampleXml.Nfe(number), "CTE" => SampleXml.Cte(number), _ => SampleXml.Nfse(number) };

        using var response = await UploadAsync(xml);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await ReadAsync(response);
        created.GetProperty("type").GetString().ShouldBe(type);
        created.GetProperty("status").GetString().ShouldBe("Received");
        created.GetProperty("duplicate").GetBoolean().ShouldBeFalse();

        var document = await GetAsync(response.Headers.Location!.PathAndQuery);
        document.GetProperty("id").GetGuid().ShouldBe(created.GetProperty("id").GetGuid());
        document.GetProperty("number").GetInt64().ShouldBe(number);
        document.GetProperty("details").GetProperty("kind").GetString().ShouldBe(type);
    }

    [Test]
    public async Task Never_exposes_the_cpf_of_a_natural_person()
    {
        var id = await UploadNewAsync(SampleXml.Nfse(NextNumber()));

        var body = (await GetAsync($"/api/v1/documents/{id}")).GetRawText();

        body.ShouldContain("***.456.789-**");
        body.ShouldNotContain("12345678909");
        body.ShouldNotContain("Pessoa Fict");
    }

    [Test]
    public async Task Resending_returns_the_existing_document()
    {
        var xml = SampleXml.Nfe(NextNumber());
        var id = await UploadNewAsync(xml);

        using var response = await UploadAsync(xml);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadAsync(response);
        body.GetProperty("id").GetGuid().ShouldBe(id);
        body.GetProperty("duplicate").GetBoolean().ShouldBeTrue();
    }

    [Test]
    public async Task Concurrent_uploads_of_the_same_document_create_it_once()
    {
        var xml = SampleXml.Nfe(NextNumber());

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => UploadAsync(xml)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(19);
        var ids = await Task.WhenAll(responses.Select(async r => (await ReadAsync(r)).GetProperty("id").GetGuid()));
        var id = ids.Distinct().ShouldHaveSingleItem();
        (await EventCountAsync(id)).ShouldBe(1);
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Test]
    public async Task Same_key_with_different_content_is_a_conflict()
    {
        var number = NextNumber();
        await UploadNewAsync(SampleXml.Nfe(number));

        using var response = await UploadAsync(SampleXml.Nfe(number, total: "1.00"));

        await ShouldBeProblemAsync(response, HttpStatusCode.Conflict, "divergent_content");
    }

    [Test]
    public async Task Rejects_invalid_files_with_the_proper_status()
    {
        using var malformed = await UploadAsync("<NFe>");
        await ShouldBeProblemAsync(malformed, HttpStatusCode.BadRequest, "invalid_xml");

        using var xxe = await UploadAsync("<!DOCTYPE r [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><r>&x;</r>");
        await ShouldBeProblemAsync(xxe, HttpStatusCode.BadRequest, "invalid_xml");

        using var empty = await UploadAsync(string.Empty);
        await ShouldBeProblemAsync(empty, HttpStatusCode.BadRequest, "empty_file");

        using var unknown = await UploadAsync("<pedido/>");
        await ShouldBeProblemAsync(unknown, HttpStatusCode.UnprocessableEntity, "unsupported_layout");

        using var incomplete = await UploadAsync(SampleXml.Nfe(NextNumber()).Replace("<natOp>Venda de mercadoria</natOp>", string.Empty, StringComparison.Ordinal));
        await ShouldBeProblemAsync(incomplete, HttpStatusCode.UnprocessableEntity, "invalid_document");

        using var wrongExtension = await UploadAsync(Writer, SampleXml.Bytes(SampleXml.Nfe(NextNumber())), "nota.pdf");
        await ShouldBeProblemAsync(wrongExtension, HttpStatusCode.UnsupportedMediaType, "unsupported_file");

        using var tooLarge = await UploadAsync(Writer, new byte[(2 * 1024 * 1024) + 1]);
        await ShouldBeProblemAsync(tooLarge, HttpStatusCode.RequestEntityTooLarge, "file_too_large");

        using var notMultipart = await Writer.PostAsync(
            new Uri("/api/v1/documents", UriKind.Relative), new StringContent("<a/>", Encoding.UTF8, "application/xml"));
        await ShouldBeProblemAsync(notMultipart, HttpStatusCode.UnsupportedMediaType, null);

        using var withoutFile = await Writer.PostAsync(
            new Uri("/api/v1/documents", UriKind.Relative), new MultipartFormDataContent { { new StringContent("x"), "outro" } });
        await ShouldBeProblemAsync(withoutFile, HttpStatusCode.BadRequest, "invalid_request");
    }

    [Test]
    public async Task Original_xml_is_encrypted_at_rest_and_available_only_to_writers()
    {
        var xml = SampleXml.Nfe(NextNumber());
        var id = await UploadNewAsync(xml);

        var stored = await TestEnvironment.WithDbAsync(db => db.Contents.Where(c => c.DocumentId == id).Select(c => c.CipherText).SingleAsync());
        Encoding.UTF8.GetString(stored).ShouldNotContain("Comercial Exemplo");

        var path = new Uri($"/api/v1/documents/{id}/xml", UriKind.Relative);
        using var allowed = await Writer.GetAsync(path);
        (await allowed.Content.ReadAsStringAsync()).ShouldBe(xml);
        using var forbidden = await Reader.GetAsync(path);
        await ShouldBeProblemAsync(forbidden, HttpStatusCode.Forbidden, null);
    }

    [Test]
    public async Task Migrations_match_the_model()
    {
        var pending = await TestEnvironment.WithDbAsync(async db =>
            (await db.Database.GetPendingMigrationsAsync()).Any() || db.Database.HasPendingModelChanges());
        pending.ShouldBeFalse();
    }

    private static Task<int> EventCountAsync(Guid documentId) => TestEnvironment.WithDbAsync(db =>
        db.Set<OutboxMessage>().FromSql($"SELECT * FROM outbox_messages WHERE payload->>'documentId' = {documentId.ToString()}").CountAsync());
}
