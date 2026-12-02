using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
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

    // A field path's segments: a name, an index, a key the serializer quoted (one with characters a name cannot hold).
    private static readonly Regex Segment = new(
        @"\[(?<index>\d+)\]|\['(?<key>(?:[^']|'')*)'\]|(?<name>[^.\[\]']+)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <param name="exception">What the framework could not bind.</param>
    /// <param name="bodyType">The body's type the endpoint accepts, which the field path is kept within; null keeps it whole.</param>
    public static IReadOnlyList<ProblemError>? From(BadHttpRequestException exception, Type? bodyType)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is JsonException json)
            {
                return [new ProblemError(Within(FieldPath(json.Path), bodyType), InvalidJsonCode, InvalidJsonMessage)];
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

    /// <summary>
    /// A field path kept only as far as the body's type defines it: past a dictionary or a free JSON value its segments are
    /// keys the client made up, which the error would name and the log would write, so the path stops at the property that
    /// holds them (<c>labels['made-up key']</c> → <c>labels</c>); a segment the type does not know stops it too.
    /// </summary>
    public static string? Within(string? fieldPath, Type? bodyType)
    {
        if (fieldPath is null || bodyType is null)
        {
            return fieldPath;
        }

        var kept = new StringBuilder();
        var type = bodyType;
        foreach (Match segment in Segment.Matches(fieldPath))
        {
            if (HoldsKeysOfTheClients(type))
            {
                break;
            }

            if (segment.Groups["index"].Success)
            {
                if (ElementOf(type) is not { } element)
                {
                    break;
                }

                kept.Append(segment.Value);
                type = element;
                continue;
            }

            var name = segment.Groups["name"].Success ? segment.Groups["name"].Value : segment.Groups["key"].Value;
            if (PropertyNamed(type, name) is not { } property)
            {
                break;
            }

            kept.Append(kept.Length == 0 ? string.Empty : ".").Append(name);
            type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        }

        return kept.Length == 0 ? null : kept.ToString();
    }

    private static bool HoldsKeysOfTheClients(Type type) =>
        type == typeof(JsonElement) || typeof(JsonNode).IsAssignableFrom(type) || type == typeof(JsonDocument)
        || typeof(IDictionary).IsAssignableFrom(type)
        || type.GetInterfaces().Append(type).Any(face => face.IsGenericType
            && (face.GetGenericTypeDefinition() == typeof(IDictionary<,>)
                || face.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)));

    private static Type? ElementOf(Type type) =>
        type.IsArray ? type.GetElementType()
        : type == typeof(string) ? null
        : type.GetInterfaces().Append(type)
            .FirstOrDefault(face => face.IsGenericType && face.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            ?.GetGenericArguments()[0];

    // A property by the name the client wrote, as the platform's JSON reads it: its JsonPropertyName, else its camelCase name.
    private static PropertyInfo? PropertyNamed(Type type, string name) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(property => string.Equals(
            property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name),
            name, StringComparison.OrdinalIgnoreCase));
}
