namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// An external dependency the service relies on (an email provider, an object store, a third-party API)
/// failed or answered with an error. The web layer maps it to <c>502 Bad Gateway</c> with the code
/// <c>General.UpstreamFailure</c> and the <see cref="Dependency"/> name as a param — never the dependency's
/// own message, which can carry provider internals; that stays in the log (the message and the inner
/// exception). Inside a message consumer it is an ordinary failure the consumer retry policy retries.
/// </summary>
/// <param name="dependency">A stable, non-secret name of the dependency (e.g. <c>email-provider</c>), safe
/// to show a client.</param>
/// <param name="message">What failed, for the log only.</param>
/// <param name="innerException">The dependency's own error, for the log only.</param>
public sealed class UpstreamException(string dependency, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>The dependency's name, which the error answer names (<c>email-provider</c>).</summary>
    public string Dependency { get; } = dependency;
}
