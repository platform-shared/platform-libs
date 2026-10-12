using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel;

namespace Platform.Shared.Tests.Kernel.Primitives;

[TestFixture]
public class ResultTests
{
    [Test]
    public void Success_should_have_no_errors()
    {
        var result = Result.Success();
        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
        result.Errors.Should().BeEmpty();
    }

    [Test]
    public void Failure_should_contain_error()
    {
        var error = new Error("Test.Error", "Something went wrong");
        var result = Result.Failure(error);

        result.IsSuccess.Should().BeFalse();
        result.IsFailure.Should().BeTrue();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be("Test.Error");
    }

    [Test]
    public void ResultT_Success_should_contain_value()
    {
        var result = Result<int>.Success(42);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(42);
    }

    [Test]
    public void ResultT_Failure_should_throw_on_Value_access()
    {
        var result = Result<int>.Failure(new Error("E", "msg"));

        result.IsSuccess.Should().BeFalse();
        FluentActions.Invoking(() => result.Value)
            .Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void Implicit_conversion_from_error_should_create_failure()
    {
        var error = new Error("Test.Implicit", "msg");
        Result result = error;

        result.IsFailure.Should().BeTrue();
    }

    [Test]
    public void Implicit_conversion_from_value_should_create_success()
    {
        Result<int> result = 99;

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(99);
    }
}
