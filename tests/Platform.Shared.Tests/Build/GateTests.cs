using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Build;

/// <summary>
/// The platform's shared checks (<c>Platform.Shared.Build</c>) on small projects that each break one rule, built as a
/// repository that references the package builds them (<c>tests/Platform.Shared.Build.Fixtures</c>): every breach is
/// an error naming its rule, and code that keeps the rules builds. A real build, by <c>dotnet</c>, as a pipeline runs
/// it.
/// </summary>
[TestFixture]
public sealed partial class GateTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    private static readonly string[] Fixtures =
    [
        "Clean", "BannedApi", "Analyzers", "References", "Leaky.Domain", "Sample.Domain", "Sample.Application",
        "Sample.Infrastructure", "Sample.Tests", "PublicApi", "Style", "Settings",
    ];
    private string _fixtures = null!;
    private string[] _errors = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _fixtures = Path.Combine(RepositoryRoot(), "tests", "Platform.Shared.Build.Fixtures");
        _errors = ErrorLines(await DotnetAsync("build", Path.Combine(_fixtures, "Fixtures.slnx"), "--no-incremental"));
    }

    [TestCase("Clean")]
    [TestCase("Sample.Infrastructure")]
    [TestCase("Sample.Tests")]
    public void ProjectKeepingTheRules_ShouldBuild(string project) => LinesOf(project).ShouldBeNone();

    [Test]
    public void BannedApis_ShouldEachBeAnError()
    {
        var lines = LinesOf("BannedApi");

        lines.Select(Code).Should().Equal("RS0030", "RS0030", "RS0030");
        lines.Should().Contain(l => l.Contains("Guid.NewGuid")).And.Contain(l => l.Contains("DateTime.UtcNow"))
            .And.Contain(l => l.Contains("GetValue"));
    }

    [Test]
    public void AnalyzersRules_ShouldBeErrors() =>
        CodesOf("Analyzers").Should().BeEquivalentTo("CA1848", "CA2016", "CS0168", "IDE0005", "IDE0060", "IDE0060", "IDE0130");

    [Test]
    public void CodeStyleRules_ShouldBeErrors() =>
        // The package's own: the fixtures' editor config is a root of its own, so the libraries' never reaches them.
        CodesOf("Style").Should().BeEquivalentTo("IDE0011", "IDE0161");

    [Test]
    public void FixturesBuild_ShouldFailOnlyOnTheirRules() =>
        // An error no fixture owns - a project missing from a clean clone, a solution that does not load - means the
        // build never reached the rules, and every other test here would see nothing.
        _errors.Where(l => !Fixtures.Any(project => LinesOf(project).Contains(l))).Should().BeEmpty(
            "the fixtures' build stops only on the rules they break, but it wrote:{0}{1}",
            Environment.NewLine, string.Join(Environment.NewLine, _errors));

    [Test]
    public void APackagesPublicApi_ShouldBeDescribedWhole()
    {
        // Clean has both too and builds: only a project that ships as a package describes its public API whole — a
        // handler of a process describes the values of its operation, not the services it takes.
        var lines = LinesOf("PublicApi");

        lines.Should().ContainSingle(l => Code(l) == "CS1591" && l.Contains("Catalog.Undescribed"));
        lines.Should().ContainSingle(l => Code(l) == "CS1573" && l.Contains("percent"));
        lines.Should().HaveCount(2);
    }

    [Test]
    public void ForbiddenAndUnpinnedPackages_ShouldBeErrors()
    {
        var lines = LinesOf("References");

        lines.Should().ContainSingle(l => Code(l) == "PSB0001" && l.Contains("Microsoft.EntityFrameworkCore.InMemory"));
        lines.Should().ContainSingle(l => Code(l) == "PSB0003" && l.Contains("MediatR"));
    }

    [Test]
    public void DomainReferencingMoreThanTheKernel_ShouldBeAnError() =>
        LinesOf("Leaky.Domain").Should().ContainSingle(l => Code(l) == "PSB0002" && l.Contains("Configuration.Abstractions"));

    [Test]
    public void DomainQuerying_ShouldBeAnError() =>
        LinesOf("Sample.Domain").Should().NotBeEmpty().And.OnlyContain(l => Code(l) == "RS0030" && l.Contains("Queryable"));

    [Test]
    public void ApplicationReachingItsInfrastructure_ShouldBeAnError()
    {
        var lines = LinesOf("Sample.Application");

        lines.Select(Code).Should().Equal("PSB0002", "PSB0002");
        lines.Should().Contain(l => l.Contains("Sample.Infrastructure")).And.Contain(l => l.Contains("MassTransit"));
    }

    [Test]
    public async Task APlatformPackagesComments_ShouldReachTheApiDocumentsGenerator()
    {
        // The kernel's assembly beside this test, its documentation next to it, stands for the package's.
        var kernel = Path.Combine(TestContext.CurrentContext.TestDirectory, "Platform.Shared.Kernel.dll");

        var output = await DotnetAsync(
            "msbuild", Path.Combine(_fixtures, "ApiDocument", "ApiDocument.csproj"), "-restore", "-t:ResolveReferences",
            "-getItem:AdditionalFiles", $"-p:PlatformPackageAssembly={kernel}");

        var files = AdditionalFiles(output).Select(Path.GetFileName).ToList();
        files.Should().Contain("Platform.Shared.Kernel.xml", "the generator describes the platform's types from it");
        files.Should().NotContain("Microsoft.Extensions.Logging.Abstractions.xml", "only the platform's packages describe a document");
        files.Should().ContainSingle(file => file == "Platform.Shared.Sample.xml", "a project reference's file the framework gives already");
    }

    [Test]
    public void RepositorySettingsMissing_ShouldBeErrors() =>
        // The restore's settings and the editor's: a repository's own files hold them, since no restore and no editor
        // reads a package's — the build holds the files to them.
        CodesOf("Settings").Should().BeEquivalentTo("PSB0004", "PSB0005");

    [Test]
    public async Task VulnerablePackage_ShouldFailTheRestore()
    {
        // Restored alone: a failed restore stops every project of a build. The fixtures take the package's props as a
        // repository does, the restore reading none of them: the audit's settings are the repository's own.
        var output = await DotnetAsync("restore", Path.Combine(_fixtures, "Audit", "Audit.csproj"));

        ErrorLines(output).Should().Contain(l => Code(l) == "NU1903" && l.Contains("Newtonsoft.Json"));
    }

    private string[] LinesOf(string project) =>
        _errors.Where(l => l.Contains($"{Path.DirectorySeparatorChar}{project}{Path.DirectorySeparatorChar}")
                           || l.Contains($": {project} references ")).ToArray();

    private string[] CodesOf(string project) => LinesOf(project).Select(Code).ToArray();

    private static string Code(string line) => ErrorCode().Match(line).Groups["code"].Value;

    // The items MSBuild prints for -getItem, as JSON after whatever the restore wrote.
    private static IEnumerable<string> AdditionalFiles(string output)
    {
        using var json = JsonDocument.Parse(output[output.IndexOf('{', StringComparison.Ordinal)..]);
        return json.RootElement.GetProperty("Items").GetProperty("AdditionalFiles").EnumerateArray()
            .Select(item => item.GetProperty("Identity").GetString()!).ToList();
    }

    private static string[] ErrorLines(string output) =>
        output.Split('\n').Select(l => l.Trim()).Where(l => ErrorCode().IsMatch(l)).Distinct().ToArray();

    private static async Task<string> DotnetAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments.Concat(["-v:q", "-nologo", "-clp:NoSummary"]))
        {
            start.ArgumentList.Add(argument);
        }

        // The test runner's own MSBuild variables would point the build at the runner's MSBuild.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }

        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(Timeout);
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        await process.WaitForExitAsync(timeout.Token);
        return await output + await error;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PlatformShared.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The libraries' solution was not found above the tests.");
    }

    [GeneratedRegex(@": error (?<code>[A-Z]+\d+): ")]
    private static partial Regex ErrorCode();
}
