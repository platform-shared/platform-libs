using Platform.Shared.Kernel.Abstractions;
using StackExchange.Redis;

namespace Platform.Shared.Caching;

/// <summary>
/// A Redis that refuses or dropped the connection is temporarily unavailable, not a bug: a request that failed on
/// it (a BFF session read) is answered 503. A Redis timeout is a <see cref="TimeoutException"/>, which the web
/// layer recognises by itself.
/// </summary>
internal sealed class RedisTransientFailureClassifier : ITransientFailureClassifier
{
    public bool IsTransient(Exception exception) => exception is RedisConnectionException;
}
