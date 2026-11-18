using Microsoft.Extensions.Configuration;

namespace Platform.Shared.Infrastructure.Persistence;

/// <summary>
/// The connection string of a service's own database, <c>ConnectionStrings:Default</c> — part of the deployment's
/// environment, never a committed default. Read by the registrations that need it, not by the service.
/// </summary>
internal static class PlatformConnectionString
{
    public const string Name = "Default";

    public const string Key = "ConnectionStrings:" + Name;

    /// <exception cref="InvalidOperationException">When the connection string is missing or empty.</exception>
    public static string Read(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(Name);
        return string.IsNullOrWhiteSpace(connectionString)
            ? throw new InvalidOperationException($"{Key} is required: the connection string of the service's database.")
            : connectionString;
    }
}
