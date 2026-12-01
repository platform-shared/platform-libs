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
    /// Adds the generation of the process's OpenAPI document (ASP.NET Core's own): an <c>EnumName&lt;T&gt;</c> described by
    /// its names, every error answer by the platform's problem (<see cref="PlatformProblemDetails"/>) — the route's own and
    /// those the platform gives any route by what it is (400, 401, 403, 413, 415, 429, 503); <see cref="UsePlatformSwagger"/>
    /// maps the document and the UI that reads it.
    /// </summary>
    public static IServiceCollection AddPlatformOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.AddSchemaTransformer(DescribeEnumName);
            options.AddOperationTransformer(ApiDocumentResponses.DescribeAsync);
            options.AddDocumentTransformer((document, _, _) =>
            {
                ApiDocumentResponses.DropTheFrameworksProblem(document);
                return Task.CompletedTask;
            });
        });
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
