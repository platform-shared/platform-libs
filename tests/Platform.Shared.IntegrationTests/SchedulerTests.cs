using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Scheduling;
using Platform.Shared.Testing;
using Quartz;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// The service's scheduler on a real PostgreSQL database: a job runs on the schedule its configuration names, in a scope of
/// its own, never twice at once — also across two instances of a service — while different jobs run in parallel; every
/// run is a trace of its own, its end logged at Information under it; a failing run is logged with its exception and the
/// next one still comes; a missing or invalid schedule stops the start. Every test names its own scheduler, so the shared
/// Quartz tables keep the tests apart.
/// </summary>
[TestFixture]
public sealed partial class SchedulerTests
{
    private const string EverySecond = "* * * * * ?";

    [Test]
    public async Task AJob_ShouldNeverRunTwiceAtOnce_WhileDifferentJobsRunInParallel_EachRunInAScopeOfItsOwn()
    {
        var probe = new JobProbe();
        await using var service = await StartAsync(probe, NewSchedulerName(), Slow("slow-a"), Slow("slow-b"));

        TestLog.Act("two slow jobs, each due every second and running for longer than that");
        var ranEnough = await Eventually.TrueAsync(() => probe.RunsOf("slow-a") >= 3 && probe.RunsOf("slow-b") >= 3);

        TestLog.Assert("the same job never overlapped itself, the two overlapped each other, every run had its own scope");
        ranEnough.Should().BeTrue();
        probe.MostAtOnce("slow-a").Should().Be(1);
        probe.MostAtOnce("slow-b").Should().Be(1);
        probe.MostAtOnceInAll.Should().Be(2, "different jobs run in parallel");
        probe.Scopes.Should().OnlyHaveUniqueItems();
    }

    [Test]
    public async Task TwoInstancesOfAService_ShouldShareTheRuns_NeverRunningAJobTwiceAtOnce()
    {
        var probe = new JobProbe();
        var name = NewSchedulerName();

        TestLog.Arrange("two instances of one service: the same scheduler name on the same database");
        await using var first = await StartAsync(probe, name, Slow("slow-a"));
        await using var second = await StartAsync(probe, name, Slow("slow-a"));

        TestLog.Act("a slow job due every second");
        var ranEnough = await Eventually.TrueAsync(() => probe.RunsOf("slow-a") >= 4);

        TestLog.Assert("two schedulers of one cluster; the runs never overlapped, whichever instance took each");
        first.Scheduler.Should().NotBeSameAs(second.Scheduler);
        first.Scheduler.SchedulerInstanceId.Should().NotBe(second.Scheduler.SchedulerInstanceId);
        ranEnough.Should().BeTrue();
        probe.MostAtOnce("slow-a").Should().Be(1);
    }

    /// <summary>
    /// Quartz makes its tables at the start when they are missing: instances starting together on an empty database must
    /// all start — a schema half made by one is no failure of another's. Several databases, each a fresh race.
    /// </summary>
    [Test]
    public async Task InstancesStartingTogether_OnAnEmptyDatabase_ShouldAllStart()
    {
        TestLog.Arrange("a PostgreSQL of its own, five empty databases");
        await using var postgres = TestPostgres.Builder().Build();
        await postgres.StartAsync();
        var databases = new List<string>();
        for (var race = 0; race < 5; race++)
        {
            databases.Add(await CreateDatabaseAsync(postgres.GetConnectionString(), $"scheduler_race_{race}"));
        }

        foreach (var database in databases)
        {
            TestLog.Act("three instances of one service start at once on an empty database");
            var name = NewSchedulerName();
            var probe = new JobProbe();
            var instances = await Task.WhenAll(Enumerable.Range(0, 3)
                .Select(_ => StartOnAsync(database, probe, name, null, Slow("slow-a"))));

            TestLog.Assert("every instance started, and the job runs");
            try
            {
                // The hosted service starts its scheduler once the host has started, in the background.
                (await Eventually.TrueAsync(() => instances.All(instance => instance.Scheduler.Status == SchedulerStatus.Running)))
                    .Should().BeTrue("every instance's scheduler runs: {0}", string.Join(", ", instances.Select(i => i.Scheduler.Status)));
                (await Eventually.TrueAsync(() => probe.RunsOf("slow-a") >= 1)).Should().BeTrue();
            }
            finally
            {
                foreach (var instance in instances)
                {
                    await instance.DisposeAsync();
                }
            }
        }
    }

    private static async Task<string> CreateDatabaseAsync(string serverConnectionString, string database)
    {
        await using (var connection = new NpgsqlConnection(serverConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE {database}", connection);
            await command.ExecuteNonQueryAsync();
        }

        return new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = database }.ConnectionString;
    }

