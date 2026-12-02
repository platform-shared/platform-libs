namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// The caller's account id for the audit columns — in the kernel, so the persistence interceptors need not depend on the
/// security package.
/// </summary>
public interface ICurrentUserProvider
{
    /// <summary>The token's subject as it came; null with no HTTP caller (a consumer, a job) or a token naming none.</summary>
    string? CurrentUserId { get; }
}
