using FluentAssertions;
using NUnit.Framework;
using Platform.Shared.Kernel;

namespace Platform.Shared.Tests.Kernel.Primitives;

[TestFixture]
public class ErrorTests
{
    [Test]
    public void Error_should_contain_code_and_message()
    {
        var error = new Error("Order.AlreadyShipped", "Order is already shipped");

        error.Code.Should().Be("Order.AlreadyShipped");
        error.Message.Should().Be("Order is already shipped");
    }

    [Test]
    public void Error_should_support_parameters_for_i18n()
    {
        var error = new Error("Order.AlreadyShipped", "Order shipped",
            new Dictionary<string, object> { ["orderId"] = "abc" });

        error.Parameters.Should().ContainKey("orderId");
        error.Parameters!["orderId"].Should().Be("abc");
    }
}
