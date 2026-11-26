using NUnit.Framework;

namespace Platform.Shared.Testing;

/// <summary>
/// The assertion of a check that collects what it finds (<see cref="SchemaChecks"/>, <see cref="SettingsChecks"/>, a
/// test's own list): it fails naming every problem — a collection's <c>BeEmpty</c> names only its first item, which
/// hides the rest.
/// </summary>
public static class ProblemAssertions
{
    /// <summary>Passes when there is no problem; fails with all of them, one a line, and how many.</summary>
    public static void ShouldBeNone(this IEnumerable<string> problems, string because = "")
    {
        var found = problems.ToList();
        if (found.Count == 0)
        {
            return;
        }

        var reason = because.Length == 0 ? string.Empty : $" ({because})";
        Assert.Fail($"Expected no problem{reason}, but found {found.Count}:{Environment.NewLine}{string.Join(Environment.NewLine, found)}");
    }
}
