using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The migrations of a service starting on an empty database — every install until the data are live — log no error:
/// a false error at every start teaches to stop reading the errors.
/// </summary>
[TestFixture]
public sealed class MigrationLogTests
{
    private const long LockId = 42_000_902;

    // The second start finds the history table there: it is left as it is, and still nothing fails.
    [Test]
    public async Task MigratingAnEmptyDatabase_ThenAgain_ShouldLogNoError()
    {
        TestLog.Arrange("an empty platform database of its own, the context's log collected");
        await using var postgres = TestPostgres.Builder().Build();
        await postgres.StartAsync();
        using var logs = new FakeLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UsePlatformNpgsql(postgres.GetConnectionString())
            .UseLoggerFactory(loggerFactory)
            .Options;

        TestLog.Act("migrate it, as a service does at its start - twice, the second start finding the history");
        for (var start = 0; start < 2; start++)
        {
            await using var db = new TestDbContext(options);
            db.Database.MigrateWithAdvisoryLock(LockId);
        }

        TestLog.Assert("not one line at Error or above");
        logs.Collector.GetSnapshot().Where(line => line.Level >= LogLevel.Error)
            .Select(line => $"{line.Id.Name}: {line.Message.ReplaceLineEndings(" ")}")
            .Should().BeEmpty();
    }
}
