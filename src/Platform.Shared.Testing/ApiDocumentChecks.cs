using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Platform.Shared.Testing;

/// <summary>
/// What a process's API document must say of every route, so a client's types come from it whole: a success, its body a
/// named type (a client's generator names it) unless it has none (204, a redirect), and every error answer the platform's
/// problem — a body carrying <c>errorCode</c> and <c>traceId</c>. A service's test reads its host's document and asserts
/// <c>ProblemsOf(document).ShouldBeNone()</c>.
/// </summary>
public static class ApiDocumentChecks
{
    /// <summary>Where a process publishes its API document.</summary>
    public const string Path = "/openapi/v1.json";

    private const string Json = "application/json";
    private const string ProblemJson = "application/problem+json";
    private const string SchemaReferencePrefix = "#/components/schemas/";

    // The members by which a body is the platform's problem.
    private static readonly string[] ProblemMembers = ["errorCode", "traceId"];

    /// <summary>The API document of a started host, from <see cref="Path"/>.</summary>
    public static async Task<JsonElement> ReadAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>(new Uri(Path, UriKind.Relative));

    /// <summary>
    /// Every way the document falls short, one line each naming the operation and the answer — none for a whole one.
    /// </summary>
    public static IReadOnlyList<string> ProblemsOf(JsonElement document)
    {
        var problems = new List<string>();
        foreach (var path in document.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject().Where(member => member.Name != "parameters"))
            {
                var name = $"{operation.Name.ToUpperInvariant()} {path.Name}";
                var answers = operation.Value.TryGetProperty("responses", out var responses)
                    ? [.. responses.EnumerateObject()]
                    : new List<JsonProperty>();

                if (!answers.Any(answer => Status(answer) is >= 200 and < 400))
                {
                    problems.Add($"{name}: no success answer");
                }

                foreach (var answer in answers)
                {
                    if (WhatIsWrongWith(document, answer) is { } wrong)
                    {
                        problems.Add($"{name} {answer.Name}: {wrong}");
                    }
                }
            }
        }

        return problems;
    }

    private static int Status(JsonProperty answer) =>
        int.TryParse(answer.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var status) ? status : 0;

    private static string? WhatIsWrongWith(JsonElement document, JsonProperty answer)
    {
        var status = Status(answer);
        if (status >= 400)
        {
            return Schema(answer.Value, ProblemJson) is { } problem && IsThePlatformsProblem(document, problem)
                ? null
                : "not the platform's problem";
        }

        // A body promised by a success, or none, as 204 and a redirect say.
        if (status is 204 or >= 300)
        {
            return null;
        }

        return Schema(answer.Value, Json) is not { } body ? "a success that names no body — 204 says there is none"
            : !IsNamed(body) ? "a body of no named type"
            : null;
    }

    private static JsonElement? Schema(JsonElement answer, string mediaType) =>
        answer.TryGetProperty("content", out var content)
        && content.TryGetProperty(mediaType, out var media)
        && media.TryGetProperty("schema", out var schema)
            ? schema
            : null;

    // A reference to a component, or a list of them.
    private static bool IsNamed(JsonElement schema) =>
        schema.TryGetProperty("$ref", out _)
        || (schema.TryGetProperty("items", out var items) && items.TryGetProperty("$ref", out _));

    private static bool IsThePlatformsProblem(JsonElement document, JsonElement schema)
    {
        var resolved = schema.TryGetProperty("$ref", out var reference)
            && reference.GetString() is { } target
            && target.StartsWith(SchemaReferencePrefix, StringComparison.Ordinal)
            ? document.GetProperty("components").GetProperty("schemas").GetProperty(target[SchemaReferencePrefix.Length..])
            : schema;

        return resolved.TryGetProperty("properties", out var properties)
            && ProblemMembers.All(member => properties.TryGetProperty(member, out _));
    }
}
