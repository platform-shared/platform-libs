namespace Platform.Shared.Kernel.Primitives;

/// <summary>What a domain error means to its caller; the web layer answers each with the status its member names.</summary>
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
