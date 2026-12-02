using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text.Json;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using Platform.Shared.Kernel.Paging;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// The sortable fields of one list — a feed (<see cref="CursorPaging"/>) or a registry (<see cref="OffsetPaging"/>):
/// each field its <see cref="ListSortSpec"/> declares mapped to the entity member it sorts by, and the entity's id.
/// Every order is backed by an index — the service's list test proves it (<c>Platform.Shared.Testing.ListChecks</c>).
/// </summary>
public sealed class ListSpec<TEntity> where TEntity : class
{
    private readonly Dictionary<string, (LambdaExpression Key, Func<TEntity, object?> Read)> _keys = new(StringComparer.Ordinal);

    /// <summary>
    /// A list in the orders <paramref name="sorts"/> allows, its rows told apart by <paramref name="id"/>; each other
    /// field is mapped with <see cref="SortBy{TKey}"/>.
    /// </summary>
    public ListSpec(ListSortSpec sorts, Expression<Func<TEntity, Guid>> id)
    {
        Sorts = sorts;
        Id = id;
        ReadId = id.Compile();
        Add(ListSort.Id, id);
    }

    /// <summary>The orders the list allows.</summary>
    public ListSortSpec Sorts { get; }

    /// <summary>The entity's id, which closes every order.</summary>
    public Expression<Func<TEntity, Guid>> Id { get; }

    internal Func<TEntity, Guid> ReadId { get; }

    /// <summary>
    /// The entity member a declared field of <see cref="Sorts"/> sorts by. A field left unmapped fails only when a request
    /// sorts by it — the list's test of each order finds it.
    /// </summary>
    public ListSpec<TEntity> SortBy<TKey>(string field, Expression<Func<TEntity, TKey>> key)
    {
        Add(field, key);
        return this;
    }

    internal (LambdaExpression Key, Func<TEntity, object?> Read) KeyOf(string field)
        => _keys.TryGetValue(field, out var key)
            ? key
            : throw new InvalidOperationException($"The sort field '{field}' of {typeof(TEntity).Name} has no key: map it with SortBy.");

    private void Add(string field, LambdaExpression key)
        => _keys[field] = (key, Expression.Lambda<Func<TEntity, object?>>(
            Expression.Convert(key.Body, typeof(object)), key.Parameters).Compile());
}

/// <summary>
/// Reads one page of a feed by keyset — the row-value comparison PostgreSQL serves from the composite index
/// (<c>(key, id) &lt; (@key, @id)</c>): <c>before</c> a cursor — rows whose (key, id) is smaller, <c>after</c> —
/// greater, read toward the cursor and returned in the list's order; one row more than the limit tells whether
/// there is more. New rows never shift a page: no duplicates, no gaps. Applied inside a repository — no
/// <see cref="IQueryable{T}"/> leaves it.
/// </summary>
public static class CursorPaging
{
    /// <summary>The page <paramref name="request"/> asks for, from <paramref name="source"/> (already filtered).</summary>
    /// <exception cref="ValidationException">
    /// When a cursor is not one of this list (<see cref="ListErrorCodes.InvalidCursor"/>) — the client's mistake.
    /// </exception>
    /// <exception cref="ArgumentException">When the sort is not one the list allows; the request's validator refuses it first.</exception>
    /// <exception cref="InvalidOperationException">
    /// When the sort's field has no key (map it with <c>SortBy</c>) or the sort names more than one field and the id — the
    /// code's mistakes.
    /// </exception>
    public static async Task<CursorPage<TEntity>> ToCursorPageAsync<TEntity>(
        this IQueryable<TEntity> source, ListSpec<TEntity> spec, CursorPageRequest request, CancellationToken ct = default)
        where TEntity : class
    {
        var (sort, read, towardSmaller) = Plan(spec, request);
        var rows = await source.ToCursorQuery(spec, request).ToListAsync(ct);

        var hasMore = rows.Count > request.Limit;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        var next = hasMore ? CursorOf(sort, spec, read, rows[^1]) : null;
        if (towardSmaller != sort.Fields[0].Descending)
        {
            rows.Reverse();
        }

        var previous = rows.Count > 0 ? CursorOf(sort, spec, read, rows[0]) : null;
        return new CursorPage<TEntity>(rows, next, hasMore, previous);
    }

