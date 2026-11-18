using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using Platform.Shared.Infrastructure.Logging;
using Platform.Shared.Web;
using Serilog.Core;
using Serilog.Events;

namespace Platform.Shared.Tests.Web;

/// <summary>
/// The platform logging (<see cref="LoggingExtensions.UsePlatformSerilog"/>) as Serilog receives it: personal data
/// marked on a log method arrives masked, in the message and in the property; every other line still arrives, at the
/// levels Serilog's own configuration sets, with the scope's properties.
/// </summary>
[TestFixture]
public sealed partial class LogRedactionTests
{
    private const string Email = "alice@example.com";

    [TearDown]
    public async Task ResetTheStaticLogger() => await Serilog.Log.CloseAndFlushAsync();

    [TestCase(false)]
    [TestCase(true)]
    public async Task PersonalData_ShouldReachTheLogsMasked_InTheMessageAndInTheProperty(bool afterABootstrapLogger)
    {
        // A service starts with the bootstrap logger, which the host then reloads in place — another path into Serilog.
        if (afterABootstrapLogger)
        {
            LoggingExtensions.ConfigurePlatformBootstrapLogger();
        }

        var capture = new CapturingSink();
        await using var app = Build(capture);

        SentConfirmation(app.Services.GetRequiredService<ILogger<LogRedactionTests>>(), Email);

        var line = capture.Events.Should().ContainSingle(e => e.MessageTemplate.Text == SentTemplate).Which;
        line.RenderMessage().Should().Contain(MaskingRedactor.Mask).And.NotContain(Email);
        line.Properties["Email"].Should().BeOfType<ScalarValue>().Which.Value.Should().Be(MaskingRedactor.Mask);
        capture.Events.Should().NotContain(e => e.Properties.Values.Any(v => v.ToString().Contains(Email)));
    }

    [Test]
    public async Task EveryOtherLine_ShouldStillReachSerilog_WithTheAppAndTheScope()
    {
        var capture = new CapturingSink();
        await using var app = Build(capture);
        var logger = app.Services.GetRequiredService<ILogger<LogRedactionTests>>();

        using (logger.BeginScope(new Dictionary<string, object> { ["Job"] = "token-pruning" }))
        {
            logger.LogInformation("A plain line with {Value}", 42);
        }

        var line = capture.Events.Should().ContainSingle(e => e.MessageTemplate.Text == "A plain line with {Value}").Which;
        line.Properties.Should().ContainKeys("Application", "Job");
    }

    private const string SentTemplate = "Sent the confirmation email to {Email}";

    [LoggerMessage(Level = LogLevel.Information, Message = SentTemplate)]
    private static partial void SentConfirmation(ILogger logger, [PersonalData] string email);

    private static WebApplication Build(CapturingSink capture, Dictionary<string, string?>? settings = null)
    {
        // Not Production, which ships the logs to a Seq server.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Configuration.AddInMemoryCollection(settings ?? []);
        builder.Services.AddHttpContextAccessor();
        // ReadFrom.Services gives Serilog every registered sink.
        builder.Services.AddSingleton<ILogEventSink>(capture);
        builder.UsePlatformSerilog();
        return builder.Build();
    }
}
