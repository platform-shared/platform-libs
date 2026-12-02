using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Platform.Shared.Kernel.Paging;

/// <summary>
/// The position in a feed: the boundary item's sort key values (the fields before the id) and its id, bound to the
/// order it was read in — a cursor presented under another order is refused. Opaque to the client: base64url of a
/// small JSON. It carries nothing secret — a tampered cursor only moves the position inside the same query.
/// </summary>
public sealed record PageCursor(string Sort, IReadOnlyList<JsonElement> Keys, Guid Id)
{
    /// <summary>
    /// The cursor at a page's boundary item: its values of the sort's fields before the id (<paramref name="keys"/>, in
    /// the sort's order) and its <paramref name="id"/>.
    /// </summary>
    public static PageCursor Of(ListSort sort, IReadOnlyList<object?> keys, Guid id)
        => new(sort.Signature, [.. keys.Select(key => JsonSerializer.SerializeToElement(key))], id);

    /// <summary>The text the client gets and sends back.</summary>
    public string Encode() => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Payload(Sort, Keys, Id)));

    /// <summary>
    /// Reads a cursor the client sent: well-formed, read under <paramref name="sort"/>, one key per field before the
    /// id. Anything else is <c>false</c> — the request is answered 400, never 500.
    /// </summary>
    public static bool TryDecode(string text, ListSort sort, [NotNullWhen(true)] out PageCursor? cursor)
    {
        cursor = null;
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(Base64Url.DecodeFromChars(text));
            if (payload?.Sort != sort.Signature || payload.Keys is null || payload.Keys.Count != sort.Fields.Count - 1)
            {
                return false;
            }

            cursor = new PageCursor(payload.Sort, payload.Keys, payload.Id);
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }
    }

    private sealed record Payload(
        [property: JsonPropertyName("s")] string Sort,
        [property: JsonPropertyName("k")] IReadOnlyList<JsonElement> Keys,
        [property: JsonPropertyName("i")] Guid Id);
}
