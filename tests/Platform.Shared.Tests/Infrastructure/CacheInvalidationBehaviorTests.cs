using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NUnit.Framework;
using Platform.Shared.Caching;
using Platform.Shared.Infrastructure.Behaviors;

namespace Platform.Shared.Tests.Infrastructure;

/// <summary>
/// The eviction of a command's cache keys: once the command has run — never before it, never for one that threw — and at
/// best effort: a flush that fails leaves the command's answer as it was and writes a warning. A service without a cache
/// has no collector, and the step does nothing.
/// </summary>
[TestFixture]
public sealed class CacheInvalidationBehaviorTests
{
    public sealed record SampleCommand : ICommand<string>;

    [Test]
    public async Task ACommand_ShouldFlushItsKeys_OnceItHasRun()
    {
        var collector = new RecordingCollector();
        var behavior = Behavior(collector, new FakeLogger<CacheInvalidationBehavior<SampleCommand, string>>());

        var answer = await behavior.Handle(new SampleCommand(), () =>
        {
            collector.Steps.Add("handler");
            return Task.FromResult("done");
        }, CancellationToken.None);

        answer.Should().Be("done");
        collector.Steps.Should().Equal("handler", "flush");
    }

    [Test]
    public async Task ACommandThatThrows_ShouldFlushNothing()
    {
        var collector = new RecordingCollector();
        var behavior = Behavior(collector, new FakeLogger<CacheInvalidationBehavior<SampleCommand, string>>());

        var run = () => behavior.Handle(new SampleCommand(), () => throw new InvalidOperationException("failed"), CancellationToken.None);

        await run.Should().ThrowAsync<InvalidOperationException>();
        collector.Steps.Should().BeEmpty("a command that did not commit has nothing to evict");
    }

    [Test]
    public async Task AFlushThatFails_ShouldLeaveTheAnswer_AndWriteAWarning()
    {
        var collector = new RecordingCollector { Fails = true };
        var logger = new FakeLogger<CacheInvalidationBehavior<SampleCommand, string>>();
        var behavior = Behavior(collector, logger);

        var answer = await behavior.Handle(new SampleCommand(), () => Task.FromResult("done"), CancellationToken.None);

        answer.Should().Be("done", "the command has committed; its stale entries expire by their lifetime");
        logger.Collector.GetSnapshot().Should().ContainSingle(record =>
            record.Level == LogLevel.Warning && record.Message.Contains(nameof(SampleCommand)));
    }

    [Test]
    public async Task AServiceWithoutACache_ShouldResolveTheStep_AndRunItsCommandsAsTheyAre()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();

        var behavior = ActivatorUtilities.CreateInstance<CacheInvalidationBehavior<SampleCommand, string>>(services);
        var answer = await behavior.Handle(new SampleCommand(), () => Task.FromResult("done"), CancellationToken.None);

        answer.Should().Be("done", "no collector is registered without a cache, and the step flushes none");
    }

    private static CacheInvalidationBehavior<SampleCommand, string> Behavior(
        ICacheEvictionCollector collector, ILogger<CacheInvalidationBehavior<SampleCommand, string>> logger) => new([collector], logger);

    /// <summary>A collector that records when it is flushed, and fails its flush when told to.</summary>
    private sealed class RecordingCollector : ICacheEvictionCollector
    {
        public List<string> Steps { get; } = [];

        public bool Fails { get; init; }

        public void Evict(string key) => Steps.Add($"evict {key}");

        public Task FlushAsync(CancellationToken ct = default)
        {
            Steps.Add("flush");
            return Fails ? Task.FromException(new InvalidOperationException("Redis is down.")) : Task.CompletedTask;
        }
    }
}
