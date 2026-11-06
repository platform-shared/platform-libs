using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Behaviors;
using Platform.Shared.Kernel.Diagnostics;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Tests.Infrastructure;

/// <summary>
/// The levels <see cref="LoggingBehavior{TRequest, TResponse}"/> logs at: the entry at Debug; the exit of a command at
/// Information and of a query at Debug; a request slower than the threshold as a Warning; an expected rejection (invalid
/// input, a broken domain rule — the caller gets a 4xx) as a Warning and only a fault as an Error, so error alerts in Seq
/// mean something went wrong on the server.
/// </summary>
[TestFixture]
public class LoggingBehaviorTests
{
    public sealed record SampleQuery;

    public sealed record SampleCommand : ICommand<string>;

    private static readonly TimeSpan Generous = TimeSpan.FromSeconds(10);

    private static async Task<IReadOnlyList<LogLevel>> LevelsAsync<TRequest>(
        TRequest request, Func<Task<string>> handler, TimeSpan threshold)
        where TRequest : notnull
    {
        var logger = new CapturingLogger<LoggingBehavior<TRequest, string>>();
        var behavior = new LoggingBehavior<TRequest, string>(
            logger, Options.Create(new SlowRequestOptions { Threshold = threshold }));

        await behavior.Handle(request, () => handler(), CancellationToken.None);
        return logger.Levels;
    }

    private static async Task<LogLevel> LastLevelWhenTheHandlerThrowsAsync(Exception exception)
    {
        var logger = new CapturingLogger<LoggingBehavior<SampleQuery, string>>();
        var behavior = new LoggingBehavior<SampleQuery, string>(
            logger, Options.Create(new SlowRequestOptions { Threshold = Generous }));

        var act = () => behavior.Handle(new SampleQuery(), () => Task.FromException<string>(exception), CancellationToken.None);

        await act.Should().ThrowAsync<Exception>();
        return logger.Levels[^1];
    }

    [Test]
    public async Task ACommand_ShouldBeLoggedAtDebugOnEntry_AndAtInformationOnExit()
        => (await LevelsAsync(new SampleCommand(), () => Task.FromResult("done"), Generous))
            .Should().Equal(LogLevel.Debug, LogLevel.Information);

    [Test]
    public async Task AQuery_ShouldBeLoggedAtDebugOnly()
        => (await LevelsAsync(new SampleQuery(), () => Task.FromResult("read"), Generous))
            .Should().Equal(LogLevel.Debug, LogLevel.Debug);

    [Test]
    public async Task ARequestSlowerThanTheThreshold_ShouldBeAWarning()
        => (await LevelsAsync(new SampleQuery(), async () =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50));
                return "late";
            }, TimeSpan.FromMilliseconds(1)))
            .Should().Equal(LogLevel.Debug, LogLevel.Warning);

    [Test]
    public async Task ValidationRejection_ShouldBeAWarning()
        => (await LastLevelWhenTheHandlerThrowsAsync(new ValidationException([new ValidationFailure("Name", "Required")])))
            .Should().Be(LogLevel.Warning);

    [Test]
    public async Task DomainRejection_ShouldBeAWarning()
        => (await LastLevelWhenTheHandlerThrowsAsync(new DomainException("Sample.Conflict", "Conflict")))
            .Should().Be(LogLevel.Warning);

    [Test]
    public async Task AnyOtherFailure_ShouldBeAnError()
        => (await LastLevelWhenTheHandlerThrowsAsync(new InvalidOperationException("boom")))
            .Should().Be(LogLevel.Error);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Levels.Add(logLevel);
    }
}
