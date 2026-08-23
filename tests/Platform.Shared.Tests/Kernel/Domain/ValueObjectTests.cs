using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel;

namespace Platform.Shared.Tests.Kernel.Domain;

[TestFixture]
public class ValueObjectTests
{
    private sealed class TestValueObject : ValueObject
    {
        public string First { get; }
        public int Second { get; }

        public TestValueObject(string first, int second)
        {
            First = first;
            Second = second;
        }

        protected override IEnumerable<object> GetEqualityComponents()
        {
            yield return First;
            yield return Second;
        }
    }

    [Test]
    public void Equal_value_objects_should_be_equal()
    {
        var a = new TestValueObject("hello", 42);
        var b = new TestValueObject("hello", 42);

        a.Should().Be(b);
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Test]
    public void Different_value_objects_should_not_be_equal()
    {
        var a = new TestValueObject("hello", 42);
        var b = new TestValueObject("world", 42);

        a.Should().NotBe(b);
    }
}
