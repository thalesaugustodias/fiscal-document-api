using FiscalDocuments.Domain;

namespace FiscalDocuments.UnitTests;

public class FiscalDocumentTests
{
    [Test]
    public void New_document_starts_as_received_with_utc_dates()
    {
        var document = TestData.Document();

        document.Status.ShouldBe(ProcessingStatus.Received);
        document.Version.ShouldBe(1);
        document.IssuedAt.Offset.ShouldBe(TimeSpan.Zero);
        document.IssuedAt.ShouldBe(new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.Zero));
    }

    [TestCase("XX", 1, 1)]
    [TestCase("SP", -1, 1)]
    [TestCase("SP", 1, 0)]
    public void Invariants_are_enforced(string uf, int total, int number) =>
        Should.Throw<DocumentValidationException>(() => FiscalDocument.Create(TestData.Parsed(uf: uf, total: total, number: number), "hash", TestData.Now));

    [Test]
    public void Update_changes_only_annotations()
    {
        var document = TestData.Document();
        var later = TestData.Now.AddHours(1);

        document.UpdateAnnotations("  conferido ", " ", expectedVersion: 1, later);

        document.Notes.ShouldBe("conferido");
        document.InternalReference.ShouldBeNull();
        document.UpdatedAt.ShouldBe(later);
        document.Version.ShouldBe(2);
        document.FiscalKey.ShouldBe("chave-1");
    }

    [Test]
    public void Update_with_stale_version_is_a_conflict()
    {
        var document = TestData.Document();
        document.UpdateAnnotations("primeira", null, 1, TestData.Now);

        Should.Throw<DocumentConflictException>(() => document.UpdateAnnotations("segunda", null, 1, TestData.Now));
        document.Notes.ShouldBe("primeira");
    }

    [Test]
    public void Update_enforces_maximum_lengths()
    {
        var document = TestData.Document();

        Should.Throw<DocumentValidationException>(() => document.UpdateAnnotations(new string('a', 1001), null, 1, TestData.Now));
        Should.Throw<DocumentValidationException>(() => document.UpdateAnnotations(null, new string('a', 61), 1, TestData.Now));
        document.Version.ShouldBe(1);
    }

    [Test]
    public void Deleted_document_cannot_be_changed_or_deleted_again()
    {
        var document = TestData.Document();
        document.Delete(TestData.Now);

        document.IsDeleted.ShouldBeTrue();
        Should.Throw<DocumentNotFoundException>(() => document.UpdateAnnotations("x", null, document.Version, TestData.Now));
        Should.Throw<DocumentNotFoundException>(() => document.Delete(TestData.Now));
    }

    [Test]
    public void Summary_describes_the_document()
    {
        var document = TestData.Document();
        var eventId = Guid.NewGuid();

        var summary = ProcessingSummary.Create(document, eventId, TestData.Now);

        summary.DocumentId.ShouldBe(document.Id);
        summary.EventId.ShouldBe(eventId);
        summary.ConsumedAt.ShouldBe(TestData.Now);
        summary.Text.ShouldBe("NF-e nº 42, série 1, emitente Comercial Exemplo Ltda (SP), valor total R$ 1.234.567,80; 3 item(ns), ICMS R$ 10,00.");
    }
}
