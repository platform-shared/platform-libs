using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A request as a process's web tracing records it (ASP.NET Core's, a piece of work, sampled — <c>AddPlatformWeb</c>), for
/// a host that runs no web half: the host registers the source (<see cref="AddRecordedRequests"/>), the test starts a
/// request where one would run.
/// </summary>
internal static class RecordedRequests
{
    private static readonly ActivitySource Requests = new("Platform.Shared.IntegrationTests.Requests");

    public static IServiceCollection AddRecordedRequests(this IServiceCollection services)
        => services.AddOpenTelemetry().WithTracing(tracing => tracing.AddSource(Requests.Name)).Services;

    public static Activity Start()
        => Requests.StartActivity("incoming-request", ActivityKind.Server)
           ?? throw new InvalidOperationException("No running host records the test's requests: register AddRecordedRequests.");
}
