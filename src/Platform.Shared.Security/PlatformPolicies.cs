namespace Platform.Shared.Security;

/// <summary>
/// The names of the authorization policies the platform registers (<see cref="JwtConfigurationExtensions.AddPlatformAuthorization"/>),
/// for <c>RequireAuthorization(...)</c> — never a string literal at the call site.
/// </summary>
public static class PlatformPolicies
{
    /// <summary>An admin call: the token carries the <see cref="PlatformAdminRequirement.RequiredScope"/> scope.</summary>
    public const string Admin = "platform.admin";
}
