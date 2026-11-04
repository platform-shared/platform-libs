using System.Data.Common;

namespace Platform.Shared.Web;

/// <summary>
/// Recognizes a write refused by a unique index: two requests raced for one key (a double submit, two users at
/// once). It is a conflict with the current state — the client may read again — not an internal error.
/// </summary>
public static class UniqueViolations
{
    /// <summary>PostgreSQL's SQLSTATE for <c>unique_violation</c>.</summary>
    public const string SqlState = "23505";

    /// <summary>
    /// Whether <paramref name="exception"/> or one it wraps is a unique violation. EF Core wraps the provider's
    /// exception in <c>DbUpdateException</c>; the SQLSTATE is read through <see cref="DbException.SqlState"/>, so no
    /// provider package is needed here.
    /// </summary>
    public static bool IsUniqueViolation(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: SqlState })
            {
                return true;
            }
        }

        return false;
    }
}
