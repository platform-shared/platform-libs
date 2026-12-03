using System.Globalization;
using System.Net.Mime;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Platform.Shared.Web;

/// <summary>
/// The error answers of an operation in the API document. Every one is the platform's problem
/// (<see cref="PlatformProblemDetails"/>, <c>application/problem+json</c>) — those the route declares (<c>ProducesProblem</c>:
/// its own refusals) and those the platform gives any route by what it is, read from its metadata as the pipeline reads it:
/// 400 — it takes a value the framework binds; 401 — it requires a signed-in caller; 403 — more than that; 413 and 415 — it
/// takes a body; 429 — a limiter counts it; 503 — a dependency of the process may be unavailable.
/// </summary>
internal static class ApiDocumentResponses
{
    private const string ProblemSchemaId = nameof(PlatformProblemDetails);
    private const string ProblemErrorSchemaId = nameof(ProblemError);

    // The JSON name of PlatformProblemDetails.Errors under the platform's policy.
    private const string ErrorsProperty = "errors";

    /// <summary>The extension of an error answer listing the <c>errorCode</c> values it may carry.</summary>
    public const string ErrorCodesExtension = "x-error-codes";

    public static async Task DescribeAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        operation.Responses ??= [];
        var common = await CommonStatusesAsync(context);
        foreach (var status in common)
        {
            operation.Responses.TryAdd(
                status.ToString(CultureInfo.InvariantCulture),
                new OpenApiResponse { Description = ReasonPhrases.GetReasonPhrase(status) });
        }

        var declared = context.Description.ActionDescriptor.EndpointMetadata.OfType<ErrorAnswerCodes>().ToList();
        var problem = await ProblemSchemaAsync(context, cancellationToken);
        foreach (var (status, response) in operation.Responses)
        {
            if (int.TryParse(status, NumberStyles.None, CultureInfo.InvariantCulture, out var code)
                && code >= StatusCodes.Status400BadRequest
                && response is OpenApiResponse described)
            {
                described.Content = new Dictionary<string, OpenApiMediaType>
                {
                    [MediaTypeNames.Application.ProblemJson] = new() { Schema = problem }
                };

                var codes = declared.Where(answer => answer.StatusCode == code).SelectMany(answer => answer.Codes)
                    .Concat(common.Contains(code) ? PlatformCodesOf(code) : [])
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                if (codes.Count > 0)
                {
                    NameTheCodes(described, code, codes);
                }
            }
        }

