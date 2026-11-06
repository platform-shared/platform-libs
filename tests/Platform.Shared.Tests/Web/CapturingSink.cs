using Serilog.Core;
using Serilog.Events;

namespace Platform.Shared.Tests.Web;

/// <summary>What reaches Serilog: register it as an <see cref="ILogEventSink"/> — <c>ReadFrom.Services</c> picks it up.</summary>
internal sealed class CapturingSink : ILogEventSink
{
    private readonly List<LogEvent> _events = [];

    public IReadOnlyList<LogEvent> Events
    {
        get
        {
            lock (_events)
            {
                return [.. _events];
            }
        }
    }

    public void Emit(LogEvent logEvent)
    {
        lock (_events)
        {
            _events.Add(logEvent);
        }
    }
}
