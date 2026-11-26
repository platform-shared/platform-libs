using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Platform.Shared.Caching;

/// <summary>
/// The shape of a cached type as a short fingerprint: the JSON names and types of what it holds, nested types, the
/// elements of a collection and the members of an enum included — read from the JSON policy's own contract of the
/// type, so it changes exactly when what is stored changes. An entry carries the shape it was written in; a reader of
/// another shape takes it as a miss, with no version to raise by hand when a cached type changes.
/// </summary>
internal static class CacheShape
{
    /// <summary>The fingerprint's length in hexadecimal digits (64 bits of SHA-256).</summary>
    private const int Length = 16;

    public static string Of(Type type, JsonSerializerOptions options)
    {
        // The contract of a type is given only by read-only options with a resolver: what the serializer itself does at
        // its first use, which may not have come yet.
        options.MakeReadOnly(populateMissingResolver: true);
        var description = new StringBuilder();
        Describe(type, options, description, []);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(description.ToString())))[..Length];
    }

    private static void Describe(Type type, JsonSerializerOptions options, StringBuilder into, HashSet<Type> open)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsEnum)
        {
            // The platform writes an enum by its members' names: a renamed or removed member is another shape.
            into.Append("enum(").AppendJoin(',', Enum.GetNames(type)).Append(')');
            return;
        }

        if (!open.Add(type))
        {
            // A type nested in itself: named, not described again.
            into.Append('^').Append(type.FullName);
            return;
        }

        var info = options.GetTypeInfo(type);
        switch (info.Kind)
        {
            case JsonTypeInfoKind.Object:
                into.Append('{');
                foreach (var property in info.Properties)
                {
                    into.Append(property.Name).Append(':');
                    Describe(property.PropertyType, options, into, open);
                    into.Append(';');
                }

                into.Append('}');
                break;
            case JsonTypeInfoKind.Enumerable:
                into.Append('[');
                Describe(info.ElementType!, options, into, open);
                into.Append(']');
                break;
            case JsonTypeInfoKind.Dictionary:
                into.Append('<');
                Describe(info.KeyType!, options, into, open);
                into.Append(',');
                Describe(info.ElementType!, options, into, open);
                into.Append('>');
                break;
            default:
                // A value the policy writes as one token (a string, a number, an id, a time, a JSON element).
                into.Append(type.FullName);
                break;
        }

        open.Remove(type);
    }
}
