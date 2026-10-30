using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Platform.Shared.Kernel.Paging;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// Reads one page of a registry — an admin table where "page N of M" matters: in the order the request names (only
/// fields its <see cref="ListSpec{TEntity}"/> declares, the id last, so the order is total and the pages never
/// overlap), skipping the earlier pages, with the total of the filtered rows. Applied inside a repository — no
/// <see cref="IQueryable{T}"/> leaves it. A list that changes while it is read is a feed (<see cref="CursorPaging"/>).
/// </summary>
public static class OffsetPaging
{
    /// <summary>The page <paramref name="request"/> asks for, from <paramref name="source"/> (already filtered).</summary>
    public static async Task<OffsetPage<TEntity>> ToOffsetPageAsync<TEntity>(
        this IQueryable<TEntity> source, ListSpec<TEntity> spec, OffsetPageRequest request, CancellationToken ct = default)
        where TEntity : class
    {
        var total = await source.LongCountAsync(ct);
        var items = await source.ToOffsetQuery(spec, request).ToListAsync(ct);
        return new OffsetPage<TEntity>(items, total);
    }

    /// <summary>
    /// The query behind <see cref="ToOffsetPageAsync{TEntity}"/>, not executed — for the index check of a list test.
    /// </summary>
    public static IQueryable<TEntity> ToOffsetQuery<TEntity>(
        this IQueryable<TEntity> source, ListSpec<TEntity> spec, OffsetPageRequest request)
        where TEntity : class
    {
        var query = source.Expression;
        var first = true;
        foreach (var field in spec.Sorts.Parse(request.Sort).Fields)
        {
            var (key, _) = spec.KeyOf(field.Name);
            var method = (first, field.Descending) switch
            {
                (true, false) => nameof(Queryable.OrderBy),
                (true, true) => nameof(Queryable.OrderByDescending),
                (false, false) => nameof(Queryable.ThenBy),
                (false, true) => nameof(Queryable.ThenByDescending),
            };
            query = Expression.Call(typeof(Queryable), method, [typeof(TEntity), key.ReturnType], query, Expression.Quote(key));
            first = false;
        }

        return source.Provider.CreateQuery<TEntity>(query).Skip(request.Skip).Take(request.PageSize);
    }
}
