using System.Security.Claims;
using FluentAssertions;
using NUnit.Framework;

namespace Platform.Shared.Tests.Kernel.Abstractions;

/// <summary>
/// A caller's account id is its token's subject under either of its names — <c>sub</c> as the token has it, or the name a
/// handler that maps inbound claims gives it; without one there is none.
/// </summary>
[TestFixture]
public sealed class TokenSubjectTests
{
    private const string AccountId = "0192f4a0-7c1e-7d3a-9b5e-3f2a1c0d4e5f";

    [Test]
    public void ASubjectAsTheTokenNamesIt_ShouldBeRead() =>
        TokenSubject.Of(Principal(new Claim(TokenSubject.ClaimType, AccountId))).Should().Be(AccountId);

    [Test]
    public void ASubjectAMappingHandlerRenamed_ShouldBeRead() =>
        TokenSubject.Of(Principal(new Claim(ClaimTypes.NameIdentifier, AccountId))).Should().Be(AccountId);

    [Test]
    public void APrincipalWithoutASubject_OrNone_ShouldHaveNone()
    {
        TokenSubject.Of(Principal(new Claim("name", "someone"))).Should().BeNull();
        TokenSubject.Of(null).Should().BeNull();
    }

    private static ClaimsPrincipal Principal(Claim claim) => new(new ClaimsIdentity([claim], "test"));
}
