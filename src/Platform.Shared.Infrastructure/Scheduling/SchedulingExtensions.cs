using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Platform.Shared.Infrastructure.Persistence;
using Quartz;
using Quartz.Diagnostics;

namespace Platform.Shared.Infrastructure.Scheduling;

/// <summary>
/// The scheduled jobs of a service, on Quartz.NET:
/// <list type="bullet">
/// <item>the schedules, the jobs' state and their run history live in the service's database, in Quartz's own tables
/// (<c>qrtz_</c>, created by Quartz when missing), so a restart loses nothing and runs nothing at start;</item>
/// <item>the instances of a service are one cluster: a run is taken by one instance;</item>
/// <item>a job never runs twice at once — neither on two instances nor when its run is late — while different jobs run in
/// parallel;</item>
/// <item>a run missed while the service was down runs once when it is back;</item>
/// <item>every run is a trace of its own, so every line it writes and every event it publishes carries one trace id;</item>
/// <item>every run is logged: its end and its duration at Information, its start at Debug, a failure with its exception;
/// the next run stays scheduled.</item>
/// </list>
/// </summary>
public static class SchedulingExtensions
{
    /// <summary>
    /// Registers the service's scheduler on the service's own database, the one <c>ConnectionStrings:Default</c> names; the
    /// <c>Scheduler</c> section names it and holds the jobs' schedules (<see cref="SchedulerOptions"/>). Add the jobs with
    /// <see cref="SchedulerBuilder.AddJob{TJob}"/>. The database account needs to create tables the first time.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// When <c>ConnectionStrings:Default</c> or <c>Scheduler:Name</c> is missing or empty.
    /// </exception>
    public static SchedulerBuilder AddPlatformScheduler(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = PlatformConnectionString.Read(configuration);
        var options = configuration.GetSection(SchedulerOptions.SectionName).Get<SchedulerOptions>() ?? new SchedulerOptions();
        if (string.IsNullOrWhiteSpace(options.Name))
        {
            throw new InvalidOperationException(
                $"{SchedulerOptions.SectionName}:{nameof(SchedulerOptions.Name)} is required: the name the service's instances share, which makes them one cluster.");
        }

        IQuartzBuilder? quartz = null;
        services.AddQuartz(builder =>
        {
            quartz = builder;
            builder.ConfigureScheduler(scheduler => scheduler.InstanceName = options.Name);
            builder.UsePersistentStore(store =>
            {
                store.UsePostgres(connectionString);
                store.ProvisionSchema();
                store.UseExecutionHistory();
                store.UseSystemTextJsonSerializer();
                store.UseClustering();
            });
            builder.AddJobMiddleware<JobLoggingMiddleware>();
        });
        services.AddQuartzHostedService(hosted => hosted.WaitForJobsToComplete = true);

        // Quartz starts a span around every run, a trace root of its own, on its activity source - but a source starts no
        // activity nobody listens to, and a run would then carry no trace id at all. Registering the source with
        // OpenTelemetry is that listener (a run, a piece of work, is a trace by the platform's sampler).
        services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(QuartzInstrumentation.ActivitySourceName));

        // The run history in the database: two weeks of runs, a month of failures, and a cap per job, so a job that runs
        // every few seconds cannot crowd out the history of a daily one.
        services.AddQuartzExecutionHistory(history =>
        {
            history.Retention = TimeSpan.FromDays(14);
            history.RetentionByResult[JobRunResult.Failed] = TimeSpan.FromDays(30);
            history.MaxEntriesPerJob = 100;
        });

        return new SchedulerBuilder(quartz!, options);
    }
}

/// <summary>What <see cref="SchedulingExtensions.AddPlatformScheduler"/> returns: the service adds its jobs to it.</summary>
public sealed class SchedulerBuilder
{
    private readonly IQuartzBuilder _quartz;
    private readonly SchedulerOptions _options;

    internal SchedulerBuilder(IQuartzBuilder quartz, SchedulerOptions options)
    {
        _quartz = quartz;
        _options = options;
    }

    /// <summary>
    /// Adds a job under <paramref name="name"/>, on the schedule <c>Scheduler:Jobs:{name}:Cron</c> (a missing or invalid
    /// one stops the start). The job runs in a scope of its own — it takes scoped services through its constructor —
    /// never twice at once, and a run missed while the service was down runs once when it is back.
    /// </summary>
    public SchedulerBuilder AddJob<TJob>(string name)
        where TJob : class, IJob
    {
        var cron = _options.Jobs.TryGetValue(name, out var schedule) ? schedule.Cron : string.Empty;
        if (!CronExpression.TryParse(cron, out _))
        {
            throw new InvalidOperationException(
                $"Scheduler:Jobs:{name}:Cron must be a Quartz cron expression (seconds first, e.g. \"0 0 3 * * ?\"); it is \"{cron}\".");
        }

        _quartz.ScheduleJob<TJob>(
            trigger => trigger
                .WithIdentity(name)
                .WithCronSchedule(cron, cronSchedule => cronSchedule
                    .InTimeZone(TimeZoneInfo.Utc)
                    .WithMisfireInstruction(CronTriggerMisfireInstruction.FireAndProceed)),
            job => job.WithIdentity(name).DisallowConcurrentExecution());
        return this;
    }
}
