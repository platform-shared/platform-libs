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
/// Information and of a query at Debug; a request slower than the threshold as a Warning; a refusal through the
/// <see cref="Result"/> a request returns as a Warning naming its codes; and a request that throws with a Debug line
/// only — its host (the HTTP error handler, the bus, the scheduler) writes the failure once, a rejection as a Warning
/// and a fault as an Error with its stack.
/// </summary>
[TestFixture]
public class LoggingBehaviorTests
{
    public sealed record SampleQuery;

    public sealed record SampleCommand : ICommand<string>;

    public sealed record SampleRefusableCommand : ICommand<Result>;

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

    private static async Task<IReadOnlyList<LogLevel>> LevelsWhenTheHandlerThrowsAsync(Exception exception)
    {
        var logger = new CapturingLogger<LoggingBehavior<SampleQuery, string>>();
        var behavior = new LoggingBehavior<SampleQuery, string>(
            logger, Options.Create(new SlowRequestOptions { Threshold = Generous }));

        var act = () => behavior.Handle(new SampleQuery(), () => Task.FromException<string>(exception), CancellationToken.None);

        await act.Should().ThrowAsync<Exception>();
        return logger.Levels;
    }

    private static IEnumerable<Exception> Failures() =>
    [
        new ValidationException([new ValidationFailure("Name", "Required")]),
        new DomainException("Sample.Conflict", "Conflict"),
        new InvalidOperationException("boom")
    ];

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

    [TestCaseSource(nameof(Failures))]
    public async Task AThrowingHandler_ShouldEndWithADebugLineOnly_AsItsHostWritesTheFailure(Exception failure)
        => (await LevelsWhenTheHandlerThrowsAsync(failure)).Should().Equal(LogLevel.Debug, LogLevel.Debug);

    [Test]
    public async Task ACommandRefusedThroughItsResult_ShouldBeAWarning_NamingItsCode()
    {
        var logger = new CapturingLogger<LoggingBehavior<SampleRefusableCommand, Result>>();
        var behavior = new LoggingBehavior<SampleRefusableCommand, Result>(
            logger, Options.Create(new SlowRequestOptions { Threshold = Generous }));
        var refusal = Result.Failure(new Error("Sample.NotYours", "Not yours", null, DomainErrorKind.Forbidden));

        await behavior.Handle(new SampleRefusableCommand(), () => Task.FromResult(refusal), CancellationToken.None);

        logger.Levels.Should().Equal(LogLevel.Debug, LogLevel.Warning);
        logger.Messages[^1].Should().Contain("Sample.NotYours");
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogLevel> Levels { get; } = [];

        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            Messages.Add(formatter(state, exception));
        }
    }
}
