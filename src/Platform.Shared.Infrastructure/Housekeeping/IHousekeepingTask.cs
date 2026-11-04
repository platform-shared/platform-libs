namespace Platform.Shared.Infrastructure.Housekeeping;

/// <summary>
/// One job of a service's housekeeping pass: clearing what the service keeps and no longer needs (expired token
/// entries, say). The pass runs its tasks one after another, each in a scope of its own, so a task takes scoped services
/// (its DbContext) through its constructor. A task logs what it did itself — what and how many, at Information, also
/// when there was nothing to do — and the pass logs around it: its start, its end, its duration, and its failure with
/// the exception.
/// </summary>
public interface IHousekeepingTask
{
    /// <summary>The task's name in the logs, in kebab-case (<c>token-pruning</c>).</summary>
    string Name { get; }

    /// <summary>Does the job once. A failure stops neither the pass nor the service: it is logged, and the next pass runs the task again.</summary>
    Task RunAsync(CancellationToken cancellationToken);
}
