using backend.Hasse;
using backend.MinGolf;
using backend.Sessions;
using backend.Telemetry;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace Golf.Tests;

public class TelemetryTests
{
    private class Collect : ITelemetryChannel
    {
        public List<ITelemetry> Items { get; } = [];
        public bool? DeveloperMode { get; set; }
        public string EndpointAddress { get; set; } = "";
        public void Send(ITelemetry item) => Items.Add(item);
        public void Flush() { }
        public void Dispose() { }
    }

    private static Session NewSession() => new()
    {
        GolfId = "800101-001", Gender = "Male", MinGolf = new MinGolfLogin("token", "person", "cookie=1"),
    };

    [Fact]
    public void Question_event_has_player_session_tokens_and_cost()
    {
        var channel = new Collect();
        var usage = new UsageLog(new TelemetryClient(new TelemetryConfiguration { TelemetryChannel = channel }));
        var session = NewSession();
        session.QuestionCount = 3;

        usage.Question(session, "Vilket hål är svårast?", new ChatUsage
        {
            InputTokens = 10, OutputTokens = 500, CacheCreationTokens = 1000, CacheReadTokens = 3000, CostUsd = 0.01,
        });

        var e = Assert.IsType<EventTelemetry>(Assert.Single(channel.Items));
        Assert.Equal("HasseQuestion", e.Name);
        Assert.Equal("800101-001", e.Context.User.Id);
        Assert.Equal("800101-001", e.Context.User.AuthenticatedUserId);
        Assert.Equal(session.Id, e.Context.Session.Id);
        Assert.Equal("Vilket hål är svårast?", e.Properties["question"]);
        Assert.Equal(500, e.Metrics["outputTokens"]);
        Assert.Equal(3, e.Metrics["questionNumber"]);
        Assert.Equal(0.01, e.Metrics["costUsd"]);
    }

    [Fact]
    public void Session_id_for_telemetry_is_random_and_short()
    {
        Assert.NotEqual(NewSession().Id, NewSession().Id);
        Assert.Equal(16, NewSession().Id.Length);
    }

    [Fact]
    public void Cost_uses_the_price_list_of_the_model_that_answered()
    {
        // Sonnet 5.5: $2 in, $10 ut, $2,50 cacheskrivning, $0,10 cacheläsning per miljon tokens
        Assert.Equal(2 + 10 + 2.5 + 0.1, Pricing.CostUsd("claude-sonnet-5-5", 1_000_000, 1_000_000, 1_000_000, 1_000_000), 6);
        // Opus 5.5 kostar dubbelt så mycket som Sonnet 5.5 för input och output
        Assert.Equal(4 + 20, Pricing.CostUsd("claude-opus-5-5", 1_000_000, 1_000_000, 0, 0), 6);
        Assert.Equal(0, Pricing.CostUsd("okänd-modell", 1_000_000, 0, 0, 0));
    }
}
