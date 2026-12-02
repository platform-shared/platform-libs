namespace Platform.Shared.Infrastructure.Scheduling;

/// <summary>
/// The <c>Scheduler</c> section: the scheduler's name and each job's schedule.
/// <code>
/// "Scheduler": { "Jobs": { "token-pruning": { "Cron": "0 0 3 * * ?" } } }
/// </code>
/// </summary>
public sealed class SchedulerOptions
{
    /// <summary>The configuration section: <c>Scheduler</c>.</summary>
    public const string SectionName = "Scheduler";

    /// <summary>
    /// The scheduler's name, required — the same for every instance of a service: the instances that share a name and a
    /// database are one cluster, and a job's run is taken by one of them.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Each job's schedule, by the job's name.</summary>
    public Dictionary<string, JobScheduleOptions> Jobs { get; init; } = [];
}

/// <summary>A job's schedule, under the job's name in <c>Scheduler:Jobs</c>.</summary>
public sealed class JobScheduleOptions
{
    /// <summary>A Quartz cron expression, seconds first, read in UTC: <c>0 0 3 * * ?</c> is every day at 03:00 UTC.</summary>
    public string Cron { get; init; } = string.Empty;
}
