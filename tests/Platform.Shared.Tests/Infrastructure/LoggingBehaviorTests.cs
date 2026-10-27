using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Behaviors;
using Platform.Shared.Kernel.Primitives;

namespace Platform.Shared.Tests.Infrastructure;

/// <summary>
/// Verifies <see cref="LoggingBehavior{TRequest, TResponse}"/> tells an expected rejection (invalid input,
/// a broken domain rule — the caller gets a 4xx) from a fault: the first is a Warning, only the second an
/// Error, so error alerts in Seq mean something went wrong on the server.
/// </summary>
[TestFixture]
public class LoggingBehaviorTests
{
    public sealed record SampleQuery;

    private static async Task<LogLevel> LastLevelWhenTheHandlerThrowsAsync(Exception exception)
    {
        var logger = new CapturingLogger<LoggingBehavior<SampleQuery, string>>();
        var behavior = new LoggingBehavior<SampleQuery, string>(logger);

        var act = () => behavior.Handle(new SampleQuery(), () => Task.FromException<string>(exception), CancellationToken.None);

        await act.Should().ThrowAsync<Exception>();
        return logger.Levels[^1];
    }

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
