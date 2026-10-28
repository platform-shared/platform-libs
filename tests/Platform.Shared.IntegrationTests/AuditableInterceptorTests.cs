using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Persistence;
using Platform.Shared.Testing;

namespace Platform.Shared.IntegrationTests;

/// <summary>
/// Verifies <see cref="AuditableInterceptor"/> stamps audit fields on IAuditable entities
/// during SaveChanges, using the current user from <c>ICurrentUserProvider</c>.
/// </summary>
[TestFixture]
public sealed class AuditableInterceptorTests
{
    private static string Conn => IntegrationTestFixture.ConnectionString;

    [Test]
    public async Task Added_StampsCreatedAndUpdated()
    {
        await using var ctx = TestDb.Create(Conn, new AuditableInterceptor(new StubCurrentUser("admin-1")));

        var entity = new AuditableThing(Guid.CreateVersion7(), "x");
        ctx.Add(entity);
        await ctx.SaveChangesAsync();

        entity.CreatedAtUtc.Should().NotBe(default);
        entity.UpdatedAtUtc.Should().Be(entity.CreatedAtUtc);
        entity.CreatedBy.Should().Be("admin-1");
        entity.UpdatedBy.Should().Be("admin-1");
    }

    [Test]
    public async Task Modified_UpdatesUpdatedFieldsOnly()
    {
        TestLog.Arrange("an entity saved by user creator");
        var id = Guid.CreateVersion7();

        await using (var ctx = TestDb.Create(Conn, new AuditableInterceptor(new StubCurrentUser("creator"))))
        {
            ctx.Add(new AuditableThing(id, "original"));
            await ctx.SaveChangesAsync();
        }

        TestLog.Act("user editor renames it in a fresh context");
        await using (var ctx = TestDb.Create(Conn, new AuditableInterceptor(new StubCurrentUser("editor"))))
        {
            var entity = await ctx.AuditableThings.SingleAsync(x => x.Id == id);
            var createdAt = entity.CreatedAtUtc;

            entity.Rename("changed");
            await ctx.SaveChangesAsync();

            TestLog.Assert("only the updated fields change; created stays with creator");
            entity.CreatedBy.Should().Be("creator", "CreatedBy must not change on update");
            entity.CreatedAtUtc.Should().Be(createdAt);
            entity.UpdatedBy.Should().Be("editor");
            entity.UpdatedAtUtc.Should().BeOnOrAfter(createdAt);
        }
    }
}
