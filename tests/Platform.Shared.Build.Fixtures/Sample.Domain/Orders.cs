namespace Sample.Domain;

/// <summary>A domain that queries: the query's operators are the infrastructure's.</summary>
public static class Orders
{
    public static int Open(IQueryable<int> orders) => orders.Count(o => o > 0);
}
