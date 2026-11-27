using System.Collections.Concurrent;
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
public sealed class TokenService(
    OpenIddictClientService clientService,
    ISessionStore sessionStore,
    IOptions<BffOptions> options,
    TimeProvider clock,
    ILogger<TokenService> logger) : ITokenService
{
    /// <summary>The dependency an upstream failure names.</summary>
    public const string IdentityDependency = "identity";

    // Per-session locks guard against the refresh-token rotation race: two parallel
    // requests with an expiring access token must not both refresh (OpenIddict
    // refresh tokens are single-use; a double refresh invalidates one of them).
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    public async Task<string?> GetFreshAccessTokenAsync(BffSession session, CancellationToken ct = default)
    {
        if (IsFresh(session))
        {
            return session.AccessToken;
        }

        var gate = Locks.GetOrAdd(session.SessionId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            // Re-read inside the lock: another request may have already refreshed.
            var current = await sessionStore.GetAsync(session.StoreKey, ct);
            if (current is null)
            {
                return null;
            }

            if (IsFresh(current))
            {
                return current.AccessToken;
            }

            var refreshed = await RefreshAsync(current, ct);
            if (refreshed is null)
            {
                return null;
            }

            await sessionStore.SaveAsync(refreshed, ct);
            return refreshed.AccessToken;
        }
        finally
        {
            gate.Release();
            if (gate.CurrentCount == 1)
            {
                Locks.TryRemove(session.SessionId, out _);
            }
        }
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
