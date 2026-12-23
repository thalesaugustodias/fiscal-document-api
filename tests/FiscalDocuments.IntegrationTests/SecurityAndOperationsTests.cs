using System.Net;
using FiscalDocuments.Tests.Shared;

namespace FiscalDocuments.IntegrationTests;

internal sealed class SecurityAndOperationsTests : ApiTestBase
{
    [TestCase(null)]
    [TestCase("chave-errada")]
    public async Task Requires_a_valid_api_key(string? key)
    {
        using var client = TestEnvironment.CreateClient(key);

        using var response = await client.GetAsync(new Uri("/api/v1/documents", UriKind.Relative));

        await ShouldBeProblemAsync(response, HttpStatusCode.Unauthorized, null);
    }

    [Test]
    public async Task Reader_key_cannot_change_anything()
    {
        using var upload = await UploadAsync(Reader, SampleXml.Bytes(SampleXml.Nfe(NextNumber())));
        await ShouldBeProblemAsync(upload, HttpStatusCode.Forbidden, null);

        using var delete = await Reader.DeleteAsync(new Uri($"/api/v1/documents/{Guid.NewGuid()}", UriKind.Relative));
        await ShouldBeProblemAsync(delete, HttpStatusCode.Forbidden, null);
    }

    [Test]
    public async Task Responses_carry_security_headers_and_correlation_id()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/v1/documents/{Guid.NewGuid()}", UriKind.Relative));
        request.Headers.Add("X-Correlation-Id", "pedido-123");

        using var response = await Reader.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Headers.GetValues("X-Correlation-Id").ShouldBe(["pedido-123"]);
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        (await ReadAsync(response)).GetProperty("correlationId").GetString().ShouldBe("pedido-123");
    }

    [Test]
    public async Task Unsafe_correlation_id_is_replaced()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/health", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", "valor com espaços {injetado}");

        using var response = await Reader.SendAsync(request);

        response.Headers.GetValues("X-Correlation-Id").Single().ShouldMatch("^[0-9a-f]{32}$");
    }

    [TestCase("/health")]
    [TestCase("/health/ready")]
    [TestCase("/swagger/v1/swagger.json")]
    public async Task Operational_endpoints_are_public(string path)
    {
        using var client = TestEnvironment.CreateClient(null);

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
