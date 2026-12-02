using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Hosting;

namespace Platform.Shared.Bff;

/// <summary>
/// Checks the <c>Bff</c> section's sign-in and session keys: a missing or invalid value stops the start, and the error
/// names its key.
/// </summary>
public sealed class BffOptionsValidator : IValidateOptions<BffOptions>
{
    private const string Section = BffOptions.SectionName;

    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, BffOptions options)
    {
        List<string> failures = [.. FailuresOf(options)];
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static IEnumerable<string> FailuresOf(BffOptions options)
    {
        // The addresses a browser follows — the identity provider's and the BFF's own — are public: plain http only for a
        // local one.
        // The BFF's own returns name the paths its endpoints are mapped at.
        var publicAddresses = new (string Key, string? Value, string? Path)[]
        {
            (nameof(BffOptions.Authority), options.Authority, null),
            (nameof(BffOptions.RedirectUri), options.RedirectUri, BffEndpoints.SignInCallbackPath),
            (nameof(BffOptions.PostLogoutRedirectUri), options.PostLogoutRedirectUri, BffEndpoints.SignOutCallbackPath)
        };

        foreach (var (key, value, path) in publicAddresses)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var address)
                || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            {
                yield return $"{Section}:{key} must be an absolute http(s) address.";
            }
            else if (!PublicAddress.IsAllowed(address))
            {
                yield return $"{Section}:{key} must be {PublicAddress.Requirement}.";
            }
            else if (path is not null && address.AbsolutePath != path)
            {
                yield return $"{Section}:{key} must end with the path {path}.";
            }
        }

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            yield return $"{Section}:{nameof(BffOptions.ClientId)} is required.";
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            yield return $"{Section}:{nameof(BffOptions.ClientSecret)} is required.";
        }

        if (options.SessionSlidingExpiration <= TimeSpan.Zero)
        {
            yield return $"{Section}:{nameof(BffOptions.SessionSlidingExpiration)} must be positive.";
        }

        if (options.SessionAbsoluteExpiration is { } cap && cap <= TimeSpan.Zero)
        {
            yield return $"{Section}:{nameof(BffOptions.SessionAbsoluteExpiration)} must be positive when it is set.";
        }

        if (options.SessionCheckInterval <= TimeSpan.Zero)
        {
            yield return $"{Section}:{nameof(BffOptions.SessionCheckInterval)} must be positive.";
        }

        if (options.RefreshWindow < TimeSpan.Zero)
        {
            yield return $"{Section}:{nameof(BffOptions.RefreshWindow)} must not be negative.";
        }
    }
}
