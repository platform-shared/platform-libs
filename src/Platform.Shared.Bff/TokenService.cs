using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Bff;

/// <summary>
/// The token lifecycle: the silent refresh (when the access token nears expiry) and the revocation at sign-out, through
/// the OpenIddict client against the identity provider's token and revocation endpoints.
/// </summary>
internal sealed class TokenService(
    OpenIddictClientService clientService,
    ISessionStore sessionStore,
    SessionRefreshes refreshes,
    IOptions<BffOptions> options,
    TimeProvider clock,
    ILogger<TokenService> logger) : ITokenService
{
    /// <summary>The dependency an upstream failure names.</summary>
    public const string IdentityDependency = "identity";

    public async Task<string?> GetFreshAccessTokenAsync(BffSession session, CancellationToken ct = default) =>
        IsFresh(session) ? session.AccessToken : await refreshes.RefreshAsync(session, ct);

    /// <summary>
    /// The refresh <see cref="SessionRefreshes"/> runs, once per session in flight: the stored session read again — a
    /// refresh that ended a moment ago left it fresh —, refreshed and stored. No request's cancellation: it serves them all.
    /// </summary>
    internal async Task<string?> RefreshStoredAsync(BffSession session)
    {
        var current = await sessionStore.GetAsync(session.StoreKey, CancellationToken.None);
        if (current is null)
        {
            return null;
        }

        if (IsFresh(current))
        {
            return current.AccessToken;
        }

        var refreshed = await RefreshAsync(current, CancellationToken.None);
        if (refreshed is null)
        {
            return null;
        }

        // Only over the session as it still is: one signed out or ended while the refresh ran stays ended.
        return await sessionStore.ReplaceAsync(refreshed, CancellationToken.None) ? refreshed.AccessToken : null;
    }

    public async Task RevokeAsync(BffSession session, CancellationToken ct = default)
    {
        try
        {
            await clientService.RevokeTokenAsync(new()
            {
                Token = session.RefreshToken,
                TokenTypeHint = OpenIddictConstants.TokenTypeHints.RefreshToken,
                CancellationToken = ct
            });
        }
        catch (Exception ex) when (ex is OpenIddictExceptions.ProtocolException or HttpRequestException)
        {
            // Best effort (RFC 7009): the session is already deleted here; an unrevoked refresh token only lives until
            // it expires.
            BffLog.RevocationFailed(logger, ex, session.SessionId);
        }
    }

    public async Task<bool> CanReachProviderAsync(CancellationToken ct = default)
    {
        try
        {
            // The client keeps the configuration it read, so the sign-out after this builds its redirect without a call.
            await clientService.GetServerConfigurationByIssuerAsync(new Uri(options.Value.Authority, UriKind.Absolute), ct);
            return true;
        }
        // The configuration manager reports a provider it could not read as an InvalidOperationException (IDX20803).
        catch (Exception ex) when (ex is OpenIddictExceptions.ProtocolException or HttpRequestException or InvalidOperationException)
        {
            BffLog.ProviderSignInNotEnded(logger, ex);
            return false;
        }
    }

    private bool IsFresh(BffSession session)
        => session.AccessTokenExpiresAtUtc > clock.GetUtcNow().Add(options.Value.RefreshWindow);

    /// <summary>
    /// Refreshes the access token with the stored refresh token. The new session snapshot, or null when the identity
    /// provider rejects the refresh token (<c>invalid_grant</c>: a new sign-in is needed). Any other failure means the
    /// identity provider could not serve the request — an upstream failure, not a dead session.
    /// </summary>
    private async Task<BffSession?> RefreshAsync(BffSession session, CancellationToken ct)
    {
        try
        {
            var result = await clientService.AuthenticateWithRefreshTokenAsync(new()
            {
                RefreshToken = session.RefreshToken,
                CancellationToken = ct
            });

            return session with
            {
                AccessToken = result.AccessToken,
                RefreshToken = result.RefreshToken ?? session.RefreshToken,
                AccessTokenExpiresAtUtc = AccessTokenExpiry.Of(result.AccessToken, result.AccessTokenExpirationDate)
            };
        }
        catch (OpenIddictExceptions.ProtocolException ex) when (ex.Error == OpenIddictConstants.Errors.InvalidGrant)
        {
            BffLog.SessionClosed(logger, session.SessionId);
            return null;
        }
        catch (Exception ex) when (ex is OpenIddictExceptions.ProtocolException or HttpRequestException)
        {
            throw new UpstreamException(IdentityDependency, "The access token could not be refreshed.", ex);
        }
    }
}
