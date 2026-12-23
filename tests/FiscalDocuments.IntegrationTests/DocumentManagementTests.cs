using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FiscalDocuments.Tests.Shared;

namespace FiscalDocuments.IntegrationTests;

internal sealed class DocumentManagementTests : ApiTestBase
{
    [Test]
    public async Task Lists_with_filters_sorting_and_pagination()
    {
        // Período exclusivo deste teste, para não depender dos demais.
        var totals = new[] { "30.00", "10.00", "20.00" };
        foreach (var total in totals)
        {
            await UploadNewAsync(SampleXml.Nfe(NextNumber(), "2020-05-10T23:30:00-03:00", total));
        }

        await UploadNewAsync(SampleXml.Nfe(NextNumber(), "2020-05-11T00:00:00-03:00", "99.00"));
        const string Day = "/api/v1/documents?issuedFrom=2020-05-10&issuedTo=2020-05-10";

        var first = await GetAsync($"{Day}&sortBy=totalAmount&sortDirection=asc&pageSize=2");
        Totals(first).ShouldBe([10m, 20m]);
        first.GetProperty("totalItems").GetInt64().ShouldBe(3);
        first.GetProperty("totalPages").GetInt32().ShouldBe(2);
        first.GetProperty("page").GetInt32().ShouldBe(1);
        first.GetProperty("pageSize").GetInt32().ShouldBe(2);

        Totals(await GetAsync($"{Day}&sortBy=totalAmount&sortDirection=asc&pageSize=2&page=2")).ShouldBe([30m]);
        Count(await GetAsync($"{Day}&uf=SP&type=NFE&cnpj=11.222.333%2F0001-81")).ShouldBe(3);
        Count(await GetAsync($"{Day}&cnpj=12ABC34501DE35")).ShouldBe(3, "o filtro também considera o destinatário");
        Count(await GetAsync($"{Day}&uf=RJ")).ShouldBe(0);
        Count(await GetAsync($"{Day}&type=CTE")).ShouldBe(0);
        Count(await GetAsync($"{Day}&cnpj=44455566000183")).ShouldBe(0);
        Count(await GetAsync($"{Day}&status=Failed")).ShouldBe(0);
    }

    [Test]
    public async Task Reports_every_invalid_filter()
    {
        var problem = await GetAsync("/api/v1/documents?pageSize=1000&uf=XX", HttpStatusCode.BadRequest);

        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).ShouldBe(["pageSize", "uf"], ignoreOrder: true);
    }

    [Test]
    public async Task Updates_annotations_with_optimistic_concurrency()
    {
        var id = await UploadNewAsync(SampleXml.Nfe(NextNumber()));

        using var updated = await PutAsync(id, new { notes = "conferido", internalReference = "PED-1", version = 1 });
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ReadAsync(updated);
        body.GetProperty("notes").GetString().ShouldBe("conferido");
        body.GetProperty("version").GetInt32().ShouldBe(2);

        using var stale = await PutAsync(id, new { notes = "outra", internalReference = (string?)null, version = 1 });
        await ShouldBeProblemAsync(stale, HttpStatusCode.Conflict, "version_conflict");
    }

    [Test]
    public async Task Simultaneous_updates_do_not_overwrite_each_other()
    {
        var id = await UploadNewAsync(SampleXml.Nfe(NextNumber()));

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            PutAsync(id, new { notes = $"edição {i}", internalReference = (string?)null, version = 1 })));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(9);
    }

    [Test]
    public async Task Refuses_to_change_fiscal_data_or_incomplete_bodies()
    {
        var id = await UploadNewAsync(SampleXml.Nfe(NextNumber()));

        using var fiscal = await PutAsync(id, new { notes = "x", internalReference = "y", version = 1, totalAmount = 1 });
        await ShouldBeProblemAsync(fiscal, HttpStatusCode.BadRequest, "invalid_request");
        using var incomplete = await PutAsync(id, new { notes = "x" });
        await ShouldBeProblemAsync(incomplete, HttpStatusCode.BadRequest, "invalid_request");
        using var tooLong = await PutAsync(id, new { notes = new string('a', 1001), internalReference = "y", version = 1 });
        await ShouldBeProblemAsync(tooLong, HttpStatusCode.UnprocessableEntity, "invalid_document");
    }

    [Test]
    public async Task Deleted_document_disappears_but_its_key_stays_reserved()
    {
        var xml = SampleXml.Nfe(NextNumber(), "2019-01-15T12:00:00-03:00");
        var id = await UploadNewAsync(xml);
        await WaitForStatusAsync(id, "Completed");
        var path = new Uri($"/api/v1/documents/{id}", UriKind.Relative);

        using var deleted = await Writer.DeleteAsync(path);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        foreach (var suffix in new[] { "", "/processing-summary", "/xml" })
        {
            using var missing = await Writer.GetAsync(new Uri(path + suffix, UriKind.Relative));
            await ShouldBeProblemAsync(missing, HttpStatusCode.NotFound, "document_not_found");
        }

        Count(await GetAsync("/api/v1/documents?issuedFrom=2019-01-15&issuedTo=2019-01-15")).ShouldBe(0);
        using var again = await Writer.DeleteAsync(path);
        await ShouldBeProblemAsync(again, HttpStatusCode.NotFound, "document_not_found");
        using var resent = await UploadAsync(xml);
        await ShouldBeProblemAsync(resent, HttpStatusCode.Conflict, "document_deleted");
    }

    private static decimal[] Totals(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("totalAmount").GetDecimal())];

    private static long Count(JsonElement page) => page.GetProperty("totalItems").GetInt64();

    private Task<HttpResponseMessage> PutAsync(Guid id, object body) =>
        Writer.PutAsJsonAsync(new Uri($"/api/v1/documents/{id}", UriKind.Relative), body);
}
