using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A write a unique index refuses — a race the platform answers as a conflict (409) — is expected, not an error: EF Core's
/// own lines of a failed command and a failed save come below Error, since a real fault is written once, with its stack,
/// by what hosts the work (the HTTP error handler, the bus, the scheduler) and a second Error line would only repeat it.
/// </summary>
[TestFixture]
public sealed class UniqueViolationLogTests
{
    [Test]
    public async Task AWriteAUniqueIndexRefuses_ShouldLeaveNoEfCoreLineAtError()
    {
        TestLog.Arrange("the platform's database, the context's log collected, a thing saved");
        using var logs = new FakeLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UsePlatformNpgsql(IntegrationTestFixture.ConnectionString)
            .UseLoggerFactory(loggerFactory)
            .Options;
        var id = Guid.CreateVersion7();
        await using (var first = new TestDbContext(options))
        {
            first.NonStatefulThings.Add(new NonStatefulThing(id, "first"));
            await first.SaveChangesAsync();
        }

        TestLog.Act("the same key written again, as a racing write would");
        await using var second = new TestDbContext(options);
        second.NonStatefulThings.Add(new NonStatefulThing(id, "second"));
        var write = () => second.SaveChangesAsync();

        TestLog.Assert("the index refused it, and EF Core said so below Error");
        (await write.Should().ThrowAsync<DbUpdateException>())
            .WithInnerException<PostgresException>().Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
        logs.Collector.GetSnapshot().Where(line => line.Level >= LogLevel.Error)
            .Select(line => $"{line.Category} {line.Id.Name}")
            .Should().BeEmpty();
    }
}
