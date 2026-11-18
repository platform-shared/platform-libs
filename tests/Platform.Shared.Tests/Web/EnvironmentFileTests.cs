using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// The environment file is the service's last configuration layer: its values win over the settings and the environment
/// variables before it, a deployment in Production does not start without it, elsewhere it is optional, and a file that is
/// not JSON stops the start.
/// </summary>
[TestFixture]
public sealed class EnvironmentFileTests
{
    private string _directory = string.Empty;

    [SetUp]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"environment-file-{Guid.CreateVersion7():N}");
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void DeleteDirectory() => Directory.Delete(_directory, recursive: true);

    [Test]
    public void TheFile_ShouldWinOverTheLayersBeforeIt_AndLeaveTheRestToThem()
    {
        var path = WriteFile("""{ "ConnectionStrings": { "Default": "from-the-file" } }""");
        var builder = Builder(Environments.Production);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = "from-appsettings",
            ["Messaging:Retry:Enabled"] = "true"
        });

        builder.UsePlatformEnvironmentFile(path);

        builder.Configuration["ConnectionStrings:Default"].Should().Be("from-the-file");
        builder.Configuration["Messaging:Retry:Enabled"].Should().Be("true");
    }

    [Test]
    public void Production_WithoutTheFile_ShouldStopTheStart_NamingItsPath()
    {
        var path = Path.Combine(_directory, "missing.json");

        var use = () => Builder(Environments.Production).UsePlatformEnvironmentFile(path);

        use.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(path);
    }

    [TestCase("Development")]
    [TestCase("Testing")]
    public void ElsewhereThanProduction_TheFile_ShouldBeOptional(string environment)
    {
        var use = () => Builder(environment).UsePlatformEnvironmentFile(Path.Combine(_directory, "missing.json"));

        use.Should().NotThrow();
    }

    [Test]
    public void AFileThatIsNotJson_ShouldStopTheStart()
    {
        var path = WriteFile("ConnectionStrings__Default=not-json");

        var use = () => Builder(Environments.Production).UsePlatformEnvironmentFile(path);

        use.Should().Throw<Exception>().Which.Message.Should().Contain(Path.GetFileName(path));
    }

    private string WriteFile(string content)
    {
        var path = Path.Combine(_directory, "environment.json");
        File.WriteAllText(path, content);
        return path;
    }

    private static HostApplicationBuilder Builder(string environment) =>
        Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environment });
}