    [Test]
    public async Task AFailingRun_ShouldBeLoggedWithItsException_AndTheNextRunShouldStillCome()
    {
        var probe = new JobProbe();
        await using var service = await StartAsync(probe, NewSchedulerName(), ("failing", typeof(FailingJob)));

        TestLog.Act("a job that throws, due every second");
        var ranAgain = await Eventually.TrueAsync(() => probe.RunsOf("failing") >= 2);

        TestLog.Assert("each failure is an error with the job's name and its exception; the job keeps its schedule");
        ranAgain.Should().BeTrue();
        var failure = service.Logs.First(r => r.Category == RunLogCategory && r.Level == LogLevel.Error);
        Chain(failure.Exception).Select(e => e.Message).Should().Contain(FailingJob.Failure);
        failure.StructuredState.Should().Contain(new KeyValuePair<string, string?>("Job", "failing"));
    }

    /// <summary>
    /// A run is the first step of its work, as a request or a message is: a trace of its own, the job's lines under it, and
    /// a line saying it ran at Information — the level a server's log keeps (its start stays at Debug).
    /// </summary>
    [Test]
    public async Task EveryRun_ShouldBeATraceOfItsOwn_ItsEndLoggedAtInformationUnderIt()
    {
        var probe = new JobProbe();
        var lines = new TracedLogCollector();
        await using var service = await StartAsync(probe, NewSchedulerName(), lines, ("traced", typeof(TracedJob)));

        TestLog.Act("a job due every second, writing a line of its own each run");
        var ranTwice = await Eventually.TrueAsync(() => EndsOf(lines, "traced").Count >= 2);

        TestLog.Assert("each run's end at Information, under the trace of the job's own line; a new trace each run");
        ranTwice.Should().BeTrue();
        var own = lines.Lines.Where(line => line.Message == TracedJob.Line).Select(line => line.TraceId).ToList();
        own.Should().OnlyContain(traceId => !string.IsNullOrEmpty(traceId), "the job's own lines go under its run's trace");
        own.Should().OnlyHaveUniqueItems("every run is a trace of its own");
        var ends = EndsOf(lines, "traced");
        ends.Should().OnlyContain(end => end.Level == LogLevel.Information);
        own.Should().Contain(ends.Select(end => end.TraceId), "a run's end is logged under its trace");
    }

