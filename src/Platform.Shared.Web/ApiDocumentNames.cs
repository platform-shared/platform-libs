using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Platform.Shared.Web;

/// <summary>
/// The names of a document's schemas in one form: a type's own name without the <c>Dto</c> suffix a service's answers
/// carry, a generic's followed by its arguments' (<c>CursorPageOfOrder</c>), as ASP.NET Core names them otherwise; an
/// <c>EnumName&lt;T&gt;</c> is no schema of its own — its parameter refers to <c>T</c>'s — nor is a <c>JsonElement</c>,
/// a value of any shape its member describes. Two types of one name would
/// merge into one schema: the document fails instead, naming both.
/// </summary>
internal sealed class ApiDocumentNames
{
    private const string DtoSuffix = "Dto";

    private readonly ConcurrentDictionary<string, Type> _owners = new();

    /// <summary>The schema's name of a type, for <c>OpenApiOptions.CreateSchemaReferenceId</c>; null where the framework inlines it.</summary>
    public string? SchemaIdOf(JsonTypeInfo info)
    {
        // A JSON value of any shape is a schema saying nothing ({}): it stays where its member is, described there.
        var type = Nullable.GetUnderlyingType(info.Type) ?? info.Type;
        if (IsEnumName(type) || type == typeof(JsonElement) || OpenApiOptions.CreateDefaultSchemaReferenceId(info) is null)
        {
            return null;
        }

        var id = NameOf(type);
        var owner = _owners.GetOrAdd(id, type);
        return owner == type
            ? id
            : throw new InvalidOperationException(
                $"The API document would give two types one schema, {id}: {owner.FullName} and {type.FullName}.");
    }

    /// <summary>Points a query value of an <c>EnumName&lt;T&gt;</c> at <c>T</c>'s schema, which the document holds once.</summary>
    public static async Task ReferToTheEnumAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        foreach (var description in context.Description.ParameterDescriptions)
        {
            var type = description.Type is { } declared ? Nullable.GetUnderlyingType(declared) ?? declared : null;
            if (type is null || !IsEnumName(type)
                || operation.Parameters?.OfType<OpenApiParameter>().FirstOrDefault(p => p.Name == description.Name) is not { } parameter)
            {
                continue;
            }

            var document = context.Document!;
            var enumType = type.GetGenericArguments()[0];
            var id = NameOf(enumType);
            if (document.Components?.Schemas?.ContainsKey(id) != true)
            {
                document.AddComponent(id, await context.GetOrCreateSchemaAsync(enumType, null, cancellationToken));
            }

            parameter.Schema = new OpenApiSchemaReference(id, document);
        }
    }

    private static bool IsEnumName(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(EnumName<>);

    private static string NameOf(Type type)
    {
        var name = type.IsGenericType ? type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)] : type.Name;
        if (name.Length > DtoSuffix.Length && name.EndsWith(DtoSuffix, StringComparison.Ordinal))
        {
            name = name[..^DtoSuffix.Length];
        }

        return type.IsGenericType ? name + "Of" + string.Join("And", type.GetGenericArguments().Select(NameOf)) : name;
    }
}
