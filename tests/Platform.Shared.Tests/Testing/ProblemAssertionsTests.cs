using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

/// <summary>
/// A check that collects what it finds names every problem when it fails — a collection's <c>BeEmpty</c> names only
/// its first item, so a fix of one problem at a time looked like the last.
/// </summary>
[TestFixture]
public sealed class ProblemAssertionsTests
{
    [Test]
    public void NoProblem_ShouldPass() =>
        FluentActions.Invoking(() => Array.Empty<string>().ShouldBeNone()).Should().NotThrow();

    [Test]
    public void TwoProblems_ShouldBothBeNamed()
    {
        var failure = Assert.Throws<AssertionException>(() => new[] { "the first problem", "the second problem" }.ShouldBeNone("the check"))!;

        failure.Message.Should().Contain("the first problem").And.Contain("the second problem").And.Contain("2").And.Contain("the check");
    }
}
