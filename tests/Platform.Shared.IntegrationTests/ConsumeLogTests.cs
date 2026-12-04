using System.Collections.Concurrent;
using System.Diagnostics;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Every consumed message leaves one line, as every HTTP request does: the message's type and id, how long it took —
/// under the trace of whatever published it, so a trace read in the log viewer shows the consumer's step too (a service
/// that only pushes, with no line of its own, was invisible in it). A slow one is a Warning. On a real RabbitMQ, wired as
/// a service is: one service whose threshold no consumption reaches, one whose threshold every consumption passes — so
/// neither outcome depends on how fast the machine is.
/// </summary>
[TestFixture]
public sealed class ConsumeLogTests
{
    private const string NeverSlow = "00:01:00";
    private const string AlwaysSlow = "00:00:00.001";

    private readonly TracedLogCollector _log = new();
    private IHost _quick = null!;
    private IHost _slow = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _quick = await StartAsync(NeverSlow, bus => bus.AddConsumer<QuickNoteConsumer>());
        _slow = await StartAsync(AlwaysSlow, bus => bus.AddConsumer<SlowNoteConsumer>());
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        foreach (var host in new[] { _quick, _slow }.Where(host => host is not null))
        {
            await host.StopAsync();
            host.Dispose();
        }
    }

    [Test]
    public async Task AConsumedMessage_ShouldLeaveOneLine_UnderThePublishersTrace()
    {
        TestLog.Arrange("a request, recorded as the process's web tracing records one");
        using var request = RecordedRequests.Start();
        var messageId = NewId.NextGuid();

        TestLog.Act("publish a message inside it");
        await _quick.Services.GetRequiredService<IBus>().Publish(new QuickNote(Guid.CreateVersion7()), context => context.MessageId = messageId);

        TestLog.Assert("one Information line naming the message's type and id, under the request's trace");
        (await Eventually.TrueAsync(() => LinesOf(messageId).Any())).Should().BeTrue();
        var line = LinesOf(messageId).Should().ContainSingle().Subject;
        line.Level.Should().Be(LogLevel.Information);
        line.Message.Should().Contain(nameof(QuickNote));
        line.TraceId.Should().Be(request.TraceId.ToString());
    }

    [Test]
    public async Task ASlowConsumer_ShouldLeaveAWarning()
    {
        var messageId = NewId.NextGuid();

        await _slow.Services.GetRequiredService<IBus>().Publish(new SlowNote(Guid.CreateVersion7()), context => context.MessageId = messageId);

        (await Eventually.TrueAsync(() => LinesOf(messageId).Any())).Should().BeTrue();
        LinesOf(messageId).Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    private async Task<IHost> StartAsync(string slowThreshold, Action<IBusRegistrationConfigurator> consumers)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(_log);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMQ:Host"] = IntegrationTestFixture.RabbitMqConnectionString,
            ["SlowRequests:Threshold"] = slowThreshold
        });
        builder.Services.AddDbContext<TestDbContext>(o => o.UsePlatformNpgsql(IntegrationTestFixture.ConnectionString));
        builder.Services.AddPlatformMassTransitConsumers<TestDbContext>(builder.Configuration, consumers);
        builder.Services.Configure<MassTransitHostOptions>(o => o.WaitUntilStarted = true);
        builder.Services.AddRecordedRequests();

        var host = builder.Build();
        await host.StartAsync();
        return host;
    }

    private IEnumerable<TracedLine> LinesOf(Guid messageId) =>
        _log.Lines.Where(line => line.Category == "Platform.Shared.Messaging.ConsumeLog"
            && line.Message.Contains(messageId.ToString(), StringComparison.Ordinal));
}

public sealed record QuickNote(Guid Id);

public sealed record SlowNote(Guid Id);

internal sealed class QuickNoteConsumer : IConsumer<QuickNote>
{
    public Task Consume(ConsumeContext<QuickNote> context) => Task.CompletedTask;
}

/// <summary>Takes longer than its service's slow threshold.</summary>
internal sealed class SlowNoteConsumer : IConsumer<SlowNote>
{
    public Task Consume(ConsumeContext<SlowNote> context) => Task.Delay(TimeSpan.FromMilliseconds(20), context.CancellationToken);
}

/// <summary>Collects every log line with the trace it was written under.</summary>
internal sealed class TracedLogCollector : ILoggerProvider
{
    public ConcurrentQueue<TracedLine> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new TracedLogger(categoryName, Lines);

    public void Dispose()
    {
    }

    private sealed class TracedLogger(string category, ConcurrentQueue<TracedLine> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => lines.Enqueue(new TracedLine(category, logLevel, formatter(state, exception), Activity.Current?.TraceId.ToString()));
    }
}

internal sealed record TracedLine(string Category, LogLevel Level, string Message, string? TraceId);
