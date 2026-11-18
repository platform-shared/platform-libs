using FluentAssertions;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Infrastructure;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The platform database configuration names a service's tables, columns and keys in snake_case — its own and the
/// framework's (the MassTransit outbox) — the same way at run time (<c>AddPlatformDbContext</c>) and at design time
/// (<c>UsePlatformNpgsql</c> in a migrations factory), so a generated migration matches the running service. That
/// the database works under these names is proven by every other test here: the fixture's schema is created with
/// them, and the interceptors, the command transaction and the outbox and inbox all run on it.
/// </summary>
[TestFixture]
public sealed class NamingConventionTests
{
    [Test]
    public async Task RunTimeAndDesignTime_ShouldNameEverythingInSnakeCase_TheSameWay()
    {
        TestLog.Arrange("a DbContext registered the platform way, and one built as a migrations factory builds it");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPlatformInfrastructure();
        services.AddScoped<ICurrentUserProvider>(_ => new StubCurrentUser(null));
        services.AddPlatformDbContext<TestDbContext>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = IntegrationTestFixture.ConnectionString })
            .Build());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var runTime = scope.ServiceProvider.GetRequiredService<TestDbContext>();
        await using var designTime = new TestDbContext(new DbContextOptionsBuilder<TestDbContext>()
            .UsePlatformNpgsql(IntegrationTestFixture.ConnectionString).Options);

        TestLog.Assert("own and framework tables, columns and keys in snake_case, identical in both");
        foreach (var db in new DbContext[] { runTime, designTime })
        {
            var auditable = db.Model.FindEntityType(typeof(AuditableThing))!;
            auditable.GetTableName().Should().Be("auditable_things");
            auditable.FindProperty(nameof(AuditableThing.CreatedAtUtc))!.GetColumnName().Should().Be("created_at_utc");
            auditable.FindPrimaryKey()!.GetName().Should().Be("pk_auditable_things");

            var outbox = db.Model.FindEntityType(typeof(OutboxMessage))!;
            outbox.GetTableName().Should().Be("outbox_message");
            outbox.FindProperty(nameof(OutboxMessage.SentTime))!.GetColumnName().Should().Be("sent_time");
        }
    }
}
