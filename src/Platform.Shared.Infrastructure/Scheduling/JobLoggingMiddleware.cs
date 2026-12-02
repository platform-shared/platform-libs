using Microsoft.Extensions.Logging;
using Quartz;

namespace Platform.Shared.Infrastructure.Scheduling;

/// <summary>
/// Logs every run of every job, inside the run's trace: its end with the duration at Information — a server's log keeps
/// that level, so that a job ran shows there, a library's job too, which writes no line of its own — its start at Debug,
/// a failure at Error with its exception, rethrown for the scheduler to handle as the job's own. What a run did is the
/// job's own line, written when it did something. A middleware, not a listener: a listener is told of a run before and
/// after it, outside the run's span, so its lines would carry no trace.
/// </summary>
internal sealed partial class JobLoggingMiddleware(ILogger<JobLoggingMiddleware> logger) : IJobExecutionMiddleware
{
    public async ValueTask Invoke(IJobExecutionContext context, JobExecutionDelegate next, CancellationToken cancellationToken)
    {
        var job = context.JobDetail.Key.Name;
        Started(logger, job);
        try
        {
            await next(context, cancellationToken);
        }
        catch (Exception exception)
        {
            var failedAfterMs = ElapsedMs(context);
            Failed(logger, exception, job, failedAfterMs);
            throw;
        }

        var elapsedMs = ElapsedMs(context);
        Finished(logger, job, elapsedMs);
    }

    // While a run lasts, the scheduler's measurement is the time since it began, on the scheduler's clock.
    private static long ElapsedMs(IJobExecutionContext context) => (long)context.JobRunTime.TotalMilliseconds;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Job {Job} started")]
    private static partial void Started(ILogger logger, string job);

    [LoggerMessage(Level = LogLevel.Information, Message = "Job {Job} finished in {ElapsedMs}ms")]
    private static partial void Finished(ILogger logger, string job, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Job {Job} failed after {ElapsedMs}ms; its next run stays scheduled")]
    private static partial void Failed(ILogger logger, Exception exception, string job, long elapsedMs);
}
