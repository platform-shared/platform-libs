using System.Globalization;
using System.Net.Mime;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.OpenApi;

namespace Platform.Shared.Web;

/// <summary>
/// An error answer of an operation in the API document, as the platform writes every one: the platform's problem
/// (<c>PlatformProblemDetails</c>, <c>application/problem+json</c>) naming the <c>errorCode</c> values it may carry — the
/// <c>x-error-codes</c> extension a client's generator reads and a line of its description. For a package that puts
/// operations into a document by itself — a backend-for-frontend those it proxies — and names the answers it gives on the
/// way.
/// </summary>
public static class ApiDocumentErrors
{
    /// <summary>The extension of an error answer listing the <c>errorCode</c> values it may carry.</summary>
    public const string CodesExtension = "x-error-codes";

    /// <summary>
    /// The operation answers <paramref name="status"/> (400 or more) with the platform's problem carrying
    /// <paramref name="codes"/> — the platform's code of that status when none is named — beside the codes its answer of
    /// that status names already; the answers stay in the order of their statuses. The document holds the problem's
    /// schema already (any error answer of its own brings it): an <see cref="InvalidOperationException"/> otherwise.
    /// </summary>
    public static void AddErrorAnswer(
        this OpenApiOperation operation, OpenApiDocument document, int status, params string[] codes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(status, 400);
        if (document.Components?.Schemas?.ContainsKey(nameof(PlatformProblemDetails)) != true)
        {
            throw new InvalidOperationException(
                $"The API document holds no {nameof(PlatformProblemDetails)} schema for an error answer to refer to.");
        }

        operation.Responses ??= [];
        var key = status.ToString(CultureInfo.InvariantCulture);
        if (!operation.Responses.TryGetValue(key, out var found) || found is not OpenApiResponse answer)
        {
            answer = new OpenApiResponse();
            operation.Responses[key] = answer;
        }

        answer.Content = new Dictionary<string, OpenApiMediaType>
        {
            [MediaTypeNames.Application.ProblemJson] = new() { Schema = new OpenApiSchemaReference(nameof(PlatformProblemDetails), document) }
        };
        Name(answer, status, [.. CodesOf(answer).Concat(codes.Length > 0 ? codes : [PlatformProblem.CodeForStatus(status)]).Distinct(StringComparer.Ordinal)]);
        InStatusOrder(operation.Responses);
    }

    /// <summary>The codes an answer carries, for a client's generator (the extension) and its reader (the description).</summary>
    internal static void Name(OpenApiResponse answer, int status, IReadOnlyList<string> codes)
    {
        answer.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        answer.Extensions[CodesExtension] = new JsonNodeExtension(new JsonArray([.. codes.Select(code => (JsonNode)code)]));
        answer.Description = $"{ReasonPhrases.GetReasonPhrase(status)}: {string.Join(", ", codes.Select(code => $"`{code}`"))}.";
    }

    /// <summary>The answers in the order of their statuses, as a reader looks them up.</summary>
    internal static void InStatusOrder(OpenApiResponses responses)
    {
        var ordered = responses.OrderBy(response => response.Key, StringComparer.Ordinal).ToList();
        responses.Clear();
        foreach (var (status, response) in ordered)
        {
            responses.Add(status, response);
        }
    }

    // The codes an answer names already — read from its extension as the document's reader gives it.
    private static IEnumerable<string> CodesOf(OpenApiResponse answer) =>
        answer.Extensions?.TryGetValue(CodesExtension, out var extension) == true
        && extension is JsonNodeExtension { Node: JsonArray codes }
            ? codes.Select(code => code?.GetValue<string>()).OfType<string>()
            : [];
}
