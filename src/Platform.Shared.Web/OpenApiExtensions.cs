using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Platform.Shared.Web;

/// <summary>
/// OpenAPI / Swagger setup. Swagger UI is enabled only in Development environment.
/// </summary>
public static class OpenApiExtensions
{
    /// <summary>
    /// Adds OpenAPI/Swagger services.
    /// </summary>
    public static IServiceCollection AddPlatformOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi();
        return services;
    }

    /// <summary>
    /// Maps the OpenAPI document and Swagger UI — only in Development environment. The document is anonymous,
    /// like the UI that reads it, even where a default policy requires a user.
    /// </summary>
    public static WebApplication UsePlatformSwagger(this WebApplication app)
    {
        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi().AllowAnonymous();
            app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "API v1"));
        }
        return app;
    }
}
