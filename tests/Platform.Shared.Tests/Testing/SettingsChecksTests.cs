using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

/// <summary>
/// A settings file holds the product's behaviour only: every key the behaviour list does not cover — by itself or by a
/// section above it — is reported, an empty one too.
/// </summary>
[TestFixture]
public sealed class SettingsChecksTests
{
    private string _file = string.Empty;

    [SetUp]
    public void WriteSettings()
    {
        _file = Path.Combine(Path.GetTempPath(), $"appsettings-{Guid.CreateVersion7():N}.json");
        File.WriteAllText(_file, """
            {
              "Logging": { "LogLevel": { "Default": "Information" } },
              "Messaging": { "Retry": { "Intervals": [ "00:00:01" ] } },
              "Auth": { "Audience": "platform", "Authority": "http://localhost:5100" },
              "ConnectionStrings": { "Default": "" }
            }
            """);
    }

    [TearDown]
    public void DeleteSettings() => File.Delete(_file);

    [Test]
    public void TheKeysTheBehaviourDoesNotCover_ShouldBeReported_EmptyOnesToo()
        => SettingsChecks.EnvironmentKeysIn(_file, "Logging", "Messaging", "Auth:Audience")
            .Should().Equal("Auth:Authority", "ConnectionStrings:Default");

    [Test]
    public void ASettingsFileOfBehaviourOnly_ShouldReportNothing()
        => SettingsChecks.EnvironmentKeysIn(_file, "Logging", "Messaging", "Auth", "ConnectionStrings").Should().BeEmpty();

    [Test]
    public void ASectionWithASimilarName_ShouldNotCoverAKey()
        => SettingsChecks.EnvironmentKeysIn(_file, "Logging", "Messaging", "Auth:Audience", "Connection")
            .Should().Contain("ConnectionStrings:Default");
}
