using System.Collections.Frozen;

namespace Platform.Shared.Web;

/// <summary>
/// An enum in a query, read exactly as the responses spell it. The framework binds a plain enum with
/// <see cref="Enum.TryParse{TEnum}(string, out TEnum)"/>, which also takes a number, so an endpoint declares its
/// parameter as this type. The framework binds it through <see cref="TryParse"/> in the endpoint, after
/// authorization, and a value that names no member is the same 400 under the parameter's name as any other value
/// of the wrong type.
/// </summary>
public readonly record struct EnumName<TEnum>(TEnum Value)
    where TEnum : struct, Enum
{
    private static readonly FrozenDictionary<string, TEnum> Members =
        Enum.GetNames<TEnum>().ToFrozenDictionary(name => name, Enum.Parse<TEnum>);

    /// <summary>The binding contract of Minimal APIs: true only for a member's exact name.</summary>
    public static bool TryParse(string? value, out EnumName<TEnum> result)
    {
        var found = Members.TryGetValue(value ?? string.Empty, out var member);
        result = new EnumName<TEnum>(member);
        return found;
    }
}
