using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace SecureLearn.Web.IntegrationTests.Infrastructure;

/// <summary>
/// Collects everything the app logs (after the masking enricher ran), as the same JSON the console sink would write.
/// Serilog picks it up because the app reads sinks from DI (<c>ReadFrom.Services</c>), so a test can search "the logs"
/// for a secret that must never appear.
/// </summary>
public sealed class CapturingLogSink : ILogEventSink
{
    private readonly List<string> _lines = [];

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        using var writer = new StringWriter();
        new RenderedCompactJsonFormatter().Format(logEvent, writer);
        lock (_lines)
        {
            _lines.Add(writer.ToString());
        }
    }

    /// <summary>Everything logged so far, one line per event.</summary>
    public string Everything()
    {
        lock (_lines)
        {
            return string.Join('\n', _lines);
        }
    }
}
