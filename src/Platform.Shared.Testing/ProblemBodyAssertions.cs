using System.Net;
using System.Text.Json;
using NUnit.Framework;

namespace Platform.Shared.Testing;

/// <summary>
/// The assertion of a platform process's error answer: its status, its <c>errorCode</c> and a <c>traceId</c>. A status
/// alone also passes where the request never reached the rule under test — a route that does not exist answers 404
/// too, with <c>General.NotFound</c>. The body's fields are named here as a client reads them, not taken from the
/// platform's code, so a renamed field fails the tests that rely on it.
/// </summary>
public static class ProblemBodyAssertions
{
    /// <summary>
    /// Passes when the answer has the status, the error code and a trace id; returns its body, for the checks of the rest
    /// (its <c>errors</c>, its <c>params</c>). A failure quotes the body.
    /// </summary>
    public static async Task<JsonElement> ShouldBeProblemAsync(
        this HttpResponseMessage answer, HttpStatusCode status, string errorCode)
    {
        var read = await ReadAsync(answer, status, errorCode);
        if (read.Mismatch is not null)
        {
            Assert.Fail($"Expected {Expected(status, errorCode)}, but it {read.Mismatch}: {read.Body}");
        }

        return read.Problem!.Value;
    }

    /// <summary>
    /// Passes when every answer has the status, the error code and a trace id; fails naming each one that does not — by
    /// its request's method and path, with what it answered — all of them, not the first.
    /// </summary>
    public static async Task ShouldAllBeProblemsAsync(
        this IEnumerable<HttpResponseMessage> answers, HttpStatusCode status, string errorCode)
    {
        var wrong = new List<string>();
        foreach (var answer in answers)
        {
            var read = await ReadAsync(answer, status, errorCode);
            if (read.Mismatch is not null)
            {
                wrong.Add($"{RequestOf(answer)}: it {read.Mismatch}");
            }
        }

        wrong.ShouldBeNone($"every answer {Expected(status, errorCode)}");
    }

    private static string Expected(HttpStatusCode status, string errorCode) =>
        $"{(int)status} {errorCode} with a trace id";

    private static async Task<Answer> ReadAsync(HttpResponseMessage answer, HttpStatusCode status, string errorCode)
    {
        var body = await answer.Content.ReadAsStringAsync();
        var problem = ObjectOf(body);
        var code = TextOf(problem, "errorCode");
        var answered = $"answered {(int)answer.StatusCode} {code ?? "without an error code"}";
        var mismatch = answer.StatusCode != status || code != errorCode ? answered
            : string.IsNullOrEmpty(TextOf(problem, "traceId")) ? $"{answered} without a trace id"
            : null;
        return new Answer(body, problem, mismatch);
    }

    // The body as a JSON object, or null when it is none: empty, not JSON (a proxy's bare page), or JSON of another kind.
    private static JsonElement? ObjectOf(string body)
    {
        if (body.Length == 0)
        {
            return null;
        }

        try
        {
            var element = JsonElement.Parse(body);
            return element.ValueKind == JsonValueKind.Object ? element : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? TextOf(JsonElement? problem, string field) =>
        problem is { } body && body.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string RequestOf(HttpResponseMessage answer) => answer.RequestMessage is { } request
        ? $"{request.Method} {(request.RequestUri is { IsAbsoluteUri: true } uri ? uri.AbsolutePath : request.RequestUri?.OriginalString)}"
        : "an answer to no recorded request";

    private sealed record Answer(string Body, JsonElement? Problem, string? Mismatch);
}
