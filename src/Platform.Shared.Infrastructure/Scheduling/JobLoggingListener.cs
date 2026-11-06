using Microsoft.Extensions.Logging;
using Quartz;

namespace Platform.Shared.Infrastructure.Scheduling;

/// <summary>
/// Logs every run of every job: its start and its end with the duration at Debug — a job that runs every few seconds would
/// otherwise fill the log with empty lines — and a failure at Error with its exception. What a run did is the job's own
/// line, at Information, written when it did something.
/// </summary>
internal sealed partial class JobLoggingListener(ILogger<JobLoggingListener> logger) : IJobListener
{
    string IJobListener.Name => "platform-job-logging";

    ValueTask IJobListener.JobToBeExecuted(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        Started(logger, context.JobDetail.Key.Name);
        return ValueTask.CompletedTask;
    }

    ValueTask IJobListener.JobWasExecuted(
        IJobExecutionContext context, JobExecutionException? jobException, CancellationToken cancellationToken)
    {
        var job = context.JobDetail.Key.Name;
        var elapsedMs = (long)context.JobRunTime.TotalMilliseconds;
        if (jobException is null)
        {
            Finished(logger, job, elapsedMs);
        }
        else
        {
            Failed(logger, jobException.InnerException ?? jobException, job, elapsedMs);
        }

        return ValueTask.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Job {Job} started")]
    private static partial void Started(ILogger logger, string job);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Job {Job} finished in {ElapsedMs}ms")]
    private static partial void Finished(ILogger logger, string job, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {Job} failed after {ElapsedMs}ms; its next run stays scheduled")]
    private static partial void Failed(ILogger logger, Exception exception, string job, long elapsedMs);
}
