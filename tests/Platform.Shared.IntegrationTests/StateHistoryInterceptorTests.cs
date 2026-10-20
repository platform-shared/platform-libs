using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Verifies <see cref="StateHistoryInterceptor"/> hands changed IStatefulEntity entries to
/// the service-provided <see cref="IStateHistoryWriter"/>, and leaves non-stateful entities alone.
/// </summary>
[TestFixture]
public sealed class StateHistoryInterceptorTests
{
    private static string Conn => IntegrationTestFixture.ConnectionString;

    [Test]
    public async Task StatefulEntity_Added_InvokesWriter()
    {
        var writer = new RecordingStateHistoryWriter();
        var id = Guid.CreateVersion7();

        await using var ctx = TestDb.Create(Conn, new StateHistoryInterceptor(writer));
        ctx.Add(new StatefulThing(id, "x"));
        await ctx.SaveChangesAsync();

        writer.Written.Should().Contain(id);
    }

    [Test]
    public async Task NonStatefulEntity_DoesNotInvokeWriter()
    {
        var writer = new RecordingStateHistoryWriter();

        await using var ctx = TestDb.Create(Conn, new StateHistoryInterceptor(writer));
        ctx.Add(new NonStatefulThing(Guid.CreateVersion7(), "x"));
        await ctx.SaveChangesAsync();

        writer.Written.Should().BeEmpty();
    }
}
