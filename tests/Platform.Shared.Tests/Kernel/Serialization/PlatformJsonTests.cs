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
    public void CreateDefault_reads_an_enum_by_its_name_in_any_case()
    {
        var options = PlatformJson.CreateDefault();

        var card = JsonSerializer.Deserialize<Card>("""{"name":"king","suit":"spades"}""", options);

        card!.Suit.Should().Be(Suit.Spades);
    }

    [TestCase("""{"name":"ace","suit":1}""")] // a number that names a member
    [TestCase("""{"name":"ace","suit":9}""")] // a number that names none
    [TestCase("""{"name":"ace","suit":"1"}""")] // a number in quotes
    public void CreateDefault_does_not_read_an_enum_from_a_number(string json)
    {
        var options = PlatformJson.CreateDefault();

        var read = () => JsonSerializer.Deserialize<Card>(json, options);

        read.Should().Throw<JsonException>();
    }

    [Test]
    public void CreateDefault_does_not_write_an_enum_as_a_number()
    {
        var options = PlatformJson.CreateDefault();

        var write = () => JsonSerializer.Serialize(new Card("ace", (Suit)9, null), options);

        write.Should().Throw<JsonException>();
    }

    private sealed record Hand(int Count);

    [Test]
    public void ApplyDefaults_reads_a_number_only_as_a_number_over_the_webs_own_defaults()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        PlatformJson.ApplyDefaults(options);

        var read = () => JsonSerializer.Deserialize<Hand>("""{"count":"5"}""", options);
        read.Should().Throw<JsonException>("every channel reads a number alike — the bus and the cache never took a string");
        JsonSerializer.Deserialize<Hand>("""{"count":5}""", options).Should().Be(new Hand(5));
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