    private static List<TracedLine> EndsOf(TracedLogCollector lines, string job) =>
        [.. lines.Lines.Where(line => line.Category == RunLogCategory &&
            line.Message.StartsWith($"Job {job} finished", StringComparison.Ordinal))];

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    /// <summary>The catching up after downtime is Quartz's own (the trigger's misfire instruction): checked as set.</summary>
    [Test]
    public async Task AJobsTrigger_ShouldRunInUtc_CatchUpAMissedRunOnce_AndNeverOverlap()
    {
        var probe = new JobProbe();
        await using var service = await StartAsync(probe, NewSchedulerName(), Slow("slow-a"));

        var trigger = (ICronTrigger)(await service.Scheduler.GetTrigger(new TriggerKey("slow-a")))!;

        trigger.CronExpressionString.Should().Be(EverySecond);
        trigger.TimeZone.Should().Be(TimeZoneInfo.Utc);
        trigger.MisfireInstruction.Should().Be(CronTriggerMisfireInstruction.FireAndProceed);
        (await service.Scheduler.GetJobDetail(new JobKey("slow-a")))!.ConcurrentExecutionDisallowed.Should().BeTrue();
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("every day at three")]
    [TestCase("0 0 3 * *")]
    public void AMissingOrInvalidSchedule_ShouldStopTheStart(string? cron)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = IntegrationTestFixture.ConnectionString,
            ["Scheduler:Name"] = NewSchedulerName()
        };
        if (cron is not null)
        {
            settings["Scheduler:Jobs:slow-a:Cron"] = cron;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var register = () => new ServiceCollection()
            .AddPlatformScheduler(configuration)
            .AddJob<SlowJob>("slow-a");

        register.Should().Throw<InvalidOperationException>().WithMessage("Scheduler:Jobs:slow-a:Cron*");
    }

    // A name the instances fell back to by default would make every service that forgot it one cluster on a shared database.
    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void ASchedulerWithoutAName_ShouldStopTheStart_NamingItsKey(string? name)
    {
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:Default"] = IntegrationTestFixture.ConnectionString };
        if (name is not null)
        {
            settings["Scheduler:Name"] = name;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var register = () => new ServiceCollection().AddPlatformScheduler(configuration);

        register.Should().Throw<InvalidOperationException>().WithMessage("Scheduler:Name is required*");
    }

    private const string RunLogCategory = "Platform.Shared.Infrastructure.Scheduling.JobLoggingMiddleware";

    private static string NewSchedulerName() => $"test-{Guid.CreateVersion7():N}";

    private static (string Name, Type Type) Slow(string name) => (name, typeof(SlowJob));

    private static Task<RunningService> StartAsync(
        JobProbe probe, string schedulerName, params (string Name, Type Type)[] jobs)
        => StartAsync(probe, schedulerName, null, jobs);

    private static Task<RunningService> StartAsync(
        JobProbe probe, string schedulerName, TracedLogCollector? lines, params (string Name, Type Type)[] jobs)
        => StartOnAsync(IntegrationTestFixture.ConnectionString, probe, schedulerName, lines, jobs);

    private static async Task<RunningService> StartOnAsync(
        string connectionString, JobProbe probe, string schedulerName, TracedLogCollector? lines,
        params (string Name, Type Type)[] jobs)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Scheduler:Name"] = schedulerName,
            ["ConnectionStrings:Default"] = connectionString
        };
        foreach (var (job, _) in jobs)
        {
            settings[$"Scheduler:Jobs:{job}:Cron"] = EverySecond;
        }

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug);
        if (lines is not null)
        {
            builder.Logging.AddProvider(lines);
        }

        builder.Services.AddSingleton(probe).AddScoped<ScopeMark>();
        var scheduler = builder.Services.AddPlatformScheduler(builder.Configuration);
        foreach (var (job, type) in jobs)
        {
            _ = type == typeof(FailingJob) ? scheduler.AddJob<FailingJob>(job)
                : type == typeof(TracedJob) ? scheduler.AddJob<TracedJob>(job)
                : scheduler.AddJob<SlowJob>(job);
        }

        var host = builder.Build();
        await host.StartAsync();
        return new RunningService(host, await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler());
    }

    /// <summary>A started service: its scheduler, its logs; disposing it stops it, waiting for running jobs.</summary>
    private sealed class RunningService(IHost host, IScheduler scheduler) : IAsyncDisposable
    {
        public IScheduler Scheduler => scheduler;

        public IReadOnlyList<FakeLogRecord> Logs => host.Services.GetFakeLogCollector().GetSnapshot();

        public async ValueTask DisposeAsync()
        {
            await host.StopAsync();
            host.Dispose();
        }
    }

    /// <summary>What the jobs did: runs per job, how many ran at once, the scope of every run.</summary>
    private sealed class JobProbe
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, int> _runs = [];
        private readonly Dictionary<string, int> _running = [];
        private readonly Dictionary<string, int> _mostAtOnce = [];
        private readonly List<Guid> _scopes = [];
        private int _runningInAll;

        public int MostAtOnceInAll { get; private set; }

        public IReadOnlyList<Guid> Scopes
        {
            get
            {
                lock (_gate)
                {
                    return [.. _scopes];
                }
            }
        }

        public int RunsOf(string job)
        {
            lock (_gate)
            {
                return _runs.GetValueOrDefault(job);
            }
        }

        public int MostAtOnce(string job)
        {
            lock (_gate)
            {
                return _mostAtOnce.GetValueOrDefault(job);
            }
        }

        public void Started(string job, Guid scope)
        {
            lock (_gate)
            {
                _scopes.Add(scope);
                _running[job] = _running.GetValueOrDefault(job) + 1;
                _mostAtOnce[job] = Math.Max(_mostAtOnce.GetValueOrDefault(job), _running[job]);
                _runningInAll++;
                MostAtOnceInAll = Math.Max(MostAtOnceInAll, _runningInAll);
            }
        }

        public void Finished(string job)
        {
            lock (_gate)
            {
                _running[job]--;
                _runningInAll--;
                _runs[job] = _runs.GetValueOrDefault(job) + 1;
            }
        }
    }

    /// <summary>One per scope: tells the runs' scopes apart.</summary>
    private sealed class ScopeMark
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    /// <summary>Runs for longer than the second between its runs.</summary>
    private sealed class SlowJob(JobProbe probe, ScopeMark scope) : IJob
    {
        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            var job = context.JobDetail.Key.Name;
            probe.Started(job, scope.Id);
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(1500), cancellationToken);
            }
            finally
            {
                probe.Finished(job);
            }
        }
    }

    /// <summary>Writes a line of its own each run, as a job's command does, under whatever trace the run is in.</summary>
    private sealed partial class TracedJob(JobProbe probe, ScopeMark scope, ILogger<TracedJob> logger) : IJob
    {
        public const string Line = "The traced job did its work";

        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            probe.Started(context.JobDetail.Key.Name, scope.Id);
            DidItsWork(logger);
            probe.Finished(context.JobDetail.Key.Name);
            return ValueTask.CompletedTask;
        }

        [LoggerMessage(Level = LogLevel.Information, Message = Line)]
        private static partial void DidItsWork(ILogger logger);
    }

    private sealed class FailingJob(JobProbe probe, ScopeMark scope) : IJob
    {
        public const string Failure = "the database said no";

        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            probe.Started(context.JobDetail.Key.Name, scope.Id);
            probe.Finished(context.JobDetail.Key.Name);
            throw new InvalidOperationException(Failure);
        }
    }
}
