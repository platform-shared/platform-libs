using FluentAssertions;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Platform.Shared.Infrastructure;
using Platform.Shared.Infrastructure.Behaviors;

namespace Platform.Shared.Tests.Infrastructure;

/// <summary>
/// Verifies the shared <see cref="ValidationBehavior{TRequest, TResponse}"/>: every validator of the request
/// runs, their failures surface once in a single <see cref="ValidationException"/> before the handler, and
/// <c>AddPlatformBehaviors</c> places validation right after logging, ahead of cache invalidation and
/// persistence.
/// </summary>
[TestFixture]
public class ValidationBehaviorTests
{
    public sealed record SampleCommand(string Name, int Count);

    private sealed class NameValidator : AbstractValidator<SampleCommand>
    {
        public NameValidator() => RuleFor(c => c.Name).NotEmpty();
    }

    private sealed class CountValidator : AbstractValidator<SampleCommand>
    {
        public CountValidator() => RuleFor(c => c.Count).GreaterThan(0);
    }

    private static async Task<(bool HandlerCalled, ValidationException? Rejection)> RunAsync(
        SampleCommand command, params IValidator<SampleCommand>[] validators)
    {
        var behavior = new ValidationBehavior<SampleCommand, string>(validators);
        var handlerCalled = false;
        try
        {
            await behavior.Handle(command, () =>
            {
                handlerCalled = true;
                return Task.FromResult("handled");
            }, CancellationToken.None);
            return (handlerCalled, null);
        }
        catch (ValidationException ex)
        {
            return (handlerCalled, ex);
        }
    }

    [Test]
    public async Task NoValidators_ShouldCallTheHandler()
    {
        var (handlerCalled, rejection) = await RunAsync(new SampleCommand("", 0));

        handlerCalled.Should().BeTrue();
        rejection.Should().BeNull();
    }

    [Test]
    public async Task ValidRequest_ShouldCallTheHandler()
    {
        var (handlerCalled, rejection) = await RunAsync(new SampleCommand("ok", 1), new NameValidator(), new CountValidator());

        handlerCalled.Should().BeTrue();
        rejection.Should().BeNull();
    }

    [Test]
    public async Task EveryValidatorsFailures_ShouldBeThrownOnce_BeforeTheHandler()
    {
        var (handlerCalled, rejection) = await RunAsync(new SampleCommand("", 0), new NameValidator(), new CountValidator());

        handlerCalled.Should().BeFalse("an invalid request never reaches the handler");
        rejection!.Errors.Select(e => e.PropertyName).Should().Equal(["Name", "Count"],
            "each validator contributes its own failures, none repeated");
    }

    [Test]
    public void AddPlatformBehaviors_ShouldValidateRightAfterLogging_AndFlushTheCacheAfterTheCommit_Always()
    {
        var pipeline = new ServiceCollection()
            .AddPlatformBehaviors()
            .Where(d => d.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(d => d.ImplementationType)
            .ToList();

        pipeline.Should().Equal(
            typeof(LoggingBehavior<,>),
            typeof(ValidationBehavior<,>),
            typeof(CacheInvalidationBehavior<,>),
            typeof(SaveChangesBehavior<,>));
    }
}