    /// <summary>
    /// The query behind <see cref="ToCursorPageAsync{TEntity}"/>, not executed — for the index check of a list test; it
    /// throws as that method does.
    /// </summary>
    public static IQueryable<TEntity> ToCursorQuery<TEntity>(
        this IQueryable<TEntity> source, ListSpec<TEntity> spec, CursorPageRequest request)
        where TEntity : class
    {
        var (sort, _, towardSmaller) = Plan(spec, request);
        var field = sort.Fields[0];
        var (key, _) = spec.KeyOf(field.Name);
        var query = source;

        var text = request.Before ?? request.After;
        if (text is not null)
        {
            var parameter = request.Before is not null ? "before" : "after";
            if (!PageCursor.TryDecode(text, sort, out var cursor))
            {
                throw InvalidCursor(parameter);
            }

            var bound = field.Name == ListSort.Id ? cursor.Id : ReadKey(cursor.Keys[0], key.ReturnType, parameter);
            query = query.Where(RowComparison(key, spec.Id, bound, cursor.Id, greater: request.After is not null));
        }

        var ordered = (IOrderedQueryable<TEntity>)query.Provider.CreateQuery<TEntity>(Expression.Call(
            typeof(Queryable), towardSmaller ? nameof(Queryable.OrderByDescending) : nameof(Queryable.OrderBy),
            [typeof(TEntity), key.ReturnType], query.Expression, Expression.Quote(key)));
        if (field.Name != ListSort.Id)
        {
            ordered = towardSmaller ? ordered.ThenByDescending(spec.Id) : ordered.ThenBy(spec.Id);
        }

        return ordered.Take(request.Limit + 1);
    }

    // Read toward the cursor: before → descending, after → ascending; no cursor → the list's own direction.
    private static (ListSort Sort, Func<TEntity, object?> Read, bool TowardSmaller) Plan<TEntity>(
        ListSpec<TEntity> spec, CursorPageRequest request)
        where TEntity : class
    {
        var sort = spec.Sorts.Parse(request.Sort);
        if (sort.Fields.Count > 2)
        {
            throw new InvalidOperationException("A feed pages by one field and the id; sort a registry by offset.");
        }

        var towardSmaller = request.Before is not null || (request.After is null && sort.Fields[0].Descending);
        return (sort, spec.KeyOf(sort.Fields[0].Name).Read, towardSmaller);
    }

    private static string CursorOf<TEntity>(ListSort sort, ListSpec<TEntity> spec, Func<TEntity, object?> read, TEntity row)
        where TEntity : class
        => PageCursor.Of(sort, sort.Fields[0].Name == ListSort.Id ? [] : [read(row)], spec.ReadId(row)).Encode();

    private static object ReadKey(JsonElement key, Type type, string parameter)
    {
        try
        {
            return key.Deserialize(type) ?? throw InvalidCursor(parameter);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw InvalidCursor(parameter);
        }
    }

    // (key, id) < / > (@key, @id) through Npgsql's row-value comparison, the bounds sent as parameters.
    private static Expression<Func<TEntity, bool>> RowComparison<TEntity>(
        LambdaExpression key, Expression<Func<TEntity, Guid>> id, object bound, Guid boundId, bool greater)
    {
        var entity = key.Parameters[0];
        var idOfEntity = new ParameterSwap(id.Parameters[0], entity).Visit(id.Body);
        var tuple = typeof(ValueTuple).GetMethods()
            .Single(m => m.Name == nameof(ValueTuple.Create) && m.GetGenericArguments().Length == 2)
            .MakeGenericMethod(key.ReturnType, typeof(Guid));
        // EF.Functions.LessThan / GreaterThan(this DbFunctions, ITuple, ITuple): the tuples are passed boxed, as the C#
        // compiler builds the call.
        var compare = typeof(NpgsqlDbFunctionsExtensions).GetMethods()
            .Single(m => m.Name == (greater ? nameof(NpgsqlDbFunctionsExtensions.GreaterThan) : nameof(NpgsqlDbFunctionsExtensions.LessThan))
                && m.GetParameters() is [_, { ParameterType: var a }, { ParameterType: var b }]
                && a == typeof(ITuple) && b == typeof(ITuple));

        var call = Expression.Call(compare,
            Expression.Property(null, typeof(EF), nameof(EF.Functions)),
            Expression.Convert(Expression.Call(tuple, key.Body, idOfEntity), typeof(ITuple)),
            Expression.Convert(Expression.Call(tuple, Parameter(bound, key.ReturnType), Parameter(boundId, typeof(Guid))), typeof(ITuple)));
        return Expression.Lambda<Func<TEntity, bool>>(call, entity);
    }

    // A value read from a holder object, so EF Core sends it as a parameter, not a literal in the SQL.
    private static MemberExpression Parameter(object value, Type type)
        => Expression.Field(
            Expression.Constant(Activator.CreateInstance(typeof(StrongBox<>).MakeGenericType(type), value)),
            nameof(StrongBox<object>.Value));

    private static ValidationException InvalidCursor(string parameter)
        => new([new ValidationFailure(parameter, "This is not a cursor of this list.") { ErrorCode = ListErrorCodes.InvalidCursor }]);

    private sealed class ParameterSwap(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
