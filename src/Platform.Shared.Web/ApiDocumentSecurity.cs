using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Platform.Shared.Web;

/// <summary>
/// Who may call an operation, in the API document: every way a caller proves itself is a security scheme of the document
/// — a bearer token wherever the process registers ASP.NET Core's <c>Bearer</c> scheme, and each
/// <see cref="PlatformApiSecurity"/> a package registers — and an operation that requires a caller, by the policy the
/// authorization middleware applies to it, asks for all of them together; one anyone may call asks for none. The
/// scheme's scopes stay unnamed: OpenAPI lists scopes only for OAuth's schemes, and an admin's route shows by its path and
/// its 403.
/// </summary>
internal static class ApiDocumentSecurity
{
    // ASP.NET Core's name of the JWT bearer scheme (JwtBearerDefaults.AuthenticationScheme).
    private const string BearerScheme = "Bearer";

    private static readonly OpenApiSecurityScheme BearerToken = new()
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "An access token of the platform's identity provider, in the Authorization header."
    };

    public static async Task RequireAsync(
        OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken _)
    {
        var services = context.ApplicationServices;
        if (await ApiDocumentResponses.PolicyOfAsync(services, context.Description.ActionDescriptor.EndpointMetadata) is null
            || await ProofsAsync(services) is not { Count: > 0 } proofs)
        {
            return;
        }

        var document = context.Document!;
        var requirement = new OpenApiSecurityRequirement();
        foreach (var proof in proofs)
        {
            if (document.Components?.SecuritySchemes?.ContainsKey(proof.Name) != true)
            {
                document.AddComponent(proof.Name, proof.Scheme);
            }

            requirement[new OpenApiSecuritySchemeReference(proof.Name, document)] = [];
        }

        operation.Security = [requirement];
    }

    private static async Task<List<PlatformApiSecurity>> ProofsAsync(IServiceProvider services)
    {
        var proofs = new List<PlatformApiSecurity>();
        if (services.GetService<IAuthenticationSchemeProvider>() is { } schemes
            && await schemes.GetSchemeAsync(BearerScheme) is not null)
        {
            proofs.Add(new PlatformApiSecurity(BearerScheme, BearerToken));
        }

        proofs.AddRange(services.GetServices<PlatformApiSecurity>());
        return proofs;
    }
}
