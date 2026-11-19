namespace Platform.Shared.Storage;

/// <summary>
/// An object opened for reading: its content as a stream (read once, from the storage), its content type, its ETag
/// (quoted, as the storage gives it) and its length in bytes. Disposing it closes the connection to the storage.
/// </summary>
public sealed class StoredObject(Stream content, string contentType, string eTag, long length, IDisposable response)
    : IDisposable
{
    public Stream Content { get; } = content;

    public string ContentType { get; } = contentType;

    public string ETag { get; } = eTag;

    public long Length { get; } = length;

    public void Dispose() => response.Dispose();
}
