using System.Data.Common;

namespace Platform.Shared.Web;

/// <summary>
/// Decides whether a failed request failed because a dependency is temporarily unavailable — then the client is
/// told to come back (503 + <c>Retry-After</c>), not that the service is broken (500). The whole exception chain
/// is searched: EF Core and the providers wrap the original failure.
/// </summary>
internal static class TransientFailures
{
    public static bool IsTransient(Exception exception, IEnumerable<ITransientFailureClassifier> classifiers)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            // A database the provider reports as transient (Npgsql: a refused or broken connection, too many
            // connections, a deadlock), a timeout of any client, or what a registered client recognises.
            if (current is DbException { IsTransient: true } or TimeoutException
                || classifiers.Any(classifier => classifier.IsTransient(current)))
            {
                return true;
            }

            if (current is AggregateException aggregate
                && aggregate.InnerExceptions.Skip(1).Any(inner => IsTransient(inner, classifiers)))
            {
                return true;
            }
        }

        return false;
    }
}
