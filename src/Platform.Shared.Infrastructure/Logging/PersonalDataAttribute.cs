using Microsoft.Extensions.Compliance.Classification;

namespace Platform.Shared.Infrastructure.Logging;

/// <summary>The platform's classes of data that must never reach a log line as they are.</summary>
public static class PlatformDataClassifications
{
    /// <summary>The taxonomy of the platform's classifications (<see cref="DataClassification.TaxonomyName"/>).</summary>
    public const string TaxonomyName = "Platform";

    /// <summary>Data that identifies a person: an e-mail address, say.</summary>
    public static DataClassification Personal { get; } = new(TaxonomyName, nameof(Personal));
}

/// <summary>
/// Marks a <c>[LoggerMessage]</c> parameter as personal data: the platform logging (<c>UsePlatformSerilog</c>) writes it
/// as a mask, in the message and in the property alike. Content — a message's text, a password, a token — is not logged
/// at all, masked or not.
/// </summary>
public sealed class PersonalDataAttribute() : DataClassificationAttribute(PlatformDataClassifications.Personal);
