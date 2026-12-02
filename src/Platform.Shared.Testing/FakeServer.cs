using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Platform.Shared.Testing;

/// <summary>
/// A test's stand-in for a server — an identity provider, the services behind a proxy — on a real, free port of the
/// loopback, logging nothing of its own. A subclass maps its routes; <see cref="StartAsync{TServer}"/> builds its app,
/// maps them, starts it and reads its address.
/// </summary>
public abstract class FakeServer : IAsyncDisposable
{
    /// <summary>A server on <paramref name="app"/>, which <see cref="StartAsync{TServer}"/> builds and hands over.</summary>
    protected FakeServer(WebApplication app) => App = app;

    /// <summary>The server's base address, e.g. <c>http://127.0.0.1:51234/</c>.</summary>
    public Uri BaseAddress { get; private set; } = null!;

    /// <summary>The server's app — not started yet when <see cref="MapEndpoints"/> maps the routes on it.</summary>
    protected WebApplication App { get; }

    /// <summary>Stops the server and releases what it holds (<see cref="DisposeAsyncCore"/>).</summary>
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore();
        GC.SuppressFinalize(this);
    }

    /// <summary>A server <paramref name="create"/> makes of its app, its routes mapped, started on a free port.</summary>
    protected static async Task<TServer> StartAsync<TServer>(Func<WebApplication, TServer> create)
        where TServer : FakeServer
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var server = create(builder.Build());
        server.MapEndpoints();
        await server.App.StartAsync();
        var address = server.App.Services.GetRequiredService<IServer>().Features
            .GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();
        server.BaseAddress = new Uri(address + "/");
        return server;
    }

    /// <summary>Maps the server's routes on <see cref="App"/>; a route may read <see cref="BaseAddress"/> when it answers.</summary>
    protected abstract void MapEndpoints();

    /// <summary>Stops the app; a subclass that holds more releases it too.</summary>
    protected virtual async ValueTask DisposeAsyncCore() => await App.DisposeAsync();
}
