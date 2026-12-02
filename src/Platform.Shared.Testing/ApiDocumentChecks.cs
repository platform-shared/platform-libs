using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace Platform.Shared.Testing;

/// <summary>
/// What a process's API document must say of every route, so a client's types come from it whole: a success, its JSON body
/// a named type (a client's generator names it) — a body of another media type (an image) is its own type — unless it has
/// none (204, a redirect), and every error answer the platform's problem — a body carrying <c>errorCode</c> and
/// <c>traceId</c>. A service's test reads its host's document and asserts <c>ProblemsOf(document).ShouldBeNone()</c>, and
/// the refusals its domain may answer with <c>MissingAnswers</c>.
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

    /// <summary>
    /// The answers each operation was expected to declare and does not, one line each (<c>PUT /items/{id}: no 409</c>) —
    /// none when every one is there; an operation is named by its method and its path as the document writes them
    /// (<c>PUT /items/{id}</c>). For a service's test of the refusals its domain may answer.
    /// </summary>
    public static IReadOnlyList<string> MissingAnswers(JsonElement document, IReadOnlyDictionary<string, int[]> expected)
    {
        var paths = document.GetProperty("paths");
        return [.. expected.SelectMany(operation => operation.Value
            .Select(status => status.ToString(CultureInfo.InvariantCulture))
            .Except(AnswersOf(paths, operation.Key))
            .Select(status => $"{operation.Key}: no {status}"))];
    }

    // The statuses an operation answers, found by its method and path.
    private static IEnumerable<string> AnswersOf(JsonElement paths, string operation)
    {
        var separator = operation.IndexOf(' ', StringComparison.Ordinal);
        var (method, path) = (operation[..separator], operation[(separator + 1)..]);
        return paths.TryGetProperty(path, out var item)
            ? item.EnumerateObject()
                .Where(member => member.Name.Equals(method, StringComparison.OrdinalIgnoreCase))
                .SelectMany(member => member.Value.GetProperty("responses").EnumerateObject())
                .Select(answer => answer.Name)
            : [];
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

        // JSON is a named type; another media type (an image) is a body of its own type, taken as it comes.
        if (!answer.Value.TryGetProperty("content", out var content) || !content.EnumerateObject().Any())
        {
            return "a success that names no body — 204 says there is none";
        }

        return content.TryGetProperty(Json, out _) && (Schema(answer.Value, Json) is not { } body || !IsNamed(body))
            ? "a body of no named type"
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
