using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Platform.Shared.Messaging;

/// <summary>
/// Applies <see cref="ConsumerRetryOptions"/> to every receive endpoint the bus configures — the one place
/// consumer retries are set up, shared by both bus entry points, so no consumer can be left without them.
/// </summary>
internal static class ConsumerRetry
{
    public static void Register(IServiceCollection services, IBusRegistrationConfigurator bus)
    {
        services.AddOptions<ConsumerRetryOptions>()
            .BindConfiguration(ConsumerRetryOptions.SectionName)
            .Validate(
                options => options.EffectiveIntervals.All(i => i >= TimeSpan.Zero && i <= ConsumerRetryOptions.MaxInterval),
                $"Every {ConsumerRetryOptions.SectionName}:Intervals entry must be between 0 and {ConsumerRetryOptions.MaxInterval}.")
            .ValidateOnStart();

        bus.AddConfigureEndpointsCallback((context, _, endpoint) =>
        {
            var options = context.GetRequiredService<IOptions<ConsumerRetryOptions>>().Value;
            if (!options.Enabled)
            {
                return;
            }

            // One explicit ladder: MassTransit keeps only the last policy set on a retry configurator, so
            // "immediate, then interval" calls would not add up.
            endpoint.UseMessageRetry(retry =>
            {
                retry.Intervals([.. options.EffectiveIntervals]);
                retry.Ignore<DomainException>();
            });
        });
    }
}
