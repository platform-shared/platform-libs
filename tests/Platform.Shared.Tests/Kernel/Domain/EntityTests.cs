using FluentAssertions;
using NUnit.Framework;

namespace Platform.Shared.Tests.Kernel.Domain;

[TestFixture]
public class EntityTests
{
    private sealed record TestId(Guid Value);

    private sealed class TestEntity : Entity<TestId>
    {
        public TestEntity(TestId id) : base(id) { }
    }

    [Test]
    public void Entities_with_same_id_should_be_equal()
    {
        var id = new TestId(GuidV7.NewGuid());
        var a = new TestEntity(id);
        var b = new TestEntity(id);

        a.Should().Be(b);
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Test]
    public void Entities_with_different_ids_should_not_be_equal()
    {
        var a = new TestEntity(new TestId(GuidV7.NewGuid()));
        var b = new TestEntity(new TestId(GuidV7.NewGuid()));

        a.Should().NotBe(b);
    }

    [Test]
    public void Entity_should_not_equal_null()
    {
        var entity = new TestEntity(new TestId(GuidV7.NewGuid()));
        entity.Equals(null).Should().BeFalse();
    }

    /// <summary>Two nulls are equal, as everywhere in .NET: <c>x == null</c> must tell an absent entity.</summary>
    [Test]
    public void TwoNulls_ShouldBeEqual_AndAnEntityNoNull()
    {
        TestEntity? none = null;
        TestEntity? alsoNone = null;
        var entity = new TestEntity(new TestId(GuidV7.NewGuid()));

        (none == alsoNone).Should().BeTrue();
        (none != alsoNone).Should().BeFalse();
        (entity == none).Should().BeFalse();
        (none == entity).Should().BeFalse();
    }
}
