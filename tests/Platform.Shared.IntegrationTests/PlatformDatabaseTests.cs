using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;
using Testcontainers.PostgreSql;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A service starts only on the platform's database — UTF-8, the built-in C.UTF-8 collation — and on another one stops
/// before its migrations, naming what differs.
/// </summary>
[TestFixture]
public sealed class PlatformDatabaseTests
{
    [Test]
    public async Task ThePlatformsDatabase_ShouldPass()
    {
        await using var db = TestDb.Create(IntegrationTestFixture.ConnectionString);

        db.Invoking(d => d.Database.EnsurePlatformDatabase()).Should().NotThrow();
    }

    [Test]
    public async Task ADatabaseCollatedByTheCLibrary_ShouldStopTheStart_NamingWhatDiffers()
    {
        TestLog.Arrange("the same PostgreSQL, created as its image would by default (a libc collation)");
        await using var postgres = new PostgreSqlBuilder(TestImages.Postgres).Build();
        await postgres.StartAsync();
        await using var db = TestDb.Create(postgres.GetConnectionString());

        TestLog.Act("a service checks it before its migrations");
        var check = db.Invoking(d => d.Database.EnsurePlatformDatabase());

        TestLog.Assert("refused, naming the collation it found and the one required");
        check.Should().Throw<InvalidOperationException>()
            .WithMessage("*collation is libc*not builtin 'C.UTF-8'*");
    }
}
