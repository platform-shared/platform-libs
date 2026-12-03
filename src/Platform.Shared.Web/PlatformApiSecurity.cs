using Microsoft.OpenApi;

namespace Platform.Shared.Web;

/// <summary>
/// A way a caller proves who it is, as a process's API document declares it: a package that brings a way of its own
/// (a backend-for-frontend's session cookie and its CSRF header) registers one per proof as a singleton, and every
/// operation that requires a caller asks for all of them together. A bearer token needs none: the document declares it
/// wherever the process registers ASP.NET Core's <c>Bearer</c> scheme.
/// </summary>
/// <param name="Name">The scheme's name among the document's components.</param>
/// <param name="Scheme">The scheme as the document describes it.</param>
public sealed record PlatformApiSecurity(string Name, OpenApiSecurityScheme Scheme);
