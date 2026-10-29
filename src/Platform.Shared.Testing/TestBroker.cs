namespace Platform.Shared.Testing;

/// <summary>
/// The message broker of a test host that must not reach one. A service's test host left on its default broker
/// address (<c>localhost</c>) talks to whatever broker runs on the developer's machine — the local stack's — and
/// publishes its test events there. Pointed at <see cref="UnreachableHost"/> instead, its bus never connects: the
/// host still starts and serves, published events stay in the outbox (where a test can read them), and
/// <c>/ready</c> reports the bus degraded. A test that needs a real broker starts its own container.
/// </summary>
public static class TestBroker
{
    /// <summary>A host name that never resolves (the reserved <c>.invalid</c> top-level domain, RFC 2606).</summary>
    public const string UnreachableHost = "rabbitmq.invalid";
}
