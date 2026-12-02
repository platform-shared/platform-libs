using System.Linq.Expressions;
using FluentValidation;
using Platform.Shared.Kernel.Paging;

namespace Platform.Shared.Validation;

/// <summary>
/// The rules of a feed request, for the query that carries it:
/// <c>Include(new CursorPageRules&lt;TQuery&gt;(q =&gt; q.Page, sorts))</c>. Errors are reported under the names the
/// client sends — <c>limit</c>, <c>sort</c>, <c>before</c>, <c>after</c> — with the codes of
/// <see cref="ListErrorCodes"/>.
/// </summary>
public sealed class CursorPageRules<T> : AbstractValidator<T>
{
    /// <summary>
    /// The rules of the feed request <paramref name="page"/> picks out of the query, in the orders
    /// <paramref name="sorts"/> allows.
    /// </summary>
    public CursorPageRules(Expression<Func<T, CursorPageRequest>> page, ListSortSpec sorts)
    {
        var request = page.Compile();

        RuleFor(Member(page, r => r.Limit)).InclusiveBetween(1, ListLimits.MaxLimit).OverridePropertyName("limit");
        RuleFor(Member(page, r => r.Sort)).Must(sort => sorts.TryParse(sort, out _))
            .WithErrorCode(ListErrorCodes.SortNotAllowed).WithMessage("This sort is not allowed here.")
            .OverridePropertyName("sort");
        RuleFor(Member(page, r => r.Before)).Must((query, cursor) => IsCursorOf(cursor, request(query).Sort, sorts))
            .WithErrorCode(ListErrorCodes.InvalidCursor).WithMessage("This is not a cursor of this list.")
            .OverridePropertyName("before");
        RuleFor(Member(page, r => r.After)).Must((query, cursor) => IsCursorOf(cursor, request(query).Sort, sorts))
            .WithErrorCode(ListErrorCodes.InvalidCursor).WithMessage("This is not a cursor of this list.")
            .OverridePropertyName("after");
        RuleFor(Member(page, r => r.After)).Null().When(query => request(query).Before is not null)
            .WithErrorCode(ListErrorCodes.InvalidCursor).WithMessage("Send either before or after, not both.")
            .OverridePropertyName("after");
    }

    // A cursor of another order (or of nothing parseable) is refused; a bad sort is reported under "sort" alone.
    private static bool IsCursorOf(string? cursor, string? sort, ListSortSpec sorts)
        => cursor is null || !sorts.TryParse(sort, out var parsed) || PageCursor.TryDecode(cursor, parsed, out _);

    private static Expression<Func<T, TValue>> Member<TValue>(
        Expression<Func<T, CursorPageRequest>> page, Expression<Func<CursorPageRequest, TValue>> member)
        => Expression.Lambda<Func<T, TValue>>(
            Expression.MakeMemberAccess(page.Body, ((MemberExpression)member.Body).Member), page.Parameters);
}

/// <summary>
/// The rules of a registry request, for the query that carries it:
/// <c>Include(new OffsetPageRules&lt;TQuery&gt;(q =&gt; q.Page, sorts))</c>. Errors are reported under <c>page</c>,
/// <c>pageSize</c>, <c>sort</c>; a page deeper than <see cref="ListLimits.MaxOffsetRows"/> rows is
/// <see cref="ListErrorCodes.PageTooDeep"/> under <c>page</c>.
/// </summary>
public sealed class OffsetPageRules<T> : AbstractValidator<T>
{
    // The placeholder of the deepest row in the message, which a client's localized one takes from the params.
    private const string MaxRowsPlaceholder = "MaxRows";

    /// <summary>
    /// The rules of the registry request <paramref name="page"/> picks out of the query, in the orders
    /// <paramref name="sorts"/> allows.
    /// </summary>
    public OffsetPageRules(Expression<Func<T, OffsetPageRequest>> page, ListSortSpec sorts)
    {
        var request = page.Compile();

        RuleFor(Member(page, r => r.Page)).GreaterThanOrEqualTo(1).OverridePropertyName("page");
        RuleFor(Member(page, r => r.PageSize)).InclusiveBetween(1, ListLimits.MaxLimit).OverridePropertyName("pageSize");
        RuleFor(Member(page, r => r.Page))
            .Must((query, number, context) =>
            {
                context.MessageFormatter.AppendArgument(MaxRowsPlaceholder, ListLimits.MaxOffsetRows);
                return (long)number * request(query).PageSize <= ListLimits.MaxOffsetRows;
            })
            .When(query => request(query) is { Page: >= 1, PageSize: >= 1 and <= ListLimits.MaxLimit })
            .WithErrorCode(ListErrorCodes.PageTooDeep)
            .WithMessage($"A registry is read by page down to {{{MaxRowsPlaceholder}}} rows; a search, a filter or a sort reaches further.")
            .OverridePropertyName("page");
        RuleFor(Member(page, r => r.Sort)).Must(sort => sorts.TryParse(sort, out _))
            .WithErrorCode(ListErrorCodes.SortNotAllowed).WithMessage("This sort is not allowed here.")
            .OverridePropertyName("sort");
    }

    private static Expression<Func<T, TValue>> Member<TValue>(
        Expression<Func<T, OffsetPageRequest>> page, Expression<Func<OffsetPageRequest, TValue>> member)
        => Expression.Lambda<Func<T, TValue>>(
            Expression.MakeMemberAccess(page.Body, ((MemberExpression)member.Body).Member), page.Parameters);
}

/// <summary>The rule of a list's text search, for its validator: <c>RuleFor(q =&gt; q.Search).ValidSearch()</c>.</summary>
public static class ListSearchRules
{
    /// <summary><c>q</c>: absent, or <see cref="ListLimits.MinSearchLength"/>..<see cref="ListLimits.MaxSearchLength"/> characters.</summary>
    public static IRuleBuilderOptions<T, string?> ValidSearch<T>(this IRuleBuilder<T, string?> rule)
        => rule.Length(ListLimits.MinSearchLength, ListLimits.MaxSearchLength);
}
