using System.Collections.Concurrent;
using System.Diagnostics;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Proves the trace of a publishing request continues in the consumer across a real RabbitMQ broker, the
/// way services run: the parent is an unrecorded request activity (ASP.NET starts one for its logs) and
/// nothing exports traces. Without the platform's tracing the consumer ran with no activity at all.
/// </summary>
[TestFixture]
public sealed class BusTracingTests
{
    private IHost _host = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.AddPlatformTestLogging();
        builder.Configuration["RabbitMQ:Host"] = IntegrationTestFixture.RabbitMqConnectionString;
        builder.Services.AddDbContext<TestDbContext>(o => o.UsePlatformNpgsql(IntegrationTestFixture.ConnectionString));
        builder.Services.AddPlatformMassTransitConsumers<TestDbContext>(
            builder.Configuration,
            bus => bus.AddConsumer<TracedConsumer>());
        builder.Services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = true);

        _host = builder.Build();
        await _host.StartAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
    }

    [Test]
    public async Task TraceOfThePublishingRequest_ShouldContinueInTheConsumer()
    {
        TestLog.Arrange("an unrecorded request activity, like the one ASP.NET starts for its logs");
        using var request = new Activity("incoming-request").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();

        TestLog.Act("publish a message inside it");
        await _host.Services.GetRequiredService<IBus>().Publish(new TracedMessage(id));

        TestLog.Assert("the consumer runs under the same trace id");
        (await Eventually.TrueAsync(() => TracedConsumer.TraceIds.ContainsKey(id))).Should().BeTrue();
        TracedConsumer.TraceIds[id].Should().Be(request.TraceId.ToString(),
            "the consumer's logs and the events it publishes must carry the trace of the request that caused them (headers seen: {0})",
            TracedConsumer.HeaderKeys.GetValueOrDefault(id));
    }
}

public sealed record TracedMessage(Guid Id);

public sealed class TracedConsumer : IConsumer<TracedMessage>
{
    public static readonly ConcurrentDictionary<Guid, string> TraceIds = new();

    public static readonly ConcurrentDictionary<Guid, string> HeaderKeys = new();

    public Task Consume(ConsumeContext<TracedMessage> context)
    {
        TraceIds[context.Message.Id] = Activity.Current?.TraceId.ToString() ?? string.Empty;
        HeaderKeys[context.Message.Id] = string.Join(", ", context.Headers.GetAll().Select(h => h.Key));
        return Task.CompletedTask;
    }
}
