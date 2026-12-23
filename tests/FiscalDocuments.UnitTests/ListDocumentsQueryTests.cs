using FiscalDocuments.Api.Endpoints;
using FiscalDocuments.Application.Documents;
using FiscalDocuments.Domain;

namespace FiscalDocuments.UnitTests;

public class ListDocumentsQueryTests
{
    private static readonly ListDocumentsQuery Empty = new(null, null, null, null, null, null, null, null, null, null);

    [Test]
    public void Defaults_are_applied()
    {
        Empty.TryBuild(out var filter, out _).ShouldBeTrue();

        filter.ShouldBe(new DocumentFilter(1, 20, null, null, null, null, null, null, DocumentSort.ReceivedAt, Descending: true));
    }

    [Test]
    public void Values_are_normalized_and_period_uses_brasilia_days()
    {
        var query = Empty with { IssuedFrom = "2026-11-10", IssuedTo = "2026-11-10", Uf = "sp", Type = "nfe", Cnpj = "11.222.333/0001-81", SortBy = "issuedAt", SortDirection = "ASC" };

        query.TryBuild(out var filter, out _).ShouldBeTrue();

        filter.IssuedFrom.ShouldBe(new DateTimeOffset(2026, 11, 10, 3, 0, 0, TimeSpan.Zero));
        filter.IssuedUntil.ShouldBe(new DateTimeOffset(2026, 11, 11, 3, 0, 0, TimeSpan.Zero));
        filter.Uf.ShouldBe("SP");
        filter.Type.ShouldBe(DocumentType.NFE);
        filter.Cnpj!.Value.ShouldBe("11222333000181");
        filter.Sort.ShouldBe(DocumentSort.IssuedAt);
        filter.Descending.ShouldBeFalse();
    }

    [Test]
    public void All_errors_are_reported_together()
    {
        var query = new ListDocumentsQuery("0", "101", "2026-11-11", "2026-11-10", "123", "XX", "7", "x", "id", "up");

        query.TryBuild(out _, out var errors).ShouldBeFalse();

        errors.Keys.ShouldBe(["page", "pageSize", "issuedTo", "cnpj", "uf", "type", "status", "sortBy", "sortDirection"], ignoreOrder: true);
    }
}
