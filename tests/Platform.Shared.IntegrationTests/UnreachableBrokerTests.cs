using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;
using Platform.Shared.Web;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A test host on <see cref="TestBroker.UnreachableHost"/> reaches no broker and still works: it starts at once,
/// serves, and reports its bus degraded — so a service's tests never publish into a developer's local broker.
/// </summary>
[TestFixture]
public sealed class UnreachableBrokerTests
{
    [Test]
    public async Task HostOnTheUnreachableBroker_ShouldStartAndStayReady_WithTheBusDegraded()
    {
        TestLog.Arrange("a service host whose bus points at the unreachable broker");
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.AddPlatformTestLogging("MassTransit", "Microsoft.Extensions.Diagnostics.HealthChecks");
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Configuration["RabbitMQ:Host"] = TestBroker.UnreachableHost;
        builder.Services.AddDbContext<TestDbContext>(o => o.UsePlatformNpgsql(IntegrationTestFixture.ConnectionString));
        builder.Services.AddPlatformMassTransitConsumers<TestDbContext>(builder.Configuration, bus => bus.AddConsumer<NoteConsumer>());
        await using var app = builder.Build();
        app.UsePlatformWeb();

        TestLog.Act("start it and probe readiness");
        var starting = Stopwatch.StartNew();
        await app.StartAsync();
        starting.Stop();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var degraded = await Eventually.TrueAsync(async () =>
        {
            var response = await client.GetAsync("/ready");
            return response.IsSuccessStatusCode
                && (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString() == ReadinessReport.Degraded;
        }, TimeSpan.FromSeconds(30));

        TestLog.Assert("started without waiting for a broker; ready, with the bus reported degraded");
        starting.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        degraded.Should().BeTrue("the bus cannot connect, and a broker is a soft dependency");
    }

    /// <summary>A consumer gives the bus a receive endpoint, so its check sees the broker.</summary>
    private sealed class NoteConsumer : IConsumer<Note>
    {
        public Task Consume(ConsumeContext<Note> context) => Task.CompletedTask;
    }

    public sealed record Note;
}
