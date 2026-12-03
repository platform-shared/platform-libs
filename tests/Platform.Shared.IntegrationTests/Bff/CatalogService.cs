using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Shared.Kernel.Primitives;
using Platform.Shared.Security;
using Platform.Shared.Web;

namespace Platform.Shared.IntegrationTests.Bff;

/// <summary>
/// A service a BFF proxies, its API described as a service describes its own: an item and its picture for anyone signed
/// in by a bearer token, an admin's withdrawal of an item — its document published, as a deployment publishes it.
/// </summary>
internal static class CatalogService
{
    public const string Tag = "Catalog";
    public const string TagHolds = "The catalog's items, each with its picture.";
    public const string AdminTag = "Catalog admin";
    public const string NotFound = "Catalog.NotFound";

    /// <summary>Starts the service; with <paramref name="pathBase"/>, under that path alone, as behind a gateway that routes by it.</summary>
    public static async Task<WebApplication> StartAsync(string? pathBase = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{DiagnosticsOptions.SectionName}:{nameof(DiagnosticsOptions.ApiDocument)}"] = "true"
        });
        builder.Services.AddPlatformJson();
        builder.Services.AddPlatformWeb();
        builder.Services.AddOpenApi(options => options.UsePlatformDocument(
            "Catalog service", "The catalog's items and their pictures.",
            new Dictionary<string, string> { [Tag] = TagHolds, [AdminTag] = "What an admin does to the catalog." }));
        builder.Services.AddAuthentication(NoCredentials.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, NoCredentials>(NoCredentials.SchemeName, null);
        builder.Services.AddPlatformAuthorization();

        var service = builder.Build();
        if (pathBase is not null)
        {
            service.UsePathBase(pathBase);
            service.Use((http, next) =>
            {
                if (http.Request.PathBase.HasValue)
                {
                    return next(http);
                }

                http.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            });
        }

        service.UsePlatformWeb();
        service.MapPlatformOpenApi();
        service.UseAuthentication();
        service.UseAuthorization();

        var items = service.MapGroup("/catalog/items").WithTags(Tag);
        items.MapGet("/{id:guid}", CatalogEndpoints.GetCatalogItem)
            .WithName(nameof(CatalogEndpoints.GetCatalogItem))
            .ProducesError(StatusCodes.Status404NotFound, NotFound);
        items.MapGet("/{id:guid}/picture", CatalogEndpoints.GetCatalogItemPicture)
            .WithName(nameof(CatalogEndpoints.GetCatalogItemPicture))
            .Produces<Stream>(StatusCodes.Status200OK, "image/webp");
        service.MapPost("/admin/catalog/items/{id:guid}/withdraw", CatalogEndpoints.WithdrawCatalogItem)
            .WithName(nameof(CatalogEndpoints.WithdrawCatalogItem))
            .WithTags(AdminTag)
            .RequireAuthorization(policy => policy.RequireClaim("scope", "catalog.admin"));

        await service.StartAsync();
        return service;
    }

    /// <summary>A scheme of the name a bearer token's has, which never finds credentials.</summary>
    private sealed class NoCredentials(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Bearer";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
    }
}

/// <summary>An item of the catalog.</summary>
/// <param name="Id">The item's id.</param>
/// <param name="Name">What the catalog calls it.</param>
internal sealed record CatalogItem(Guid Id, string Name);

/// <summary>An item taken out of the catalog by an admin.</summary>
/// <param name="Id">The item's id.</param>
/// <param name="WithdrawnAtUtc">When it was taken out.</param>
internal sealed record WithdrawnItem(Guid Id, DateTimeOffset WithdrawnAtUtc);

/// <summary>The catalog's routes.</summary>
internal static class CatalogEndpoints
{
    /// <summary>Read one item of the catalog</summary>
    /// <param name="id">The id of the item to read.</param>
    internal static Results<Ok<CatalogItem>, ProblemHttpResult> GetCatalogItem(Guid id, HttpContext http) =>
        Result<CatalogItem>.Success(new CatalogItem(id, "sample")).ToResponse(http);

    /// <summary>Read the picture of an item</summary>
    /// <param name="id">The id of the item whose picture to read.</param>
    internal static FileContentHttpResult GetCatalogItemPicture(Guid id) =>
        TypedResults.Bytes(id.ToByteArray(), "image/webp");

    /// <summary>Take an item out of the catalog</summary>
    /// <param name="id">The id of the item to take out.</param>
    internal static Ok<WithdrawnItem> WithdrawCatalogItem(Guid id) => TypedResults.Ok(new WithdrawnItem(id, DateTimeOffset.UnixEpoch));
}
