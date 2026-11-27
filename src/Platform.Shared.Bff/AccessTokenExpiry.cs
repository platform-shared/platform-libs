using Microsoft.IdentityModel.JsonWebTokens;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Bff;

/// <summary>
/// When an access token expires: the token response's <c>expires_in</c> when it names one — the protocol recommends it,
/// no more — else the token's own <c>exp</c> when the token is a JWT (read, not validated: it came over the back channel).
/// Neither is the identity provider failing the protocol: an upstream failure, never a guess.
/// </summary>
internal static class AccessTokenExpiry
{
    public static DateTimeOffset Of(string accessToken, DateTimeOffset? responseExpiry)
    {
        if (responseExpiry is { } expiry)
        {
            return expiry;
        }

        var handler = new JsonWebTokenHandler();
        if (handler.CanReadToken(accessToken)
            && handler.ReadJsonWebToken(accessToken).TryGetPayloadValue<long>(JwtRegisteredClaimNames.Exp, out var exp))
        {
            return DateTimeOffset.FromUnixTimeSeconds(exp);
        }

        throw new UpstreamException(
            TokenService.IdentityDependency, "The identity provider named no expiry of the access token it issued.");
    }
}
