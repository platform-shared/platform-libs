using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.StackExchangeRedis;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace Platform.Shared.Bff;

/// <summary>
/// The Data Protection key ring — the keys that protect a sign-in's state between <c>/login</c> and <c>/signin-oidc</c> —
/// in the shared Redis, under the BFF's own application name (<c>{application}:data-protection:keys</c>): a sign-in
/// started on one instance completes on another, and a restart loses none of it. The keys are stored unencrypted: whoever
/// reads that Redis holds the sessions' tokens beside them anyway.
/// </summary>
public static class KeyRing
{
    /// <summary>The Redis list holding an application's keys, one XML element each.</summary>
    public static string RedisKeyOf(BffApplication application) => $"{application.Name}:data-protection:keys";

    /// <summary>Keeps the key ring in Redis, on the platform's one Redis connection (<c>AddPlatformRedis</c>).</summary>
    internal static IServiceCollection AddKeyRingInRedis(this IServiceCollection services, BffApplication application)
    {
        services.AddDataProtection().SetApplicationName(application.Name);
        services.AddOptions<KeyManagementOptions>()
            .Configure<IConnectionMultiplexer>((options, redis) =>
            {
                options.XmlRepository = new RedisXmlRepository(() => redis.GetDatabase(), RedisKeyOf(application));

                // Unencrypted by choice, said here: left unset, the framework warns at every new key.
                options.XmlEncryptor = new NullXmlEncryptor();
            });

        return services;
    }
}
