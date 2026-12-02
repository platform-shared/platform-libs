namespace Platform.Shared.Storage;

/// <summary>An object opened for reading, which holds a connection to the storage until it is disposed.</summary>
public sealed class StoredObject(Stream content, string contentType, string eTag, long length, IDisposable response)
    : IDisposable
{
    /// <summary>The content, read once, as it comes from the storage.</summary>
    public Stream Content { get; } = content;

    /// <summary>The content type the object was written with.</summary>
    public string ContentType { get; } = contentType;

    /// <summary>The object's ETag, quoted as the storage gives it — an HTTP answer's <c>ETag</c> as it is.</summary>
    public string ETag { get; } = eTag;

    /// <summary>The content's length in bytes.</summary>
    public long Length { get; } = length;

    /// <summary>Closes the connection to the storage.</summary>
    public void Dispose() => response.Dispose();
}
