using System.Text;
using System.Text.Json;
using FiscalDocuments.Infrastructure.Persistence;
using FiscalDocuments.Tests.Shared;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace FiscalDocuments.IntegrationTests;

internal sealed class MessagingTests : ApiTestBase
{
    [Test]
    public async Task Uploaded_document_is_published_consumed_and_summarized()
    {
        var number = NextNumber();
        var id = await UploadNewAsync(SampleXml.Cte(number));

        await WaitForStatusAsync(id, "Completed");

        var summary = await GetAsync($"/api/v1/documents/{id}/processing-summary");
        summary.GetProperty("documentId").GetGuid().ShouldBe(id);
        summary.GetProperty("documentType").GetString().ShouldBe("CTE");
        summary.GetProperty("text").GetString()!.ShouldStartWith($"CT-e nº {number}");
        var message = await OutboxMessageAsync(id);
        message.PublishedAt.ShouldNotBeNull();
        summary.GetProperty("eventId").GetGuid().ShouldBe(message.Id);
    }

    [Test]
    public async Task Temporary_failure_is_retried_until_it_succeeds()
    {
        var id = await UploadFailingAsync(times: 2);

        await WaitForStatusAsync(id, "Completed");

        TestEnvironment.Faults.AttemptsFor(id).ShouldBe(3);
    }

    [Test]
    public async Task Exhausted_retries_go_to_the_dead_letter_queue()
    {
        var id = await UploadFailingAsync(times: int.MaxValue);

        await WaitForStatusAsync(id, "Failed");

        var body = await WaitForDeadLetterAsync(text => text.Contains(id.ToString(), StringComparison.Ordinal));
        JsonDocument.Parse(body).RootElement.GetProperty("eventType").GetString().ShouldBe("FiscalDocument.Processed");
        TestEnvironment.Faults.AttemptsFor(id).ShouldBe(3, "uma tentativa inicial e duas repetições");
    }

    [TestCase("isto não é json {0}")]
    [TestCase("{{\"eventId\":\"{0}\"}}")]
    public async Task Invalid_message_goes_straight_to_the_dead_letter_queue(string template)
    {
        var marker = Guid.NewGuid().ToString();
        await PublishAsync(template.Replace("{0}", marker, StringComparison.Ordinal).Replace("{{", "{", StringComparison.Ordinal).Replace("}}", "}", StringComparison.Ordinal));

        await WaitForDeadLetterAsync(text => text.Contains(marker, StringComparison.Ordinal));
    }

    [Test]
    public async Task Redelivered_event_does_not_change_the_summary()
    {
        var id = await UploadNewAsync(SampleXml.Nfe(NextNumber()));
        await WaitForStatusAsync(id, "Completed");
        var before = (await GetAsync($"/api/v1/documents/{id}/processing-summary")).GetRawText();

        await PublishAsync((await OutboxMessageAsync(id)).Payload);
        await EventuallyAsync(() => Task.FromResult(TestEnvironment.Faults.AttemptsFor(id) == 2), "segunda entrega do evento");

        // Um documento posterior concluído garante que a repetição já foi tratada.
        await WaitForStatusAsync(await UploadNewAsync(SampleXml.Nfe(NextNumber())), "Completed");
        (await GetAsync($"/api/v1/documents/{id}/processing-summary")).GetRawText().ShouldBe(before);
    }

    [Test]
    public async Task Broker_outage_delays_but_does_not_lose_events()
    {
        await TestEnvironment.Broker.StopAsync();
        Guid id;
        try
        {
            id = await UploadNewAsync(SampleXml.Nfe(NextNumber()));
            await EventuallyAsync(async () => (await OutboxMessageAsync(id)).Attempts > 0, "tentativa de publicação com o broker fora do ar");
            (await OutboxMessageAsync(id)).PublishedAt.ShouldBeNull();
        }
        finally
        {
            TestEnvironment.Broker.Start();
        }

        // Exige que publicador e consumidor se reconectem sozinhos.
        await WaitForStatusAsync(id, "Completed");
    }

    private static Task<OutboxMessage> OutboxMessageAsync(Guid documentId) => TestEnvironment.WithDbAsync(db =>
        db.Outbox.FromSql($"SELECT * FROM outbox_messages WHERE payload->>'documentId' = {documentId.ToString()}").AsNoTracking().SingleAsync());

    private static async Task PublishAsync(string body)
    {
        await using var connection = await TestEnvironment.ConnectToBrokerAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.BasicPublishAsync(TestEnvironment.Topology.Exchange, "fiscal.document.processed.nfe", Encoding.UTF8.GetBytes(body));
    }

    private static async Task<string> WaitForDeadLetterAsync(Func<string, bool> predicate)
    {
        await using var connection = await TestEnvironment.ConnectToBrokerAsync();
        await using var channel = await connection.CreateChannelAsync();
        string? found = null;
        await EventuallyAsync(
            async () =>
            {
                while (await channel.BasicGetAsync(TestEnvironment.Topology.DeadLetterQueue, autoAck: true) is { } message)
                {
                    var text = Encoding.UTF8.GetString(message.Body.Span);
                    if (predicate(text))
                    {
                        found = text;
                        return true;
                    }
                }

                return false;
            },
            "mensagem na DLQ");
        return found!;
    }

    private async Task<Guid> UploadFailingAsync(int times)
    {
        var xml = SampleXml.Nfe(NextNumber());
        var start = xml.IndexOf("Id=\"NFe", StringComparison.Ordinal) + 7;
        TestEnvironment.Faults.FailNext(xml.Substring(start, 44), times);
        return await UploadNewAsync(xml);
    }
}
