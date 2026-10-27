using FluentValidation;
using FluentValidation.Results;
using MediatR;

namespace Platform.Shared.Infrastructure.Behaviors;

/// <summary>
/// Input-validation pipeline behavior: runs every FluentValidation validator registered for the request
/// and throws ONE <see cref="ValidationException"/> carrying all their failures — before the handler and
/// before any persistence. The web layer turns it into a 400 problem whose <c>errors</c> name each field
/// (camelCase path, stable code, params). A request with no validator passes straight through.
/// </summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        var failures = new List<ValidationFailure>();

        // One validator after another, each with its own context: a ValidationContext accumulates the
        // failures of every validator run against it, so sharing one (let alone concurrently) would repeat
        // the first validator's failures in the second one's result.
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(request, ct);
            failures.AddRange(result.Errors);
        }

        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }

        return await next();
    }
}
