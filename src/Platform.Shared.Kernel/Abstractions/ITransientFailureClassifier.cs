namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// Recognises the failures of one infrastructure client that mean "temporarily unavailable" (the dependency
/// refused or dropped the connection) rather than a bug. A request that fails with one is answered
/// <c>503 General.ServiceUnavailable</c> + <c>Retry-After</c> instead of 500. The registration of each client
/// adds its classifier (<c>AddPlatformRedis</c>); a transient database failure and a timeout are recognised by
/// the web layer itself.
/// </summary>
public interface ITransientFailureClassifier
{
    /// <summary><c>true</c> when <paramref name="exception"/> (one link of the chain) is a transient failure.</summary>
    bool IsTransient(Exception exception);
}
