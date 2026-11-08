using System.Collections.Concurrent;
using System.Reflection;
using FluentValidation;
using FluentValidation.Results;
using FluentValidation.Validators;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace Platform.Shared.Web;

/// <summary>
/// An enum in a query takes its values exactly as the responses spell them, on every endpoint of every service. No enum
/// of a service is known here: the names come from the type of the endpoint's own parameter, which stays an enum, so
/// the OpenAPI document keeps its values. The framework's binding alone would also take a number, and would refuse
/// another spelling without naming the parameter; this runs before it, so every wrong value is the same 400 under the
/// parameter's name. An endpoint that is not a route handler (a proxy, a health check) has no such parameters.
/// </summary>
internal static class EnumQueryGuard
{
    private static readonly ConcurrentDictionary<MethodInfo, EnumParameter[]> Parameters = new();

    public static Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<MethodInfo>() is { } handler)
        {
            foreach (var parameter in Parameters.GetOrAdd(handler, EnumParametersOf))
            {
                if (context.Request.Query[parameter.Name].Any(value => !parameter.Names.Contains(value ?? string.Empty)))
                {
                    throw new ValidationException(
                    [
                        new ValidationFailure(parameter.Name, $"'{parameter.Name}' must be one of the values the responses use.")
                        {
                            ErrorCode = nameof(EnumValidator<object, object>)
                        }
                    ]);
                }
            }
        }

        return next(context);
    }

    private static EnumParameter[] EnumParametersOf(MethodInfo handler)
        => [.. handler.GetParameters()
            .Select(parameter => (Parameter: parameter, Type: Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType))
            .Where(candidate => candidate.Type.IsEnum && ComesFromTheQuery(candidate.Parameter))
            .Select(candidate => new EnumParameter(
                candidate.Parameter.GetCustomAttributes().OfType<IFromQueryMetadata>().FirstOrDefault()?.Name ?? candidate.Parameter.Name!,
                [.. Enum.GetNames(candidate.Type)]))];

    private static bool ComesFromTheQuery(ParameterInfo parameter)
        => !parameter.GetCustomAttributes().Any(attribute =>
            attribute is IFromBodyMetadata or IFromHeaderMetadata or IFromRouteMetadata or IFromFormMetadata or IFromServiceMetadata);

    private sealed record EnumParameter(string Name, HashSet<string> Names);
}
