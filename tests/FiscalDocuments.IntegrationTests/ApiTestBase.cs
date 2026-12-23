using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FiscalDocuments.Tests.Shared;

namespace FiscalDocuments.IntegrationTests;

internal abstract class ApiTestBase
{
    private static int _nextNumber = 500_000;

    protected HttpClient Writer { get; private set; } = null!;

    protected HttpClient Reader { get; private set; } = null!;

    [OneTimeSetUp]
    public void CreateClients()
    {
        Writer = TestEnvironment.CreateClient(TestEnvironment.WriterKey);
        Reader = TestEnvironment.CreateClient(TestEnvironment.ReaderKey);
    }

    [OneTimeTearDown]
    public void DisposeClients()
    {
        Writer.Dispose();
        Reader.Dispose();
    }

    protected static int NextNumber() => Interlocked.Increment(ref _nextNumber);

    protected static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] content, string fileName = "documento.xml")
    {
        using var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/xml");
        using var form = new MultipartFormDataContent { { file, "file", fileName } };
        return await client.PostAsync(new Uri("/api/v1/documents", UriKind.Relative), form);
    }

    protected Task<HttpResponseMessage> UploadAsync(string xml) => UploadAsync(Writer, SampleXml.Bytes(xml));

    protected async Task<Guid> UploadNewAsync(string xml)
    {
        using var response = await UploadAsync(xml);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await ReadAsync(response)).GetProperty("id").GetGuid();
    }

    protected async Task<JsonElement> GetAsync(string path, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await Reader.GetAsync(new Uri(path, UriKind.Relative));
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync());
        return await ReadAsync(response);
    }

    protected static Task<JsonElement> ReadAsync(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();

    protected static async Task ShouldBeProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? code)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(status, body);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var problem = JsonDocument.Parse(body).RootElement;
        problem.GetProperty("correlationId").GetString().ShouldNotBeNullOrEmpty();
        body.ShouldNotContain("   at ");
        if (code is not null)
        {
            problem.GetProperty("code").GetString().ShouldBe(code);
        }
    }

    protected static async Task EventuallyAsync(Func<Task<bool>> condition, string description, int timeoutSeconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Não ocorreu em {timeoutSeconds}s: {description}");
    }

    protected Task WaitForStatusAsync(Guid id, string status) => EventuallyAsync(
        async () => (await GetAsync($"/api/v1/documents/{id}")).GetProperty("status").GetString() == status,
        $"documento {id} com status {status}");
}
