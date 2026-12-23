using FiscalDocuments.Application.Abstractions;
using FiscalDocuments.Application.Documents;
using FiscalDocuments.Application.Messaging;
using FiscalDocuments.Application.Xml;
using FiscalDocuments.Domain;
using FiscalDocuments.Tests.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace FiscalDocuments.UnitTests;

public class HandlerTests
{
    private readonly InMemoryStore _store = new();
    private IngestDocumentHandler _ingest = null!;
    private ManageDocumentHandler _manage = null!;
    private GenerateSummaryHandler _summarize = null!;

    [SetUp]
    public void SetUp()
    {
        _store.Clear();
        _ingest = new IngestDocumentHandler(new FiscalXmlReader([new NfeParser()]), _store, TimeProvider.System, NullLogger<IngestDocumentHandler>.Instance);
        _manage = new ManageDocumentHandler(_store, TimeProvider.System, NullLogger<ManageDocumentHandler>.Instance);
        _summarize = new GenerateSummaryHandler(_store, TimeProvider.System, NullLogger<GenerateSummaryHandler>.Instance);
    }

    [Test]
    public async Task New_document_is_stored_with_its_event()
    {
        var result = await Ingest(SampleXml.Nfe());

        result.Created.ShouldBeTrue();
        var stored = _store.Events.ShouldHaveSingleItem();
        stored.DocumentId.ShouldBe(result.Document.Id);
        stored.DocumentType.ShouldBe("NFE");
        stored.EventType.ShouldBe("FiscalDocument.Processed");
        stored.Version.ShouldBe(1);
        stored.CorrelationId.ShouldBe("corr-1");
    }

    [Test]
    public async Task Resending_the_same_document_returns_the_existing_one_without_a_new_event()
    {
        var first = await Ingest(SampleXml.Nfe());
        var second = await Ingest(SampleXml.Nfe());

        second.Created.ShouldBeFalse();
        second.Document.Id.ShouldBe(first.Document.Id);
        _store.Events.Count.ShouldBe(1);
    }

    [Test]
    public async Task Same_key_with_different_content_is_a_conflict()
    {
        await Ingest(SampleXml.Nfe());

        var exception = await Should.ThrowAsync<DocumentConflictException>(() => Ingest(SampleXml.Nfe(total: "9999.99")));
        exception.Code.ShouldBe("divergent_content");
    }

    [Test]
    public async Task Resending_a_deleted_document_is_a_conflict()
    {
        var result = await Ingest(SampleXml.Nfe());
        await _manage.DeleteAsync(result.Document.Id, CancellationToken.None);

        var exception = await Should.ThrowAsync<DocumentConflictException>(() => Ingest(SampleXml.Nfe()));
        exception.Code.ShouldBe("document_deleted");
    }

    [Test]
    public async Task Managing_an_unknown_document_fails_as_not_found()
    {
        await Should.ThrowAsync<DocumentNotFoundException>(() => _manage.DeleteAsync(Guid.NewGuid(), CancellationToken.None));
        await Should.ThrowAsync<DocumentNotFoundException>(
            () => _manage.UpdateAsync(Guid.NewGuid(), new UpdateDocumentRequest("x", null, 1), CancellationToken.None));
    }

    [Test]
    public async Task Event_delivered_twice_generates_one_summary()
    {
        await Ingest(SampleXml.Nfe());
        var processed = _store.Events.Single();

        await _summarize.HandleAsync(processed, CancellationToken.None);
        await _summarize.HandleAsync(processed, CancellationToken.None);

        _store.Summaries.ShouldHaveSingleItem().EventId.ShouldBe(processed.EventId);
    }

    [Test]
    public async Task Summary_is_skipped_for_deleted_document()
    {
        var result = await Ingest(SampleXml.Nfe());
        await _manage.DeleteAsync(result.Document.Id, CancellationToken.None);

        await _summarize.HandleAsync(_store.Events.Single(), CancellationToken.None);

        _store.Summaries.ShouldBeEmpty();
    }

    [Test]
    public async Task Invalid_events_are_permanent_failures()
    {
        await Ingest(SampleXml.Nfe());
        var valid = _store.Events.Single();
        DocumentProcessedEvent[] invalid =
        [
            valid with { EventId = Guid.Empty },
            valid with { DocumentId = Guid.Empty },
            valid with { DocumentId = Guid.NewGuid() },
            valid with { EventType = "Outro" },
            valid with { Version = 2 },
        ];

        foreach (var processed in invalid)
        {
            await Should.ThrowAsync<InvalidMessageException>(() => _summarize.HandleAsync(processed, CancellationToken.None));
        }
    }

    private Task<IngestResult> Ingest(string xml) => _ingest.HandleAsync(SampleXml.Bytes(xml), "corr-1", CancellationToken.None);

    /// <summary>Implementação em memória das portas; a concorrência real é coberta nos testes de integração.</summary>
    private sealed class InMemoryStore : IDocumentStore, ISummaryStore
    {
        private readonly Dictionary<string, FiscalDocument> _documents = [];

        public List<DocumentProcessedEvent> Events { get; } = [];

        public List<ProcessingSummary> Summaries { get; } = [];

        public void Clear()
        {
            _documents.Clear();
            Events.Clear();
            Summaries.Clear();
        }

        public Task<bool> TryAddAsync(
            FiscalDocument document, ReadOnlyMemory<byte> originalXml, DocumentProcessedEvent processedEvent, CancellationToken cancellationToken)
        {
            var added = _documents.TryAdd(document.FiscalKey, document);
            if (added)
            {
                Events.Add(processedEvent);
            }

            return Task.FromResult(added);
        }

        public Task<FiscalDocument?> FindByFiscalKeyAsync(string fiscalKey, CancellationToken cancellationToken) =>
            Task.FromResult(_documents.GetValueOrDefault(fiscalKey));

        public Task<FiscalDocument?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(_documents.Values.SingleOrDefault(d => d.Id == id && !d.IsDeleted));

        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<FiscalDocument?> FindDocumentAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(_documents.Values.SingleOrDefault(d => d.Id == id));

        public Task<bool> TryCompleteAsync(ProcessingSummary summary, CancellationToken cancellationToken)
        {
            if (Summaries.Any(s => s.DocumentId == summary.DocumentId))
            {
                return Task.FromResult(false);
            }

            Summaries.Add(summary);
            return Task.FromResult(true);
        }

        public Task MarkFailedAsync(Guid id, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