        // In the order of their codes, as a reader looks them up.
        var ordered = operation.Responses.OrderBy(response => response.Key, StringComparer.Ordinal).ToList();
        operation.Responses.Clear();
        foreach (var (status, response) in ordered)
        {
            operation.Responses.Add(status, response);
        }
    }

    // The codes of a status the platform gives any route by what it is: a validator's refusal or a value the binding could
    // not read for 400, the status's own code otherwise.
    private static IEnumerable<string> PlatformCodesOf(int status) => status == StatusCodes.Status400BadRequest
        ? [PlatformProblem.ValidationCode, PlatformProblem.CodeForStatus(status)]
        : [PlatformProblem.CodeForStatus(status)];

    // The codes an answer carries, for a client's generator (the extension) and its reader (the description).
    private static void NameTheCodes(OpenApiResponse response, int status, IReadOnlyList<string> codes)
    {
        response.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        response.Extensions[ErrorCodesExtension] = new JsonNodeExtension(new JsonArray([.. codes.Select(code => (JsonNode)code)]));
        response.Description = $"{ReasonPhrases.GetReasonPhrase(status)}: {string.Join(", ", codes.Select(code => $"`{code}`"))}.";
    }

    /// <summary>
    /// Drops the framework's own problem schema, which a route's <c>ProducesProblem</c> brings and no answer refers to once
    /// every error answer is the platform's.
    /// </summary>
    public static void DropTheFrameworksProblem(OpenApiDocument document) =>
        document.Components?.Schemas?.Remove(nameof(Microsoft.AspNetCore.Mvc.ProblemDetails));

    private static async Task<IReadOnlyList<int>> CommonStatusesAsync(OpenApiOperationTransformerContext context)
    {
        var description = context.Description;
        var metadata = description.ActionDescriptor.EndpointMetadata;
        var statuses = new List<int>();

        var values = description.ParameterDescriptions.Where(BindsAValue).ToList();
        if (values.Count > 0)
        {
            statuses.Add(StatusCodes.Status400BadRequest);
        }

        if (await PolicyOfAsync(context.ApplicationServices, metadata) is { } policy)
        {
            statuses.Add(StatusCodes.Status401Unauthorized);
            if (policy.Requirements.Any(requirement => requirement is not DenyAnonymousAuthorizationRequirement))
            {
                statuses.Add(StatusCodes.Status403Forbidden);
            }
        }

        if (values.Any(IsABody))
        {
            statuses.Add(StatusCodes.Status413PayloadTooLarge);
            statuses.Add(StatusCodes.Status415UnsupportedMediaType);
        }

        if (IsCountedByALimiter(context, metadata))
        {
            statuses.Add(StatusCodes.Status429TooManyRequests);
        }

        if (!metadata.OfType<NoDependencyEndpoint>().Any())
        {
            statuses.Add(StatusCodes.Status503ServiceUnavailable);
        }

        return statuses;
    }

    // A value the framework binds from the request may be one it cannot read — but a route value under a constraint never
    // reaches binding: the route does not match.
    private static bool BindsAValue(ApiParameterDescription parameter) =>
        parameter.Source.IsFromRequest
        && !(parameter.Source == BindingSource.Path && parameter.RouteInfo?.Constraints?.Any() == true);

    private static bool IsABody(ApiParameterDescription parameter) =>
        parameter.Source == BindingSource.Body || parameter.Source == BindingSource.Form || parameter.Source == BindingSource.FormFile;

    // As the authorization middleware decides it: the route's own requirements, else the fallback policy; none for a
    // route anyone may call.
    internal static async Task<AuthorizationPolicy?> PolicyOfAsync(IServiceProvider services, IList<object> metadata)
    {
        if (metadata.OfType<IAllowAnonymous>().Any() || services.GetService<IAuthorizationPolicyProvider>() is not { } provider)
        {
            return null;
        }

        return await AuthorizationPolicy.CombineAsync(
            provider, metadata.OfType<IAuthorizeData>(), metadata.OfType<AuthorizationPolicy>());
    }

    private static bool IsCountedByALimiter(OpenApiOperationTransformerContext context, IList<object> metadata)
    {
        if (metadata.OfType<DisableRateLimitingAttribute>().Any())
        {
            return false;
        }

        return metadata.OfType<EnableRateLimitingAttribute>().Any()
            || (context.ApplicationServices.GetService<ApiRateLimit>() is not null
                && ApiRateLimit.Counts(context.Description.HttpMethod ?? string.Empty, new PathString("/" + context.Description.RelativePath)));
    }

    // The platform's problem and its entries among the document's components, every error answer referring to them — a
    // client's generated types name both.
    private static async Task<IOpenApiSchema> ProblemSchemaAsync(
        OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var document = context.Document!;
        if (document.Components?.Schemas?.ContainsKey(ProblemSchemaId) != true)
        {
            var entry = await context.GetOrCreateSchemaAsync(typeof(ProblemError), null, cancellationToken);
            document.AddComponent(ProblemErrorSchemaId, entry);

            var schema = await context.GetOrCreateSchemaAsync(typeof(PlatformProblemDetails), null, cancellationToken);
            if (schema.Properties?.TryGetValue(ErrorsProperty, out var errors) == true && errors is OpenApiSchema list)
            {
                list.Items = new OpenApiSchemaReference(ProblemErrorSchemaId, document);
            }

            document.AddComponent(ProblemSchemaId, schema);
        }

        return new OpenApiSchemaReference(ProblemSchemaId, document);
    }
}
