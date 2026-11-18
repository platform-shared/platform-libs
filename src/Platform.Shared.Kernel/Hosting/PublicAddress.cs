namespace Platform.Shared.Kernel.Hosting;

/// <summary>
/// The rule for a public address of a service — the one a browser, or another process, reaches it by: https, or plain
/// http only for a local address, where a local stack runs without TLS. The address's own scheme decides, as the scheme of
/// a listening address decides whether Kestrel speaks TLS; there is no switch to forget.
/// </summary>
public static class PublicAddress
{
    /// <summary>What the rule asks of an address, for the message of a setting that breaks it.</summary>
    public const string Requirement = "an https address, or an http one only when it is local (localhost, a name under .localhost, a loopback address)";

    /// <summary>
    /// Whether an absolute address is local to the machine: <c>localhost</c>, a name under <c>.localhost</c> or a loopback
    /// address. A relative address is not.
    /// </summary>
    public static bool IsLocal(Uri address) =>
        address.IsAbsoluteUri
        && (address.IsLoopback || address.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether an address may be a public one: an absolute https address, or an http one that is local.</summary>
    public static bool IsAllowed(Uri address) =>
        address.IsAbsoluteUri
        && (address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && IsLocal(address)));
}
