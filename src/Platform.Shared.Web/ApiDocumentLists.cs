using System.Globalization;
using Microsoft.OpenApi;
using Platform.Shared.Kernel.Paging;

namespace Platform.Shared.Web;

/// <summary>
/// The platform's list parameters in the API document — <c>limit</c>, <c>before</c>, <c>after</c>, <c>sort</c> of a feed,
/// <c>page</c>, <c>pageSize</c> of a registry, <c>q</c> of a search — described once and bounded by
/// <see cref="ListLimits"/>, on whichever route takes them: their names and bounds are the platform's contract of lists,
/// not a route's. A route's own description of one (its handler's <c>param</c>) stays. The framework could not say it
/// once: on .NET 10 a record taken <c>[AsParameters]</c> gives its members' comments to no parameter, and a validation
/// attribute on such a member fails the document.
/// </summary>
internal static class ApiDocumentLists
{
    private sealed record ListParameter(string Description, int? Minimum = null, int? Maximum = null, bool IsText = false);

    private static readonly Dictionary<string, ListParameter> Parameters = new(StringComparer.Ordinal)
    {
        ["limit"] = new($"How many items, 1 to {ListLimits.MaxLimit}.", 1, ListLimits.MaxLimit),
        ["before"] = new("A cursor: the items before it in the list's order — a page's `nextCursor` of a descending list."),
        ["after"] = new("A cursor: the items after it in the list's order — a page's `previousCursor`, to read what arrived since."),
        ["sort"] = new("The order by a field the list allows, `-` before it for descending (`-createdAt`); the list's own when absent."),
        ["page"] = new("The page's number, from 1.", 1),
        ["pageSize"] = new($"Rows per page, 1 to {ListLimits.MaxLimit}.", 1, ListLimits.MaxLimit),
        ["q"] = new(
            $"Text to search for, {ListLimits.MinSearchLength} to {ListLimits.MaxSearchLength} characters.",
            ListLimits.MinSearchLength, ListLimits.MaxSearchLength, IsText: true)
    };

    public static void Describe(OpenApiOperation operation)
    {
        foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
        {
            if (parameter.In != ParameterLocation.Query || parameter.Name is not { } name
                || !Parameters.TryGetValue(name, out var list))
            {
                continue;
            }

            parameter.Description ??= list.Description;
            if (parameter.Schema is OpenApiSchema schema)
            {
                Bound(schema, list);
            }
        }
    }

    private static void Bound(OpenApiSchema schema, ListParameter list)
    {
        if (list.IsText)
        {
            schema.MinLength ??= list.Minimum;
            schema.MaxLength ??= list.Maximum;
            return;
        }

        schema.Minimum ??= list.Minimum?.ToString(CultureInfo.InvariantCulture);
        schema.Maximum ??= list.Maximum?.ToString(CultureInfo.InvariantCulture);
    }
}
