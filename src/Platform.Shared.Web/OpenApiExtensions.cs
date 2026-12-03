using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace Platform.Shared.Web;

/// <summary>The process's OpenAPI document: how it is made, and where it is published.</summary>
public static class OpenApiExtensions
{
    /// <summary>
    /// Where <see cref="MapPlatformOpenApi"/> publishes the process's document — the framework's place of the one document
    /// a process registers, <c>v1</c>; a backend-for-frontend reads its services' there.
    /// </summary>
    public const string DocumentPath = "/openapi/v1.json";

    /// <summary>
    /// Makes the process's OpenAPI document the platform's: its schemas named in one form (a type's name without the
    /// <c>Dto</c> suffix; two types of one name fail the document), an <c>EnumName&lt;T&gt;</c> referring to <c>T</c>'s schema, every error
    /// answer by the platform's problem (<see cref="PlatformProblemDetails"/>) — the route's own and those the platform
    /// gives any route by what it is (400, 401, 403, 413, 415, 429, 503); <see cref="MapPlatformOpenApi"/> publishes the
    /// document and the page that reads it. The process calls it inside its own
    /// <c>builder.Services.AddOpenApi(options =&gt; options.UsePlatformDocument())</c>: ASP.NET Core's generator of XML
    /// comments describes the document only from a call to <c>AddOpenApi</c> in the project it compiles, so a handler's and
    /// a record's comments reach the document only when the process makes that call itself — with the package
    /// <c>Microsoft.AspNetCore.OpenApi</c> referenced directly, which carries the generator, and the handlers internal or
    /// public: it reads no private method.
    /// </summary>
    /// <param name="options">The options of the process's own <c>AddOpenApi</c>.</param>
    /// <param name="title">The process's name for a reader (<c>Catalog service</c>) — the document's title.</param>
    /// <param name="description">What the process's API serves, in a sentence or two — the document's description.</param>
    /// <param name="tags">The process's own tags by name, each with what it holds; the platform describes its own
    /// (<see cref="PlatformApiTags"/>).</param>
    public static OpenApiOptions UsePlatformDocument(
        this OpenApiOptions options, string title, string description, IReadOnlyDictionary<string, string>? tags = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        var version = PlatformVersionInfo.FromAssembly(
            Assembly.GetEntryAssembly() ?? typeof(OpenApiExtensions).Assembly, title, string.Empty).Version;
        var descriptions = new Dictionary<string, string>(PlatformTags);
        foreach (var (name, holds) in tags ?? new Dictionary<string, string>())
        {
            descriptions[name] = holds;
        }

        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info ??= new OpenApiInfo();
            document.Info.Title = title;
            document.Info.Version = version;
            document.Info.Description = description;
            DescribeTags(document, descriptions);
            return Task.CompletedTask;
        });
        options.CreateSchemaReferenceId = new ApiDocumentNames().SchemaIdOf;
        options.AddSchemaTransformer(DescribeEnumName);
        options.AddSchemaTransformer(DescribeBytes);
        options.AddSchemaTransformer(DescribeNullableTypeAsync);
        options.AddOperationTransformer(ApiDocumentResponses.DescribeAsync);
        options.AddOperationTransformer(ApiDocumentNames.ReferToTheEnumAsync);
        options.AddOperationTransformer(ApiDocumentSecurity.RequireAsync);
        options.AddOperationTransformer((operation, _, _) =>
        {
            ApiDocumentLists.Describe(operation);
            return Task.CompletedTask;
        });
        options.AddDocumentTransformer((document, _, _) =>
        {
            ApiDocumentResponses.DropTheFrameworksProblem(document);
            DescribeNullableMembers(document);
            return Task.CompletedTask;
        });
        return options;
    }

    private static readonly Dictionary<string, string> PlatformTags = new()
    {
        [PlatformApiTags.Platform] = "The process's probes and its build — an orchestrator's and an operator's.",
        [PlatformApiTags.SignIn] =
            "A person's sign-in to the app and sign-out: the browser's navigations, each answered by a redirect."
    };

    // The framework lists a document's tags by name; each says what it holds.
    private static void DescribeTags(OpenApiDocument document, Dictionary<string, string> descriptions)
    {
        foreach (var tag in document.Tags ?? Enumerable.Empty<OpenApiTag>())
        {
            if (tag.Name is { } name && descriptions.TryGetValue(name, out var description))
            {
                tag.Description = description;
            }
        }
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

    // A body of bytes — a stream, a form's file — is a schema of the framework's own (Stream, IFormFile), which no comment
    // of the process describes.
    private static Task DescribeBytes(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (schema.Format == BinaryFormat && string.IsNullOrEmpty(schema.Description))
        {
            schema.Description = "Bytes of a file, of the media type the answer or the request names.";
        }

        return Task.CompletedTask;
    }

    // The format of a string of bytes, as the framework writes a stream's or a file's schema.
    private const string BinaryFormat = "binary";

    // A type the document meets only where it may be null — an enum of members that may be null — the framework builds
    // from Nullable<T>, whose comments it does not look up; its description is T's, which the framework's own schema of T
    // carries.
    private static async Task DescribeNullableTypeAsync(
        OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(schema.Description) && Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) is { } type)
        {
            schema.Description = (await context.GetOrCreateSchemaAsync(type, null, cancellationToken)).Description;
        }
    }

    // A member that may be null and is of another schema (a record, an enum) the framework writes as a choice of null and a
    // reference to that schema, the member's comment beside the reference inside the choice; a reader takes a member's
    // description from the member itself, as it does every other member's.
    private static void DescribeNullableMembers(OpenApiDocument document)
    {
        var members = (document.Components?.Schemas?.Values ?? Enumerable.Empty<IOpenApiSchema>())
            .SelectMany(schema => schema.Properties?.Values ?? Enumerable.Empty<IOpenApiSchema>())
            .OfType<OpenApiSchema>();
        foreach (var member in members)
        {
            if (string.IsNullOrEmpty(member.Description)
                && member.OneOf is { Count: 2 } choice
                && choice.Any(branch => branch.Type == JsonSchemaType.Null)
                && choice.OfType<OpenApiSchemaReference>().FirstOrDefault() is { Reference.Description: { Length: > 0 } said } reference)
            {
                member.Description = said;
                reference.Reference.Description = null;
            }
        }
    }

    /// <summary>
    /// Maps the OpenAPI document (<c>/openapi/v1.json</c>) and the page that reads it (Scalar, <c>/scalar/v1</c>) — where the deployment publishes them
    /// (<see cref="DiagnosticsOptions.ApiDocument"/>; off without it), whatever its environment's name. Both are anonymous,
    /// even where a default policy requires a user.
    /// </summary>
    public static WebApplication MapPlatformOpenApi(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<DiagnosticsOptions>>().Value.ApiDocument)
        {
            app.MapOpenApi().AllowAnonymous();

            // The page is served by the process itself and sends nothing outward: Scalar's telemetry is on by default, its
            // AI agent and MCP integration call its own service, its client button opens its hosted client.
            app.MapScalarApiReference(options => options.DisableTelemetry().DisableAgent().DisableMcp().HideClientButton())
                .AllowAnonymous();
        }

        return app;
    }
}
