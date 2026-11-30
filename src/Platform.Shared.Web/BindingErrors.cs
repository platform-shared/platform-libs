using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Web;

/// <summary>
/// Turns a request the framework could not bind (<see cref="BadHttpRequestException"/>) into
/// <see cref="ProblemError"/> entries. When the body was not valid JSON or a value had the wrong type (an
/// unknown enum member, a string where a number belongs), the entry names the offending field by its JSON
/// path — the shape the client sent (<c>status</c>, <c>lines[0].quantity</c>). The framework's own message is
/// never echoed: it repeats the raw input and the server's type names.
/// </summary>
internal static class BindingErrors
{
    /// <summary>The entry code for a body that could not be read as the expected JSON.</summary>
    public const string InvalidJsonCode = "Request.InvalidJson";

    private const string InvalidJsonMessage =
        "The request body is not valid JSON, or a value does not match the expected type.";

    /// <summary>The entry code for a query or route value that could not be read as its parameter's type.</summary>
    public const string InvalidValueCode = "Request.InvalidValue";

    private const string InvalidValueMessage = "This value does not match the expected type.";

    // The framework names the parameter only in its message: Failed to bind parameter "Int32 limit" from "abc".
    // A test pins the wording, so a framework that rewords it fails there, not in production. The name is read inside
    // the first quotes only: the value after "from" is the client's and may itself look like that message.
    private static readonly Regex UnboundParameter = new(
        "^Failed to bind parameter \"[^\"]* (?<name>[^ \"]+)\" from \"", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static IReadOnlyList<ProblemError>? From(BadHttpRequestException exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is JsonException json)
            {
                return [new ProblemError(FieldPath(json.Path), InvalidJsonCode, InvalidJsonMessage)];
            }
        }

        var parameter = UnboundParameter.Match(exception.Message);
        if (parameter.Success)
        {
            return [new ProblemError(parameter.Groups["name"].Value, InvalidValueCode, InvalidValueMessage)];
        }

        // Any other binding failure (a missing body, a wrong content type) is described by the status and errorCode alone.
        return null;
    }

    /// <summary>
    /// <c>$.lines[0].quantity</c> → <c>lines[0].quantity</c>; <c>$[1]</c> → <c>[1]</c>; the document root
    /// (<c>$</c>, a syntax error before any field) or no path → <c>null</c>.
    /// </summary>
    public static string? FieldPath(string? jsonPath)
    {
        if (string.IsNullOrEmpty(jsonPath) || jsonPath == "$")
        {
            return null;
        }

        if (jsonPath.StartsWith("$.", StringComparison.Ordinal))
        {
            return jsonPath[2..];
        }

        return jsonPath.StartsWith('$') ? jsonPath[1..] : jsonPath;
    }
}
