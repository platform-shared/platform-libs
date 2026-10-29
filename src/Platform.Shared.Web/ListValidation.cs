using System.Linq.Expressions;
using FluentValidation;
using Platform.Shared.Kernel.Paging;

namespace Platform.Shared.Web;

/// <summary>The error codes of a list request the client sent wrong (each under the field it sent).</summary>
public static class ListValidationCodes
{
    /// <summary><c>sort</c> names a field the resource does not declare, a field twice, or too many fields.</summary>
    public const string SortNotAllowed = "Validation.SortNotAllowed";

    /// <summary><c>before</c> / <c>after</c> is not a cursor of this list in this order, or both are sent.</summary>
    public const string InvalidCursor = "Validation.InvalidCursor";
}

/// <summary>
/// The rules of a feed request, for the query that carries it:
/// <c>Include(new CursorPageRules&lt;TQuery&gt;(q =&gt; q.Page, sorts))</c>. Errors are reported under the names the
/// client sends — <c>limit</c>, <c>sort</c>, <c>before</c>, <c>after</c>.
/// </summary>
public sealed class CursorPageRules<T> : AbstractValidator<T>
{
    public CursorPageRules(Expression<Func<T, CursorPageRequest>> page, ListSortSpec sorts)
    {
        var request = page.Compile();

        RuleFor(Member(page, r => r.Limit)).InclusiveBetween(1, ListLimits.MaxLimit).OverridePropertyName("limit");
        RuleFor(Member(page, r => r.Sort)).Must(sort => sorts.TryParse(sort, out _))
            .WithErrorCode(ListValidationCodes.SortNotAllowed).WithMessage("This sort is not allowed here.")
            .OverridePropertyName("sort");
        RuleFor(Member(page, r => r.Before)).Must((query, cursor) => IsCursorOf(cursor, request(query).Sort, sorts))
            .WithErrorCode(ListValidationCodes.InvalidCursor).WithMessage("This is not a cursor of this list.")
            .OverridePropertyName("before");
        RuleFor(Member(page, r => r.After)).Must((query, cursor) => IsCursorOf(cursor, request(query).Sort, sorts))
            .WithErrorCode(ListValidationCodes.InvalidCursor).WithMessage("This is not a cursor of this list.")
            .OverridePropertyName("after");
        RuleFor(Member(page, r => r.After)).Null().When(query => request(query).Before is not null)
            .WithErrorCode(ListValidationCodes.InvalidCursor).WithMessage("Send either before or after, not both.")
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
/// <c>pageSize</c>, <c>sort</c>.
/// </summary>
public sealed class OffsetPageRules<T> : AbstractValidator<T>
{
    public OffsetPageRules(Expression<Func<T, OffsetPageRequest>> page, ListSortSpec sorts)
    {
        RuleFor(Member(page, r => r.Page)).GreaterThanOrEqualTo(1).OverridePropertyName("page");
        RuleFor(Member(page, r => r.PageSize)).InclusiveBetween(1, ListLimits.MaxLimit).OverridePropertyName("pageSize");
        RuleFor(Member(page, r => r.Sort)).Must(sort => sorts.TryParse(sort, out _))
            .WithErrorCode(ListValidationCodes.SortNotAllowed).WithMessage("This sort is not allowed here.")
            .OverridePropertyName("sort");
    }

    private static Expression<Func<T, TValue>> Member<TValue>(
        Expression<Func<T, OffsetPageRequest>> page, Expression<Func<OffsetPageRequest, TValue>> member)
        => Expression.Lambda<Func<T, TValue>>(
            Expression.MakeMemberAccess(page.Body, ((MemberExpression)member.Body).Member), page.Parameters);
}

/// <summary>Rules for a list's text search.</summary>
public static class ListSearchRules
{
    /// <summary><c>q</c>: absent, or <see cref="ListLimits.MinSearchLength"/>..<see cref="ListLimits.MaxSearchLength"/> characters.</summary>
    public static IRuleBuilderOptions<T, string?> ValidSearch<T>(this IRuleBuilder<T, string?> rule)
        => rule.Length(ListLimits.MinSearchLength, ListLimits.MaxSearchLength);
}
