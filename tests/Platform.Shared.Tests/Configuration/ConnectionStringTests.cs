using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Infrastructure;
using Platform.Shared.Infrastructure.Scheduling;

namespace Platform.Shared.Tests.Configuration;

/// <summary>
/// The registrations that need the service's database read <c>ConnectionStrings:Default</c> themselves: a missing or empty
/// one stops the start, and the error names the key — instead of a failure deep in the driver at the first migration.
/// </summary>
[TestFixture]
public sealed class ConnectionStringTests
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void TheDatabase_WithoutItsConnectionString_ShouldStopTheStart_NamingTheKey(string? connectionString)
    {
        var register = () => new ServiceCollection().AddPlatformDbContext<NoTablesContext>(Configuration(connectionString));

        register.Should().Throw<InvalidOperationException>().WithMessage("ConnectionStrings:Default*");
    }

    [TestCase(null)]
    [TestCase("")]
    public void TheScheduler_WithoutItsConnectionString_ShouldStopTheStart_NamingTheKey(string? connectionString)
    {
        var register = () => new ServiceCollection().AddPlatformScheduler(Configuration(connectionString));

        register.Should().Throw<InvalidOperationException>().WithMessage("ConnectionStrings:Default*");
    }

    private static IConfiguration Configuration(string? connectionString) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Default"] = connectionString })
            .Build();

    private sealed class NoTablesContext(DbContextOptions<NoTablesContext> options) : DbContext(options);
}
