using System.Text;
using System.Text.Json;
using FluentValidation.Results;

namespace Platform.Shared.Web;

/// <summary>
/// Turns validation failures into <see cref="ProblemError"/> entries a frontend can bind to its form
/// fields and localize: the field path in camelCase (the shape the client sent), a stable code, and the
/// message placeholders as params.
/// </summary>
internal static class ValidationErrors
{
    /// <summary>The code prefix for FluentValidation's built-in validators (<c>NotNullValidator</c> → <c>Validation.NotNull</c>).</summary>
    private const string ValidationCodePrefix = "Validation.";
    private const string BuiltInValidatorSuffix = "Validator";

    // Placeholders that describe the input itself rather than the rule: they would echo the user's own
    // (possibly sensitive) value or repeat the field name, so they never travel as params.
    private static readonly HashSet<string> OmittedPlaceholders =
        new(StringComparer.Ordinal) { "PropertyName", "PropertyValue", "PropertyPath" };

    public static IReadOnlyList<ProblemError> From(IEnumerable<ValidationFailure> failures)
        => failures.Select(f => new ProblemError(
                FieldPath(f.PropertyName),
                Code(f.ErrorCode),
                f.ErrorMessage,
                Params(f.FormattedMessagePlaceholderValues)))
            .ToList();

    public static IReadOnlyList<ProblemError> From(System.ComponentModel.DataAnnotations.ValidationResult? result)
    {
        if (result is null)
        {
            return [];
        }

        var message = result.ErrorMessage ?? "Invalid value";
        var members = result.MemberNames.ToList();
        return members.Count == 0
            ? [new ProblemError(null, ValidationCodePrefix + "Invalid", message)]
            : members.Select(m => new ProblemError(FieldPath(m), ValidationCodePrefix + "Invalid", message)).ToList();
    }

    /// <summary>
    /// <c>Lines[0].Quantity</c> → <c>lines[0].quantity</c>: each segment's name is converted with the platform's
    /// camelCase policy, indexers are kept. An empty path (a rule on the whole object) → <c>null</c>.
    /// </summary>
    public static string? FieldPath(string? propertyPath)
    {
        if (string.IsNullOrWhiteSpace(propertyPath))
        {
            return null;
        }

        var builder = new StringBuilder(propertyPath.Length);
        foreach (var segment in propertyPath.Split('.'))
        {
            if (builder.Length > 0)
            {
                builder.Append('.');
            }

            var bracket = segment.IndexOf('[');
            var name = bracket < 0 ? segment : segment[..bracket];
            builder.Append(JsonNamingPolicy.CamelCase.ConvertName(name));
            if (bracket >= 0)
            {
                builder.Append(segment[bracket..]);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// A built-in validator's code (<c>GreaterThanOrEqualValidator</c>) becomes <c>Validation.GreaterThanOrEqual</c>;
    /// a code set explicitly with <c>.WithErrorCode(...)</c> is kept as-is.
    /// </summary>
    private static string Code(string? errorCode)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
        {
            return ValidationCodePrefix + "Invalid";
        }

        return errorCode.EndsWith(BuiltInValidatorSuffix, StringComparison.Ordinal)
            ? ValidationCodePrefix + errorCode[..^BuiltInValidatorSuffix.Length]
            : errorCode;
    }

    private static IReadOnlyDictionary<string, object?>? Params(IReadOnlyDictionary<string, object>? placeholders)
    {
        if (placeholders is null)
        {
            return null;
        }

        var values = placeholders
            .Where(p => !OmittedPlaceholders.Contains(p.Key))
            .ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Key), p => (object?)p.Value);
        return values.Count == 0 ? null : values;
    }
}
