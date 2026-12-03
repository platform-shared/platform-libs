using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NUnit.Framework;
using Platform.Shared.Kernel.Serialization;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// <see cref="HealthCheckExtensions.ToReadinessReport"/> states a health report the way <c>/ready</c> does, for a
/// process that reports its readiness elsewhere too.
/// </summary>
[TestFixture]
public class ReadinessReportTests
{
    [TestCase(HealthStatus.Healthy, ReadinessReport.Ready, ReadinessCheckStatus.Healthy)]
    [TestCase(HealthStatus.Degraded, ReadinessReport.Degraded, ReadinessCheckStatus.Degraded)]
    [TestCase(HealthStatus.Unhealthy, ReadinessReport.Unready, ReadinessCheckStatus.Unhealthy)]
    public void ToReadinessReport_ShouldStateTheWorstCheck_WithEveryCheckByName(
        HealthStatus redis, string expected, ReadinessCheckStatus redisCheck)
    {
        var report = new HealthReport(
            new Dictionary<string, HealthReportEntry>
            {
                ["redis"] = new(redis, null, TimeSpan.Zero, null, null),
                ["postgres"] = new(HealthStatus.Healthy, null, TimeSpan.Zero, null, null)
            },
            TimeSpan.Zero);

        var readiness = report.ToReadinessReport();

        readiness.Status.Should().Be(expected);
        readiness.Checks.Should().Equal(
            new ReadinessCheck("postgres", ReadinessCheckStatus.Healthy), new ReadinessCheck("redis", redisCheck));
    }

    [Test]
    public void ACheck_ShouldNameItsStatus_AsTheFrameworksStatusWasNamed() =>
        JsonSerializer.Serialize(new ReadinessCheck("redis", ReadinessCheckStatus.Degraded), PlatformJson.CreateDefault())
            .Should().Be("""{"name":"redis","status":"Degraded"}""", "what a client of the probe read stays the same");
}
