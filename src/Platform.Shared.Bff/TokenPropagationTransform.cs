using Yarp.ReverseProxy.Transforms;

namespace Platform.Shared.Bff;

/// <summary>
/// The proxy transform that attaches the session's Bearer access token, obtained for this request by
/// <see cref="SessionAccessTokenMiddleware"/>, to the downstream request. It replaces any Authorization header the
/// browser sent: the services behind only ever see the session's token.
/// </summary>
public sealed class TokenPropagationTransform : RequestTransform
{
    public override ValueTask ApplyAsync(RequestTransformContext context)
    {
        var accessToken = context.HttpContext.GetBffAccessToken()
            ?? throw new InvalidOperationException(
                "No access token for the proxied request; the proxy pipeline must run SessionAccessTokenMiddleware first.");

        context.ProxyRequest.Headers.Authorization = new("Bearer", accessToken);
        return ValueTask.CompletedTask;
    }
}
