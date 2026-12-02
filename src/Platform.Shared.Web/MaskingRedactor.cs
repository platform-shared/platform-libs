using Microsoft.Extensions.Compliance.Redaction;

namespace Platform.Shared.Web;

/// <summary>
/// Writes classified data to the logs as a fixed mask — never a part of the value, nor its length.
/// </summary>
public sealed class MaskingRedactor : Redactor
{
    /// <summary>What a classified value becomes in a log line.</summary>
    public const string Mask = "*****";

    /// <inheritdoc/>
    public override int GetRedactedLength(ReadOnlySpan<char> input) => Mask.Length;

    /// <inheritdoc/>
    public override int Redact(ReadOnlySpan<char> source, Span<char> destination)
    {
        Mask.AsSpan().CopyTo(destination);
        return Mask.Length;
    }
}
