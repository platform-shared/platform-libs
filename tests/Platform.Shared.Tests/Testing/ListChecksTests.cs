using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

/// <summary>Reading which index an <c>EXPLAIN</c> plan uses — the check a list test runs by the index's name.</summary>
[TestFixture]
public sealed class ListChecksTests
{
    [TestCase("Index Scan using ix_customers_name_id on customers p  (cost=0.15..8.17 rows=1 width=16)")]
    [TestCase("Index Only Scan using ix_customers_name_id on customers  (cost=0.15..8.17 rows=1 width=16)")]
    [TestCase("Index Scan Backward using ix_customers_name_id on customers p  (cost=0.28..166.41 rows=2019 width=914)")]
    [TestCase("Index Only Scan Backward using ix_customers_name_id on customers  (cost=0.28..60.41 rows=2019 width=16)")]
    [TestCase("Bitmap Heap Scan on customers\n  ->  Bitmap Index Scan on ix_customers_name_id  (cost=0.00..4.16 rows=1 width=0)")]
    public void ThePlanReadingTheIndex_ShouldBeRecognized(string plan)
        => ListChecks.PlanUsesIndex(plan, "ix_customers_name_id").Should().BeTrue();

    [TestCase("Index Scan using ix_customers_name_id_visible on customers  (cost=0.15..8.17 rows=1 width=16)")]
    [TestCase("Index Scan using ix_customers_registered_at_id on customers  (cost=0.15..8.17 rows=1 width=16)")]
    [TestCase("Seq Scan on customers  (cost=0.00..1.01 rows=1 width=16)")]
    public void APlanReadingAnotherIndexOrNone_ShouldNotCount(string plan)
        => ListChecks.PlanUsesIndex(plan, "ix_customers_name_id").Should().BeFalse();
}
