using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Infrastructure.Housekeeping;

/// <summary>Registration of a service's housekeeping job (<see cref="HousekeepingService"/>).</summary>
public static class HousekeepingExtensions
{
    /// <summary>The longest period a <see cref="PeriodicTimer"/> takes (about 49.7 days), in whole days.</summary>
    private static readonly TimeSpan MaxPeriod = TimeSpan.FromDays(49);

    /// <summary>
    /// Registers the service's one housekeeping job on <typeparamref name="TContext"/>'s database (its advisory lock keeps
    /// one pass at a time across the instances). A pass runs at start and every <c>Housekeeping:Period</c> (a
    /// <see cref="TimeSpan"/>, default one day). Add its tasks with <see cref="HousekeepingBuilder.AddTask{TTask}"/> — they
    /// run in that order. Call once per service; a period that is not positive or longer than 49 days stops the start.
    /// </summary>
    public static HousekeepingBuilder AddPlatformHousekeeping<TContext>(
        this IServiceCollection services, IConfiguration configuration)
        where TContext : DbContext
    {
        var period = configuration.GetSection("Housekeeping").GetValue("Period", TimeSpan.FromDays(1));
        if (period <= TimeSpan.Zero || period > MaxPeriod)
        {
            throw new InvalidOperationException(
                $"Housekeeping:Period must be positive and at most {MaxPeriod.TotalDays} days; it is {period}.");
        }

        var settings = new HousekeepingSettings(
            period,
            provider => provider.GetRequiredService<TContext>().Database.GetConnectionString()
                ?? throw new InvalidOperationException($"{typeof(TContext).Name} has no connection string for the housekeeping lock."));

        services.AddSingleton(provider => new HousekeepingService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            settings,
            provider.GetRequiredService<ILogger<HousekeepingService>>()));
        services.AddHostedService(provider => provider.GetRequiredService<HousekeepingService>());

        return new HousekeepingBuilder(services, settings);
    }
}

/// <summary>Adds the tasks of a service's housekeeping pass, in the order they run.</summary>
public sealed class HousekeepingBuilder
{
    private readonly IServiceCollection _services;
    private readonly HousekeepingSettings _settings;

    internal HousekeepingBuilder(IServiceCollection services, HousekeepingSettings settings)
    {
        _services = services;
        _settings = settings;
    }

    /// <summary>Adds a task: it runs after the ones added before it, resolved in a scope of its own on every pass.</summary>
    public HousekeepingBuilder AddTask<TTask>()
        where TTask : class, IHousekeepingTask
    {
        _services.AddScoped<TTask>();
        _settings.Tasks.Add(typeof(TTask));
        return this;
    }
}

/// <summary>What a service's housekeeping job runs, how often, and where its lock is taken.</summary>
internal sealed class HousekeepingSettings(TimeSpan period, Func<IServiceProvider, string> connectionString)
{
    public TimeSpan Period { get; } = period;

    /// <summary>The service's database — the one whose advisory lock keeps a pass to one instance.</summary>
    public Func<IServiceProvider, string> ConnectionString { get; } = connectionString;

    /// <summary>The task types, in the order they run.</summary>
    public List<Type> Tasks { get; } = [];
}
