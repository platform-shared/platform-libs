namespace Sample.Infrastructure;

/// <summary>An infrastructure that keeps its rules: a query of its own is its business.</summary>
public static class Store
{
    public static IQueryable<int> All() => Enumerable.Range(1, 3).AsQueryable();
}
