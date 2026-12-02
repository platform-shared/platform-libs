using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace Platform.Shared.Caching;

/// <summary>
/// Readiness check of Redis: a PING over the shared connection answers. The wait honours the check's
/// cancellation, so the platform's per-check timeout bounds a Redis that does not answer.
/// </summary>
public sealed class RedisReadinessCheck(IConnectionMultiplexer redis) : IHealthCheck
{
    /// <summary>The name of the Redis readiness check in <c>/ready</c>.</summary>
    public const string Name = "redis";

    /// <inheritdoc/>
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await redis.GetDatabase().PingAsync().WaitAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
