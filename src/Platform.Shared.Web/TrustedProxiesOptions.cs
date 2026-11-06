namespace Platform.Shared.Web;

/// <summary>
/// The proxies whose <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c> headers a service trusts (the
/// <c>ForwardedHeaders</c> section): their addresses and networks. None named — the headers are ignored. An entry that is
/// not an address (or not a network in CIDR form) stops the start.
/// </summary>
public sealed class TrustedProxiesOptions
{
    /// <summary>The configuration section the trusted proxies are read from.</summary>
    public const string SectionName = "ForwardedHeaders";

    /// <summary>The proxies' addresses (<c>10.0.0.5</c>).</summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>The proxies' networks in CIDR form (<c>10.0.0.0/24</c>).</summary>
    public string[] KnownNetworks { get; set; } = [];
}
