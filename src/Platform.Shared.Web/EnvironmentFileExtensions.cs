using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Platform.Shared.Web;

/// <summary>
/// The environment of a deployment — its addresses, connection strings, secrets and keys — read from one JSON file the
/// deployment mounts into the container, as the service's last configuration layer: over <c>appsettings.json</c>, which
/// holds only the product's behaviour and is the same everywhere, and over environment variables. The file is shaped like
/// <c>appsettings.json</c> (<c>{ "ConnectionStrings": { "Default": "…" } }</c>).
/// </summary>
public static class EnvironmentFileExtensions
{
    /// <summary>Where a service's container finds its environment file.</summary>
    public const string DefaultPath = "/run/secrets/environment.json";

    /// <summary>
    /// Reads the environment file at <see cref="DefaultPath"/>. Call it first, right after the builder is created: a
    /// registration reads its settings when it is added.
    /// </summary>
    public static TBuilder UsePlatformEnvironmentFile<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
        => builder.UsePlatformEnvironmentFile(DefaultPath);

    /// <summary>
    /// Reads the environment file at <paramref name="path"/>, when it exists — whatever the environment's name: a
    /// deployment's environment is whatever its configuration holds, and one without the keys it needs stops at the first
    /// of them, named by its settings' check. It is read once: a changed value takes a restart, as a changed secret takes
    /// a new container. A file that is not valid JSON stops the start.
    /// </summary>
    public static TBuilder UsePlatformEnvironmentFile<TBuilder>(this TBuilder builder, string path)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Configuration.AddJsonFile(path, optional: true, reloadOnChange: false);
        return builder;
    }
}
