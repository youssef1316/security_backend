using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;
using SecureLearn.Web.Logging;

namespace SecureLearn.Web.IntegrationTests.Logging;

public sealed class SensitiveDataMaskingTests
{
    private sealed class CapturingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private static (ILogger Logger, CapturingSink Sink) CreateLogger()
    {
        var sink = new CapturingSink();
        var logger = new LoggerConfiguration()
            .Enrich.With<SensitiveDataMaskingEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();
        return (logger, sink);
    }

    // The full JSON the file/console sinks would write: if a secret is not in here, it is not in the logs.
    private static string AsJson(LogEvent logEvent)
    {
        using var writer = new StringWriter();
        new RenderedCompactJsonFormatter().Format(logEvent, writer);
        return writer.ToString();
    }

    [Fact]
    public void Properties_with_sensitive_names_are_redacted()
    {
        var (logger, sink) = CreateLogger();

        logger.Information("Login for {Email} with {Password} and {SessionToken}", "a@example.edu", "Hunter2!Hunter2!", "tok-123");

        var json = AsJson(sink.Events.Single());
        json.ShouldContain("a@example.edu");
        json.ShouldNotContain("Hunter2!");
        json.ShouldNotContain("tok-123");
        json.ShouldContain("[REDACTED]");
    }

    [Fact]
    public void Destructured_objects_are_masked_at_every_depth()
    {
        var (logger, sink) = CreateLogger();
        var request = new { Email = "a@example.edu", Password = "Hunter2!Hunter2!", Inner = new { AntiforgeryToken = "af-999", Note = "fine" } };

        logger.Information("Request {@Request}", request);

        var json = AsJson(sink.Events.Single());
        json.ShouldContain("a@example.edu");
        json.ShouldContain("fine");
        json.ShouldNotContain("Hunter2!");
        json.ShouldNotContain("af-999");
    }

    [Fact]
    public void Dictionary_values_with_sensitive_keys_are_masked()
    {
        var (logger, sink) = CreateLogger();
        var headers = new Dictionary<string, string> { ["Cookie"] = "__Host-lms_session=abc123", ["Accept"] = "application/json" };

        logger.Information("Headers {@Headers}", headers);

        var json = AsJson(sink.Events.Single());
        json.ShouldContain("application/json");
        json.ShouldNotContain("abc123");
    }

    [Fact]
    public void Connection_strings_and_cookies_inside_text_are_masked()
    {
        var (logger, sink) = CreateLogger();

        logger.Warning("Failed using {Detail}", "Host=db;Database=lms;Username=lms_app;Password=s3cr3tP4ss;SSL Mode=Disable");
        logger.Warning("Raw {Header}", "__Host-lms_session=sessionvalue999; other=1");

        var all = string.Join("\n", sink.Events.Select(AsJson));
        all.ShouldContain("Host=db");
        all.ShouldNotContain("s3cr3tP4ss");
        all.ShouldNotContain("sessionvalue999");
    }

    [Fact]
    public void Rendered_message_is_masked_too()
    {
        var (logger, sink) = CreateLogger();

        logger.Information("Using {ConnectionString}", "Host=db;Password=abc");

        sink.Events.Single().RenderMessage(System.Globalization.CultureInfo.InvariantCulture).ShouldNotContain("Password=abc");
    }

    [Theory]
    [InlineData("Password", true)]
    [InlineData("passwordHash", true)]
    [InlineData("TicketKeyHash", true)]
    [InlineData("SecurityStamp", true)]
    [InlineData("ConnectionString", true)]
    [InlineData("Authorization", true)]
    [InlineData("Email", false)]
    [InlineData("CorrelationId", false)]
    [InlineData("RequestPath", false)]
    public void Name_rules(string name, bool sensitive) =>
        SensitiveDataMaskingEnricher.IsSensitiveName(name).ShouldBe(sensitive);
}
