namespace Platform.Shared.Kernel.Primitives;

/// <summary>
/// Classifies a domain error by intent so the web layer can map it to the right HTTP status
/// WITHOUT the domain knowing anything about HTTP. The mapping (see the web layer) is:
/// <list type="bullet">
/// <item><see cref="NotFound"/> → 404 — the resource does not exist.</item>
/// <item><see cref="Forbidden"/> → 403 — the caller is not allowed to act on it.</item>
/// <item><see cref="Unauthorized"/> → 401 — the caller is not authenticated.</item>
/// <item><see cref="Validation"/> → 422 — a well-formed request that violates a business rule.</item>
/// <item><see cref="Conflict"/> → 409 — a conflict with the current resource state (retry may succeed).</item>
/// </list>
/// </summary>
public enum DomainErrorKind
{
    /// <summary>A conflict with the current resource state (concurrency, a step out of its order, wrong lifecycle state) → 409.</summary>
    Conflict,

    /// <summary>A well-formed request that breaks a business rule (an amount over a limit, a date in the past) → 422.</summary>
    Validation,

    /// <summary>The referenced resource does not exist → 404.</summary>
    NotFound,

    /// <summary>The caller is authenticated but not allowed to perform the action → 403.</summary>
    Forbidden,

    /// <summary>The caller is not authenticated → 401.</summary>
    Unauthorized
}
