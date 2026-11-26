using System.Collections.Concurrent;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Infrastructure;
using Platform.Shared.Kernel.Abstractions;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A service that only consumes (it publishes nothing), wired as such a service is (<c>AddPlatformDbContext</c> +
/// <c>AddPlatformMassTransitConsumers</c>), on a real PostgreSQL and a real RabbitMQ: a redelivered message is consumed
/// once — the inbox in its database recognises it — and nothing polls an outbox it never writes to.
/// </summary>
[TestFixture]
public sealed class ConsumerOnlyTests
{
    // How long a second run would take to come if it were going to; the broker round trip is milliseconds.
    private static readonly TimeSpan SecondRunWindow = TimeSpan.FromSeconds(2);

    private IHost _host = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = IntegrationTestFixture.ConnectionString,
            ["RabbitMQ:Host"] = IntegrationTestFixture.RabbitMqConnectionString
        });
        builder.Logging.AddPlatformTestLogging();
        builder.Services.AddPlatformInfrastructure();
        builder.Services.AddScoped<ICurrentUserProvider>(_ => new StubCurrentUser(null));
        builder.Services.AddPlatformMassTransitConsumers<TestDbContext>(builder.Configuration, bus => bus.AddConsumer<RecordNoteConsumer>());
        builder.Services.AddPlatformDbContext<TestDbContext>(builder.Configuration);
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
    public async Task ARedeliveredMessage_ShouldBeConsumedOnce()
    {
        TestLog.Arrange("one message id");
        var note = Guid.CreateVersion7();
        var messageId = NewId.NextGuid();
        var bus = _host.Services.GetRequiredService<IBus>();

        TestLog.Act("deliver the same message twice (as the broker does after a lost acknowledgement)");
        await bus.Publish(new RecordNote(note), context => context.MessageId = messageId);
        await bus.Publish(new RecordNote(note), context => context.MessageId = messageId);

        TestLog.Assert("the consumer ran once: the second delivery is recognised by its message id");
        (await Eventually.TrueAsync(() => RecordNoteConsumer.Runs.ContainsKey(note))).Should().BeTrue();
        await Task.Delay(SecondRunWindow);
        RecordNoteConsumer.Runs[note].Should().Be(1);
    }

    [Test]
    public void NothingShouldPollAnOutbox_TheServiceNeverWritesTo() =>
        _host.Services.GetServices<IHostedService>()
            .Select(service => service.GetType().Name)
            .Should().NotContain(name => name.StartsWith("BusOutboxDeliveryService", StringComparison.Ordinal));
}

public sealed record RecordNote(Guid Id);

/// <summary>A consumer that only reacts (as a push to a client would) and counts its runs.</summary>
internal sealed class RecordNoteConsumer : IConsumer<RecordNote>
{
    public static readonly ConcurrentDictionary<Guid, int> Runs = new();

    public Task Consume(ConsumeContext<RecordNote> context)
    {
        Runs.AddOrUpdate(context.Message.Id, 1, (_, count) => count + 1);
        return Task.CompletedTask;
    }
}
