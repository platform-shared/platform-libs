using System.Collections.Concurrent;
using FluentAssertions;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NUnit.Framework;
using Platform.Shared.Messaging;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// A process that consumes and has no database (a backend-for-frontend), wired with the platform's entry for it, on a
/// real RabbitMQ: its consumer runs, with no database registered at all — and with no inbox, a redelivered message runs
/// it again, which is why such a process takes only consumers whose effect does not change on a second run.
/// </summary>
[TestFixture]
public sealed class ConsumersWithoutADatabaseTests
{
    private IHost _host = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.AddPlatformTestLogging();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMQ:Host"] = IntegrationTestFixture.RabbitMqConnectionString
        });
        builder.Services.AddPlatformMassTransitConsumers(builder.Configuration, bus => bus.AddConsumer<StatelessNoteConsumer>());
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
    public void TheProcess_ShouldHaveNoDatabase() =>
        _host.Services.GetService<DbContext>().Should().BeNull();

    [Test]
    public async Task AMessage_ShouldBeConsumed_AndARedeliveredOneConsumedAgain()
    {
        TestLog.Arrange("one message id");
        var note = Guid.CreateVersion7();
        var messageId = NewId.NextGuid();
        var bus = _host.Services.GetRequiredService<IBus>();

        TestLog.Act("deliver the same message twice");
        await bus.Publish(new StatelessNote(note), context => context.MessageId = messageId);
        await bus.Publish(new StatelessNote(note), context => context.MessageId = messageId);

        TestLog.Assert("the consumer ran for each delivery: there is no inbox to recognise the second");
        (await Eventually.TrueAsync(() => StatelessNoteConsumer.Runs.GetValueOrDefault(note) == 2)).Should().BeTrue();
    }
}

public sealed record StatelessNote(Guid Id);

internal sealed class StatelessNoteConsumer : IConsumer<StatelessNote>
{
    public static readonly ConcurrentDictionary<Guid, int> Runs = new();

    public Task Consume(ConsumeContext<StatelessNote> context)
    {
        Runs.AddOrUpdate(context.Message.Id, 1, (_, count) => count + 1);
        return Task.CompletedTask;
    }
}
