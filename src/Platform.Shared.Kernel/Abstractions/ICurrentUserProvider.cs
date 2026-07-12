namespace Platform.Shared.Kernel.Abstractions;

/// <summary>
/// Provides the current user's ID for audit purposes.
/// Defined in Kernel so Infrastructure interceptors can use it without depending on Security.
/// </summary>
public interface ICurrentUserProvider
{
    string? CurrentUserId { get; }
}
