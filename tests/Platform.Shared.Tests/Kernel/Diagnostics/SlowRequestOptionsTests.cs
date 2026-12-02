using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Platform.Shared.Infrastructure;
using Platform.Shared.Kernel.Diagnostics;
using Platform.Shared.Web;

namespace Platform.Shared.Tests.Kernel.Diagnostics;

/// <summary>
/// The <c>SlowRequests</c> section holds one rule wherever a process registers it — the web half and the MediatR pipeline
/// alike: a threshold that is not positive stops the start, naming its key; a positive one is taken as it is.
/// </summary>
[TestFixture]
public sealed class SlowRequestOptionsTests
{
    [TestCase(Registration.Web, "00:00:00")]
    [TestCase(Registration.Web, "-00:00:01")]
    [TestCase(Registration.Pipeline, "00:00:00")]
    [TestCase(Registration.Pipeline, "-00:00:01")]
    public void AThresholdThatIsNotPositive_ShouldStopTheStart_NamingItsKey(Registration registration, string threshold)
    {
        using var provider = Register(registration, threshold);

        var read = () => provider.GetRequiredService<IOptions<SlowRequestOptions>>().Value;

        read.Should().Throw<OptionsValidationException>().WithMessage("*SlowRequests:Threshold must be positive*");
    }

    [TestCase(Registration.Web)]
    [TestCase(Registration.Pipeline)]
    public void APositiveThreshold_ShouldBeTakenAsItIs(Registration registration)
    {
        using var provider = Register(registration, "00:00:02");

        provider.GetRequiredService<IOptions<SlowRequestOptions>>().Value.Threshold.Should().Be(TimeSpan.FromSeconds(2));
    }

    public enum Registration
    {
        Web,
        Pipeline
    }

    private static ServiceProvider Register(Registration registration, string threshold)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SlowRequests:Threshold"] = threshold })
            .Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration);
        _ = registration == Registration.Web ? services.AddPlatformWeb() : services.AddPlatformBehaviors();
        return services.BuildServiceProvider();
    }
}
