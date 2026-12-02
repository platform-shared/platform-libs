using System.Diagnostics.CodeAnalysis;

namespace Platform.Shared.Kernel.Paging;

/// <summary>A field of a list's order.</summary>
/// <param name="Name">The field as a client writes it in <c>sort</c>.</param>
/// <param name="Descending">Whether the list runs from the greatest value down (<c>-</c> before the name).</param>
public sealed record SortField(string Name, bool Descending);

/// <summary>
/// A list's order, closed by <see cref="Id"/> so it is total and stable (the id takes the direction of the field
/// before it). Built only by <see cref="ListSortSpec.TryParse"/>, so every field is one the resource declared.
/// </summary>
public sealed record ListSort
{
    /// <summary>The field every order ends with.</summary>
    public const string Id = "id";

    internal ListSort(IReadOnlyList<SortField> fields) => Fields = fields;

    /// <summary>The fields in order, <see cref="Id"/> last.</summary>
    public IReadOnlyList<SortField> Fields { get; }

    /// <summary>The order as a client writes it, the id included — what a cursor is bound to.</summary>
    public string Signature => string.Join(',', Fields.Select(f => f.Descending ? "-" + f.Name : f.Name));
}

/// <summary>
/// The orders a resource allows: its declared <see cref="Fields"/> (each backed by an index; <see cref="ListSort.Id"/>
/// is always allowed), at most <see cref="MaxFields"/> of them besides the id, and the <see cref="Default"/> used when
/// the client names none. A feed pages by one field (a keyset comparison needs one direction); a registry may sort
/// by several. The client writes the JSON:API style: <c>sort=-createdAt,displayName</c> (minus = descending).
/// </summary>
public sealed record ListSortSpec(IReadOnlyList<string> Fields, string Default, int MaxFields = 1)
{
    /// <summary>
    /// Reads <paramref name="text"/> (the default when empty): every field declared, none twice, at most
    /// <see cref="MaxFields"/> besides the id, the id — if named — last.
    /// </summary>
    public bool TryParse(string? text, [NotNullWhen(true)] out ListSort? sort)
    {
        sort = null;
        var fields = new List<SortField>();
        foreach (var part in (string.IsNullOrWhiteSpace(text) ? Default : text).Split(','))
        {
            var token = part.Trim();
            var descending = token.StartsWith('-');
            var name = descending ? token[1..] : token;
            var known = name == ListSort.Id || Fields.Contains(name, StringComparer.Ordinal);
            var afterId = fields.Count > 0 && fields[^1].Name == ListSort.Id;
            if (!known || afterId || fields.Any(f => f.Name == name))
            {
                return false;
            }

            fields.Add(new SortField(name, descending));
        }

        if (fields.Count(f => f.Name != ListSort.Id) > MaxFields)
        {
            return false;
        }

        if (fields[^1].Name != ListSort.Id)
        {
            fields.Add(new SortField(ListSort.Id, fields[^1].Descending));
        }

        sort = new ListSort(fields);
        return true;
    }

    /// <summary>The order of a request its validator already accepted.</summary>
    /// <exception cref="ArgumentException">When the sort is not one the list allows — what the validator refuses first.</exception>
    public ListSort Parse(string? text)
        => TryParse(text, out var sort) ? sort : throw new ArgumentException($"The sort '{text}' is not allowed.", nameof(text));
}
