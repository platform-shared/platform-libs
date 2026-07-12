using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel;

namespace Platform.Shared.Tests.Kernel.Domain;

[TestFixture]
public class EntityTests
{
    private sealed record TestId(Guid Value) : notnull;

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
}