using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Housekeeping;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The housekeeping job against a real PostgreSQL database: a pass runs its tasks in order, each in a scope of its own,
/// and logs each one; a failing task is logged with its exception and the next ones still run; while another instance
/// holds the lock a pass is skipped; the hosted service runs a pass at start; a bad period stops the registration.
/// </summary>
[TestFixture]
public sealed class HousekeepingTests
{
    [Test]
    public async Task APass_ShouldRunItsTasksInOrder_EachInAScopeOfItsOwn_AndLogEachOne()
    {
        await using var provider = Build(tasks => tasks.AddTask<FirstTask>().AddTask<SecondTask>().AddTask<ThirdTask>());

        TestLog.Act("one pass with three tasks");
        var ran = await provider.GetRequiredService<HousekeepingService>().RunPassAsync();

        TestLog.Assert("all three ran in the order they were added, each with a scope of its own, each logged");
        ran.Should().BeTrue();
        var journal = provider.GetRequiredService<Journal>();
        journal.Ran.Select(r => r.Task).Should().Equal("first", "second", "third");
        journal.Ran.Select(r => r.Scope).Should().OnlyHaveUniqueItems();
        var messages = Logs(provider).Select(r => r.Message).ToList();
        messages.Should().Contain(m => m.StartsWith("Housekeeping pass started with 3 task(s)"));
        foreach (var task in new[] { "first", "second", "third" })
        {
            messages.Should().Contain($"Housekeeping task {task} started");
            messages.Should().Contain(m => m.StartsWith($"Housekeeping task {task} finished in "));
        }

        messages.Should().Contain(m => m.StartsWith("Housekeeping pass finished in ") && m.EndsWith("3 task(s) succeeded, 0 failed"));
    }

    [Test]
    public async Task AFailingTask_ShouldBeLoggedWithItsException_AndTheNextOnesShouldStillRun()
    {
        await using var provider = Build(tasks => tasks.AddTask<FirstTask>().AddTask<FailingTask>().AddTask<SecondTask>());

        TestLog.Act("a pass whose second task throws");
        var ran = await provider.GetRequiredService<HousekeepingService>().RunPassAsync();

        TestLog.Assert("the failure is an error with its exception; the third task still ran; the pass says one failed");
        ran.Should().BeTrue();
        provider.GetRequiredService<Journal>().Ran.Select(r => r.Task).Should().Equal("first", "failing", "second");
        var logs = Logs(provider);
        logs.Should().ContainSingle(r => r.Level == LogLevel.Error)
            .Which.Should().Match<FakeLogRecord>(r =>
                r.Message.StartsWith("Housekeeping task failing failed after ")
                && r.Exception!.Message == FailingTask.Failure);
        logs.Should().ContainSingle(r => r.Message.StartsWith("Housekeeping pass finished in "))
            .Which.Level.Should().Be(LogLevel.Warning);
    }

    [Test]
    public async Task WhileAnotherInstanceHoldsTheLock_APassShouldBeSkipped()
    {
        await using var provider = Build(tasks => tasks.AddTask<FirstTask>());
        var service = provider.GetRequiredService<HousekeepingService>();
        var journal = provider.GetRequiredService<Journal>();

        TestLog.Arrange("another instance's pass holds the lock");
        // Outside the pool, as the service takes it: a pooled connection keeps its session — and the lock — after Dispose.
        var unpooled = new NpgsqlConnectionStringBuilder(IntegrationTestFixture.ConnectionString) { Pooling = false };
        await using (var otherInstance = new NpgsqlConnection(unpooled.ConnectionString))
        {
            await otherInstance.OpenAsync();
            await using var take = new NpgsqlCommand("SELECT pg_advisory_lock(hashtextextended(@key, 0))", otherInstance);
            take.Parameters.AddWithValue("key", HousekeepingService.LockKey);
            await take.ExecuteScalarAsync();

            TestLog.Act("this instance's pass");
            var skipped = await service.RunPassAsync();

            TestLog.Assert("it is skipped and runs nothing");
            skipped.Should().BeFalse();
            journal.Ran.Should().BeEmpty();
            Logs(provider).Should().Contain(r => r.Message == "Housekeeping pass skipped: another instance is running one");

            // The session ends with the connection, and its lock with it.
        }

        TestLog.Assert("once the other pass is over, this instance's next pass runs");
        (await service.RunPassAsync()).Should().BeTrue();
        journal.Ran.Select(r => r.Task).Should().Equal("first");
    }

    [Test]
    public async Task TheHostedService_ShouldRunAPassAtStart()
    {
        await using var provider = Build(tasks => tasks.AddTask<FirstTask>());
        var hosted = provider.GetServices<IHostedService>().Should().ContainSingle().Which;

        TestLog.Act("the host starts the service");
        await hosted.StartAsync(CancellationToken.None);
        try
        {
            TestLog.Assert("a pass runs without waiting for the period");
            (await Eventually.TrueAsync(() => provider.GetRequiredService<Journal>().Ran.Count == 1))
                .Should().BeTrue("the first pass runs at start, not a day later");
        }
        finally
        {
            await hosted.StopAsync(CancellationToken.None);
        }
    }

    [TestCase("00:00:00")]
    [TestCase("-01:00:00")]
    [TestCase("50.00:00:00")]
    public void APeriodNotPositiveOrTooLong_ShouldStopTheRegistration(string period)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Housekeeping:Period"] = period })
            .Build();

        var register = () => new ServiceCollection().AddPlatformHousekeeping<TestDbContext>(configuration);

        register.Should().Throw<InvalidOperationException>().WithMessage("Housekeeping:Period*");
    }

    private static ServiceProvider Build(Action<HousekeepingBuilder> tasks)
    {
        var services = new ServiceCollection()
            .AddLogging(logging => logging.AddFakeLogging())
            .AddSingleton<Journal>()
            .AddScoped<ScopeMark>()
            .AddDbContext<TestDbContext>(options => options.UsePlatformNpgsql(IntegrationTestFixture.ConnectionString));
        tasks(services.AddPlatformHousekeeping<TestDbContext>(new ConfigurationBuilder().Build()));
        return services.BuildServiceProvider();
    }

    private static IReadOnlyList<FakeLogRecord> Logs(IServiceProvider provider)
        => provider.GetFakeLogCollector().GetSnapshot()
            .Where(r => r.Category == typeof(HousekeepingService).FullName)
            .ToList();

    /// <summary>Which task ran, in which scope.</summary>
    private sealed class Journal
    {
        public List<(string Task, Guid Scope)> Ran { get; } = [];
    }

    /// <summary>One per scope: tells the scopes apart.</summary>
    private sealed class ScopeMark
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    private abstract class RecordingTask(Journal journal, ScopeMark scope, string name) : IHousekeepingTask
    {
        public string Name => name;

        public virtual Task RunAsync(CancellationToken cancellationToken)
        {
            journal.Ran.Add((name, scope.Id));
            return Task.CompletedTask;
        }
    }

    private sealed class FirstTask(Journal journal, ScopeMark scope) : RecordingTask(journal, scope, "first");

    private sealed class SecondTask(Journal journal, ScopeMark scope) : RecordingTask(journal, scope, "second");

    private sealed class ThirdTask(Journal journal, ScopeMark scope) : RecordingTask(journal, scope, "third");

    private sealed class FailingTask(Journal journal, ScopeMark scope) : RecordingTask(journal, scope, "failing")
    {
        public const string Failure = "the database said no";

        public override async Task RunAsync(CancellationToken cancellationToken)
        {
            await base.RunAsync(cancellationToken);
            throw new InvalidOperationException(Failure);
        }
    }
}
