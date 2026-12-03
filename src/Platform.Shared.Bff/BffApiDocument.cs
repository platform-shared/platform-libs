using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Platform.Shared.Web;
using Yarp.ReverseProxy.Configuration;

namespace Platform.Shared.Bff;

/// <summary>
/// A backend-for-frontend's API document says what its app calls: beside the BFF's own routes, every operation it
/// proxies, read from the document of the service behind it and named by the path the app calls (<c>/api/orders/{id}</c>
/// for the service's <c>/orders/{id}</c>). Each asks for the session's cookie — under <c>/api</c> the CSRF header too,
/// never the service's bearer token, which the browser never holds — and names the answers the BFF gives on the way: no
/// session, no CSRF header, its limit, no admin, a service it cannot reach, its session store down.
/// <para>
/// A route of the proxy carries a service's operations by its path's transform: a catch-all route with a prefix removed
/// carries every operation under the rest of its path; a route whose path a pattern sets carries the operation of that
/// pattern alone, which is named there only. The services' documents are read whenever the BFF's is, each from where its
/// service publishes it; one that cannot be read fails the BFF's, naming it — a partial document would leave the app's
/// types short in silence — and so does an operation id the document holds already, or a schema or a tag of a name it
/// holds with another content.
/// </para>
/// </summary>
internal sealed partial class BffApiDocument(
    IProxyConfigProvider proxy,
    IHttpClientFactory clients,
    IEnumerable<PlatformApiSecurity> proofs,
    BffApplication application) : IOpenApiDocumentTransformer
{
    /// <summary>The HTTP client the services' documents are read with.</summary>
    public const string ClientName = "platform-bff-api-documents";

    /// <summary>How long a service's document may take to come.</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    private const string ApiPrefix = "/api";
    private const string RemovePrefixTransform = "PathRemovePrefix";
    private const string PatternTransform = "PathPattern";
    private const string SchemaReferencePrefix = "#/components/schemas/";

    private static readonly PathString Api = new(ApiPrefix);

    public async Task TransformAsync(
        OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var config = proxy.GetConfig();
        var carried = new List<Carried>();
        foreach (var cluster in config.Clusters)
        {
            var routes = config.Routes.Where(route => route.ClusterId == cluster.ClusterId).Select(RouteMap.Of).OfType<RouteMap>().ToList();
            if (routes.Count > 0 && cluster.Destinations?.Values.FirstOrDefault() is { } destination)
            {
                var service = await ReadAsync(cluster.ClusterId, destination.Address, cancellationToken);
                carried.AddRange(Carry(cluster.ClusterId, service, routes, context.ApplicationServices));
            }
        }

        var ids = (document.Paths ?? []).Values
            .SelectMany(item => item.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
            .Select(operation => operation.OperationId)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        foreach (var operation in carried.DistinctBy(entry => (entry.Path, entry.Method)))
        {
            Add(document, operation, ids);
        }

        foreach (var (name, schema, cluster) in SchemasOf(carried))
        {
            AddSchema(document, name, schema, cluster);
        }
    }

    /// <summary>
    /// Puts a service's schema among the document's components: one of that name already there must say the same, or the
    /// document fails naming it — two types of one name would merge in a client's types.
    /// </summary>
    internal static void AddSchema(OpenApiDocument document, string name, IOpenApiSchema schema, string cluster)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        if (!document.Components.Schemas.TryGetValue(name, out var held))
        {
            document.Components.Schemas[name] = schema;
        }
        else if (!JsonNode.DeepEquals(JsonNode.Parse(Json(held)), JsonNode.Parse(Json(schema))))
        {
            throw new InvalidOperationException(
                $"The schema {name} of the proxied cluster {cluster} is another than the API document's own of that name.");
        }
    }

    private async Task<OpenApiDocument> ReadAsync(string cluster, string address, CancellationToken cancellationToken)
    {
        // Under the address's own path, as the proxy appends a request's path to it.
        var location = new Uri(address.TrimEnd('/') + OpenApiExtensions.DocumentPath, UriKind.Absolute);
        string json;
        try
        {
            json = await clients.CreateClient(ClientName).GetStringAsync(location, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            throw new InvalidOperationException(
                $"The API document of the proxied cluster {cluster} could not be read from {location}: {exception.Message}", exception);
        }

        return OpenApiDocument.Parse(json, OpenApiConstants.Json, settings: null).Document
            ?? throw new InvalidOperationException($"The API document of the proxied cluster {cluster} at {location} could not be parsed.");
    }

    // The service's operations a route carries, each under the path the app calls; one a pattern's route carries is
    // carried there only.
    private static IEnumerable<Carried> Carry(
        string cluster, OpenApiDocument service, IReadOnlyList<RouteMap> routes, IServiceProvider services)
    {
        foreach (var (template, item) in service.Paths ?? [])
        {
            foreach (var (method, operation) in item.Operations ?? [])
            {
                // A route of the path itself before a catch-all — the most specific catch-all, as the proxy picks it.
                var carrying = routes.FirstOrDefault(route => route.Exact && route.Upstream == template && route.Allows(method))
                    ?? routes.Where(route => !route.Exact && route.Allows(method) && route.Carries(template))
                        .MaxBy(route => route.Upstream.Length);
                if (carrying is not null)
                {
                    // Counted by the route's own limiter, or by the API's on the path the app calls.
                    var path = carrying.PathOf(template);
                    var limited = carrying.Limited || services.CountsAnApiRequest(method.Method, new PathString(path));
                    yield return new Carried(cluster, service, item, method, operation, path, limited);
                }
            }
        }
    }

    private void Add(OpenApiDocument document, Carried carried, HashSet<string> ids)
    {
        var operation = carried.Operation;
        if (operation.OperationId is { } id && !ids.Add(id))
        {
            throw new InvalidOperationException(
                $"The operation id {id} of the proxied cluster {carried.Cluster} ({carried.Method} {carried.Path}) is the API document's already.");
        }

        var underApi = new PathString(carried.Path).StartsWithSegments(Api);
        operation.Security = [Requirement(document, underApi)];
        if (operation.Tags is { Count: > 0 } tags)
        {
            operation.Tags = new HashSet<OpenApiTagReference>(tags.Select(tag => TagOf(document, carried, tag.Name ?? tag.Reference.Id ?? string.Empty)));
        }

        operation.AddErrorAnswer(document, StatusCodes.Status401Unauthorized);
        if (underApi)
        {
            operation.AddErrorAnswer(document, StatusCodes.Status403Forbidden, CsrfHeaderMiddleware.ErrorCode);
        }

        if (application.RequiresAdmin)
        {
            operation.AddErrorAnswer(document, StatusCodes.Status403Forbidden);
        }

        if (carried.Limited)
        {
            operation.AddErrorAnswer(document, StatusCodes.Status429TooManyRequests);
        }

        operation.AddErrorAnswer(document, StatusCodes.Status502BadGateway);
        operation.AddErrorAnswer(document, StatusCodes.Status503ServiceUnavailable);

        document.Paths ??= [];
        if (!document.Paths.TryGetValue(carried.Path, out var found) || found is not OpenApiPathItem item)
        {
            item = new OpenApiPathItem();
            document.Paths[carried.Path] = item;
        }

        item.Operations ??= [];
        item.Operations[carried.Method] = operation;
        foreach (var parameter in carried.Item.Parameters ?? [])
        {
            item.Parameters ??= [];
            item.Parameters.Add(parameter);
        }
    }

    // The session's cookie — and under /api the CSRF header — for every operation: a proxied route always requires a
    // session.
    private OpenApiSecurityRequirement Requirement(OpenApiDocument document, bool underApi)
    {
        var requirement = new OpenApiSecurityRequirement();
        foreach (var proof in proofs.Where(proof => underApi || proof.Name != CsrfHeaderMiddleware.HeaderName))
        {
            if (document.Components?.SecuritySchemes?.ContainsKey(proof.Name) != true)
            {
                document.AddComponent(proof.Name, proof.Scheme);
            }

            requirement[new OpenApiSecuritySchemeReference(proof.Name, document)] = [];
        }

        return requirement;
    }

    // The service's tag, described as the service describes it, among the document's.
    private static OpenApiTagReference TagOf(OpenApiDocument document, Carried carried, string name)
    {
        var description = carried.Service.Tags?.FirstOrDefault(tag => tag.Name == name)?.Description;
        document.Tags ??= new HashSet<OpenApiTag>();
        if (document.Tags.FirstOrDefault(tag => tag.Name == name) is not { } held)
        {
            document.Tags.Add(new OpenApiTag { Name = name, Description = description });
        }
        else if (held.Description != description)
        {
            throw new InvalidOperationException(
                $"The tag {name} of the proxied cluster {carried.Cluster} is described otherwise than the API document's own.");
        }

        return new OpenApiTagReference(name, document);
    }

    // The schemas the carried operations refer to, and those these refer to, each from its service once.
    private static IEnumerable<(string Name, IOpenApiSchema Schema, string Cluster)> SchemasOf(IReadOnlyList<Carried> carried)
    {
        var seen = new HashSet<(string, string)>();
        var pending = new Stack<(string Name, Carried From)>(
            carried.SelectMany(entry => ReferencesIn(Json(entry.Operation)).Select(name => (name, entry))));
        while (pending.TryPop(out var next))
        {
            if (!seen.Add((next.From.Cluster, next.Name))
                || next.From.Service.Components?.Schemas is not { } schemas
                || !schemas.TryGetValue(next.Name, out var schema))
            {
                continue;
            }

            yield return (next.Name, schema, next.From.Cluster);
            foreach (var name in ReferencesIn(Json(schema)))
            {
                pending.Push((name, next.From));
            }
        }
    }

    private static IEnumerable<string> ReferencesIn(string json) =>
        SchemaReference().Matches(json).Select(match => match.Groups["name"].Value);

    private static string Json(IOpenApiSerializable element)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        element.SerializeAsV31(new OpenApiJsonWriter(text));
        return text.ToString();
    }

    [GeneratedRegex("\"\\$ref\"\\s*:\\s*\"" + SchemaReferencePrefix + "(?<name>[^\"]+)\"")]
    private static partial Regex SchemaReference();

    // A route parameter's constraint, default or optional mark, as an OpenAPI path names the parameter without them.
    [GeneratedRegex(@"\{(?<name>[^}:=?]+)[^}]*\}")]
    private static partial Regex RouteParameter();

    // An operation a route carries: the service's, the path the app calls it by, whether a limiter counts it there.
    private sealed record Carried(
        string Cluster, OpenApiDocument Service, IOpenApiPathItem Item, HttpMethod Method, OpenApiOperation Operation,
        string Path, bool Limited);

    // What a route of the proxy carries, by its path's transform: a route of one path the service's operation of the path
    // it maps to (Exact), a catch-all every service's path under its base, under the prefix it removed.
    private sealed record RouteMap(bool Exact, string Upstream, string Public, IReadOnlyList<string>? Methods, bool Limited)
    {
        public static RouteMap? Of(RouteConfig route)
        {
            if (route.Match.Path is not { } path)
            {
                return null;
            }

            var transforms = route.Transforms ?? [];
            var removed = Transform(transforms, RemovePrefixTransform);
            var pattern = Transform(transforms, PatternTransform);
            var limited = route.RateLimiterPolicy is not null;
            var catchAll = path.IndexOf("/{*", StringComparison.Ordinal);
            if (catchAll >= 0)
            {
                var routeBase = path[..catchAll];
                removed ??= string.Empty;
                return pattern is null && routeBase.StartsWith(removed, StringComparison.Ordinal)
                    ? new RouteMap(false, routeBase[removed.Length..], removed, route.Match.Methods, limited)
                    : null;
            }

            var publicPath = RouteParameter().Replace(path, "{${name}}");
            var upstream = pattern
                ?? (removed is not null && publicPath.StartsWith(removed, StringComparison.Ordinal) ? publicPath[removed.Length..] : publicPath);
            return new RouteMap(true, upstream, publicPath, route.Match.Methods, limited);
        }

        public bool Allows(HttpMethod method) =>
            Methods is null || Methods.Contains(method.Method, StringComparer.OrdinalIgnoreCase);

        public bool Carries(string template) =>
            Upstream.Length == 0 || template == Upstream || template.StartsWith(Upstream + "/", StringComparison.Ordinal);

        public string PathOf(string template) => Exact ? Public : Public + template;

        private static string? Transform(IReadOnlyList<IReadOnlyDictionary<string, string>> transforms, string key) =>
            transforms.Select(transform => transform.TryGetValue(key, out var value) ? value : null).OfType<string>().FirstOrDefault();
    }
}
