using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;

namespace Platform.Shared.Web;

/// <summary>
/// OpenAPI / Swagger setup. Swagger UI is enabled only in Development environment.
/// </summary>
public static class OpenApiExtensions
{
    /// <summary>
    /// Adds the generation of the process's OpenAPI document (ASP.NET Core's own), an <c>EnumName&lt;T&gt;</c> described by
    /// its names; <see cref="UsePlatformSwagger"/> maps the document and the UI that reads it.
    /// </summary>
    public static IServiceCollection AddPlatformOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options => options.AddSchemaTransformer(DescribeEnumName));
        return services;
    }

    // An EnumName<T> travels as one of T's names; left alone, the document would describe the struct.
    private static Task DescribeEnumName(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(EnumName<>))
        {
            schema.Type = JsonSchemaType.String;
            schema.Properties?.Clear();
            schema.Enum = [.. Enum.GetNames(type.GetGenericArguments()[0]).Select(name => (JsonNode)name)];
        }

        return Task.CompletedTask;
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
