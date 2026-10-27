using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel.Serialization;

namespace Platform.Shared.Tests.Kernel.Serialization;

/// <summary>
/// Verifies the canonical platform JSON policy: camelCase names, case-insensitive reads,
/// explicit nulls on write and enums as strings — the single shape every channel must share.
/// </summary>
[TestFixture]
public class PlatformJsonTests
{
    private enum Suit { Hearts, Spades }

    private sealed record Card(string Name, Suit Suit, string? Note);

    [Test]
    public void CreateDefault_writes_camelCase_explicit_nulls_and_stringified_enums()
    {
        var options = PlatformJson.CreateDefault();

        var json = JsonSerializer.Serialize(new Card("ace", Suit.Spades, null), options);

        json.Should().Contain("\"name\":\"ace\"");
        json.Should().Contain("\"suit\":\"Spades\"");
        json.Should().Contain("\"note\":null");
    }

    [Test]
    public void ApplyDefaults_overrides_a_framework_default_that_skips_nulls()
    {
        var options = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        PlatformJson.ApplyDefaults(options);

        JsonSerializer.Serialize(new Card("ace", Suit.Spades, null), options).Should().Contain("\"note\":null");
    }

    [Test]
    public void CreateDefault_reads_property_names_case_insensitively()
    {
        var options = PlatformJson.CreateDefault();

        var card = JsonSerializer.Deserialize<Card>("""{"Name":"king","Suit":"Hearts"}""", options);

        card.Should().Be(new Card("king", Suit.Hearts, null));
    }

    [Test]
    public void ApplyDefaults_does_not_duplicate_the_enum_converter()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new JsonStringEnumConverter());

        PlatformJson.ApplyDefaults(options);

        options.Converters.OfType<JsonStringEnumConverter>().Should().HaveCount(1);
    }

    [Test]
    public void Default_policy_applies_the_canonical_defaults()
    {
        var options = new JsonSerializerOptions();

        PlatformJsonPolicy.Default.Apply(options);

        options.PropertyNamingPolicy.Should().Be(JsonNamingPolicy.CamelCase);
        options.PropertyNameCaseInsensitive.Should().BeTrue();
        options.DefaultIgnoreCondition.Should().Be(JsonIgnoreCondition.Never);
        options.Converters.OfType<JsonStringEnumConverter>().Should().ContainSingle();
    }
}
