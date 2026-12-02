using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.Testing;

/// <summary>
/// Who may call each route of a host, read from the endpoints' own metadata: a service's test holds the routes anyone
/// may call to the list it means and every admin route to its policy, so a new route cannot open or lose its policy
/// unseen.
/// </summary>
public static class RouteAccess
{
    /// <summary>The method a route that takes any method is listed under.</summary>
    public const string AnyMethod = "*";

    /// <summary>
    /// Every route of the host — one entry per method, ordered by route — with the access it declares. Read from a
    /// started host's services.
    /// </summary>
    public static IReadOnlyList<RouteAccessEntry> Of(IServiceProvider services) =>
        [.. services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var pattern = endpoint.RoutePattern.RawText ?? string.Empty;
                var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
                var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Select(data => data.Policy)
                    .OfType<string>()
                    .ToList();
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } declared
                    ? declared
                    : [AnyMethod];
                return methods.Select(method => new RouteAccessEntry($"{method} {pattern}", anonymous, policies));
            })
            .OrderBy(entry => entry.Route, StringComparer.Ordinal)];
}

/// <summary>One route of a started host, as <c>RouteAccess.Of</c> lists it.</summary>
/// <param name="Route">The method and the route's pattern as it was mapped: <c>GET /orders/{id:guid}</c>.</param>
/// <param name="Anonymous">The route allows anonymous callers — anyone may call it.</param>
/// <param name="Policies">The authorization policies it names; none — the host's default or fallback policy decides.</param>
public sealed record RouteAccessEntry(string Route, bool Anonymous, IReadOnlyList<string> Policies);
