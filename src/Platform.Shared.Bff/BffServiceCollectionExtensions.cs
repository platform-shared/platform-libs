using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using OpenIddict.Client;
using OpenIddict.Client.AspNetCore;
using Platform.Shared.Caching;
using Platform.Shared.Security;
using Platform.Shared.Web;

namespace Platform.Shared.Bff;

/// <summary>
/// A backend-for-frontend in three calls: <see cref="AddPlatformBff"/> registers its mechanics,
/// <see cref="UsePlatformBff"/> puts them in the pipeline, <see cref="BffEndpoints.MapPlatformBffSignIn"/> and
/// <see cref="MapPlatformBffProxy"/> map the sign-in and the proxy. The application adds what is its own: the routes it
/// proxies (an <c>IProxyConfigProvider</c>) and its endpoints.
/// </summary>
public static class BffServiceCollectionExtensions
{
    private const string AuthorizationCodeScopes = "openid profile offline_access";

    /// <summary>
    /// Registers the BFF's mechanics: the <c>Bff</c> and <c>Platform</c> settings checked at start; Redis (required — the
    /// sessions live there) with the session store and the Data Protection key ring; the token service; the session as
    /// the default authentication scheme and a session required everywhere — with the admin scope when
    /// <see cref="BffApplication.RequiresAdmin"/>; the OpenIddict client (Authorization Code + PKCE, the refresh grant);
    /// the reverse proxy with the session's token attached to every request; the API document naming, beside the BFF's
    /// own routes, every operation the proxy carries by the path the app calls it. Returns the proxy's builder.
    /// </summary>
    public static IReverseProxyBuilder AddPlatformBff(
        this IServiceCollection services,
        IConfiguration configuration,
        BffApplication application)
    {
        services.AddSingleton(application);

        services.AddOptions<BffOptions>()
            .Bind(configuration.GetSection(BffOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<BffOptions>, BffOptionsValidator>();
        services.AddOptions<PlatformReleaseOptions>()
            .Bind(configuration.GetSection(PlatformReleaseOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.Version),
                $"{PlatformReleaseOptions.SectionName}:{nameof(PlatformReleaseOptions.Version)} is required.")
            .ValidateOnStart();

        // The sessions are what the BFF cannot do without: a Redis it cannot reach makes it unready.
        services.AddPlatformRedis(configuration);
        services.AddScoped<ISessionStore, RedisSessionStore>();
        services.AddScoped<BffAccountSessions>();
        services.AddKeyRingInRedis(application);

        // The clock a session's token is judged by (a test registers its own first); the token service is scoped, as the
        // OpenIddict client service it uses.
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<SessionRefreshes>();
        services.AddScoped<TokenService>();
        services.AddScoped<ITokenService>(provider => provider.GetRequiredService<TokenService>());

        AddSessionAccess(services, application);
        AddIdentityProviderClient(services, application);

        // The API document says what the app calls: beside the BFF's own routes, the operations its proxy carries, read
        // from the services' documents whenever its own is — after the platform's transformers, whatever the order of the
        // registrations.
        services.AddHttpClient(BffApiDocument.ClientName, client => client.Timeout = BffApiDocument.ReadTimeout);
        services.PostConfigureAll<OpenApiOptions>(options => options.AddDocumentTransformer<BffApiDocument>());

        return services.AddReverseProxy()
            .AddTransforms(context => context.RequestTransforms.Add(new TokenPropagationTransform()));
    }

    /// <summary>
    /// The BFF's pipeline, after the platform's error middleware: authentication by the session, authorization, then the
    /// CSRF header on <c>/api</c> — after authorization, so an anonymous request gets its 401 first.
    /// </summary>
    public static IApplicationBuilder UsePlatformBff(this IApplicationBuilder app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<CsrfHeaderMiddleware>();
        return app;
    }

    /// <summary>
    /// Maps the reverse proxy: its first step obtains the session's access token (<see cref="SessionAccessTokenMiddleware"/>),
    /// the transform attaches it.
    /// </summary>
    public static ReverseProxyConventionBuilder MapPlatformBffProxy(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapReverseProxy(proxy =>
        {
            proxy.UseMiddleware<SessionAccessTokenMiddleware>();
            proxy.UseSessionAffinity();
            proxy.UseLoadBalancing();
            proxy.UsePassiveHealthChecks();
        });

    /// <summary>
    /// The session is the default scheme, and the default and fallback policies require one — the proxy routes, the hub
    /// and the BFF's own endpoints; an exception declares <c>.AllowAnonymous()</c>. With <see cref="BffApplication.RequiresAdmin"/>
    /// the policy adds the platform's admin requirement: no session → 401, a session without the admin scope → 403.
    /// </summary>
    private static void AddSessionAccess(IServiceCollection services, BffApplication application)
    {
        services.AddAuthentication(BffSessionAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, BffSessionAuthenticationHandler>(
                BffSessionAuthenticationHandler.SchemeName, configureOptions: null);

        // The platform's admin requirement and its handler; the fallback it sets is replaced below.
        services.AddPlatformAuthorization();

        // What the API document asks of a caller: the session's cookie, and on /api the CSRF header.
        services.AddSingleton(new PlatformApiSecurity(BffSessionAuthenticationHandler.SchemeName, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie,
            Name = application.SessionCookieName,
            Description = "The session's cookie, set by the sign-in; the browser sends it by itself."
        }));
        services.AddSingleton(new PlatformApiSecurity(CsrfHeaderMiddleware.HeaderName, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = CsrfHeaderMiddleware.HeaderName,
            Description = $"`{CsrfHeaderMiddleware.HeaderName}: 1` on every request to /api — a page of another site cannot send it."
        }));

        var policy = new AuthorizationPolicyBuilder(BffSessionAuthenticationHandler.SchemeName).RequireAuthenticatedUser();
        if (application.RequiresAdmin)
        {
            policy.AddRequirements(new PlatformAdminRequirement());
        }

        var sessionPolicy = policy.Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(sessionPolicy)
            .SetFallbackPolicy(sessionPolicy);
    }

    /// <summary>The OpenIddict client: Authorization Code + PKCE and the refresh grant against the identity provider.</summary>
    private static void AddIdentityProviderClient(IServiceCollection services, BffApplication application)
    {
        services.AddOpenIddict()
            .AddClient(options =>
            {
                // The refresh grant is what the silent refresh of the session's access token uses.
                options.AllowAuthorizationCodeFlow()
                       .AllowRefreshTokenFlow();

                // A client-only BFF keeps no tokens of its own: its state tokens are protected by Data Protection.
                options.DisableTokenStorage();

                // The client does not start without an encryption and a signing key, but with Data Protection they
                // protect nothing: keys in memory, new at each start — no certificate to create, store or rotate.
                options.AddEphemeralEncryptionKey()
                       .AddEphemeralSigningKey();

                // The sign-in's and the sign-out's returns are the BFF's own endpoints; an error the provider answers
                // with reaches them too, so a refused sign-in leads to the app instead of a bare error page.
                options.UseAspNetCore()
                       .EnableRedirectionEndpointPassthrough()
                       .EnablePostLogoutRedirectionEndpointPassthrough()
                       .EnableErrorPassthrough();

                options.UseSystemNetHttp();
                options.UseDataProtection();
            });

        // Read from the checked settings when the options are built, as the platform's own registrations do.
        services.AddOptions<OpenIddictClientOptions>()
            .Configure<IOptions<BffOptions>>((client, settings) =>
            {
                var registration = new OpenIddictClientRegistration
                {
                    Issuer = new Uri(settings.Value.Authority, UriKind.Absolute),
                    ClientId = settings.Value.ClientId,
                    ClientSecret = settings.Value.ClientSecret,
                    RedirectUri = new Uri(settings.Value.RedirectUri, UriKind.Absolute),
                    PostLogoutRedirectUri = new Uri(settings.Value.PostLogoutRedirectUri, UriKind.Absolute)
                };
                foreach (var scope in AuthorizationCodeScopes.Split(' '))
                {
                    registration.Scopes.Add(scope);
                }

                if (application.RequiresAdmin)
                {
                    registration.Scopes.Add(PlatformAdminRequirement.RequiredScope);
                }

                client.Registrations.Add(registration);
            });

        // The BFF's own public address decides whether its sign-in runs over https. An https address keeps OpenIddict's
        // https requirement and its Secure correlation cookie; a local address over plain http (a local stack) lifts both
        // — a browser never sends a Secure cookie back over http, so the state check on /signin-oidc would fail (ID2129).
        services.AddOptions<OpenIddictClientAspNetCoreOptions>()
            .Configure<IOptions<BffOptions>>((aspNetCore, settings) =>
            {
                // The correlation cookie only has to come back with the identity provider's redirect, a top-level GET (the
                // code arrives in the query): Lax is enough. OpenIddict's default, None, is for a form_post return, and a
                // browser drops a SameSite=None cookie that is not Secure — every sign-in over plain http would fail.
                aspNetCore.CookieBuilder.SameSite = SameSiteMode.Lax;

                if (!settings.Value.IsPublicAddressHttps)
                {
                    aspNetCore.DisableTransportSecurityRequirement = true;
                    aspNetCore.CookieBuilder.SecurePolicy = CookieSecurePolicy.None;
                }
            });
    }
}
