using backend.Hasse;
using backend.Sessions;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.DataContracts;

namespace backend.Telemetry;

/// <summary>
/// Egna händelser i Application Insights (tabellen customEvents). Varje händelse knyts till
/// spelarens golf-id (user_AuthenticatedId) och sessionens id (session_Id), så att flödet kan följas.
/// Färdiga frågor finns i monitoring/appinsights.kql.
/// </summary>
public class UsageLog(TelemetryClient telemetry)
{
    private const int MaxQuestionLength = 300;

    public void LoginFailed(string reason) => Track("LoginFailed", null, new() { ["reason"] = reason });

    public void LoggedIn(Session s, bool firstTime, bool needsSync) =>
        Track("Login", s, new() { ["firstTime"] = $"{firstTime}", ["needsSync"] = $"{needsSync}" },
            new() { ["rounds"] = s.Rounds.Count });

    public void RoundsSynced(Session s, int newRounds, long elapsedMs) =>
        Track("RoundsSynced", s, null, new() { ["newRounds"] = newRounds, ["rounds"] = s.Rounds.Count, ["elapsedMs"] = elapsedMs });

    public void RoundsSyncFailed(Session s, string reason) => Track("RoundsSyncFailed", s, new() { ["reason"] = reason });

    public void RoundAdded(Session s, int manualRounds) =>
        Track("RoundAdded", s, null, new() { ["manualRounds"] = manualRounds });

    public void ChatOpened(Session s) => Track("ChatOpened", s);

    public void Question(Session s, string question, ChatUsage usage) =>
        Track("HasseQuestion", s,
            new()
            {
                ["question"] = question.Length > MaxQuestionLength ? question[..MaxQuestionLength] + "…" : question,
                ["model"] = usage.Calls.LastOrDefault()?.Model ?? "",
            },
            new()
            {
                ["questionNumber"] = s.QuestionCount,
                ["inputTokens"] = usage.InputTokens,
                ["outputTokens"] = usage.OutputTokens,
                ["cacheCreationTokens"] = usage.CacheCreationTokens,
                ["cacheReadTokens"] = usage.CacheReadTokens,
                ["apiCalls"] = usage.ApiCalls,
                ["toolCalls"] = usage.ToolCalls,
                ["toolErrors"] = usage.ToolErrors,
                ["elapsedMs"] = usage.ElapsedMs,
                ["costUsd"] = usage.CostUsd,
            });

    public void QuestionFailed(Session s, Exception ex) =>
        Track("HasseQuestionFailed", s, new() { ["error"] = ex.GetType().Name });

    public void QuestionLimitReached(Session s) => Track("HasseLimitReached", s);

    /// <summary>När sessionen har legat oanvänd i 30 minuter och tas bort.</summary>
    public void SessionEnded(Session s) =>
        Track("SessionEnded", s, null, new()
        {
            ["minutes"] = Math.Round((s.LastSeen - s.Started).TotalMinutes, 1),
            ["questions"] = s.QuestionCount,
            ["syncs"] = s.Syncs,
            ["costUsd"] = s.CostUsd,
        });

    private void Track(string name, Session? s, Dictionary<string, string>? properties = null,
        Dictionary<string, double>? metrics = null)
    {
        var e = new EventTelemetry(name);
        // Sätts här och inte bara från anropet, eftersom SessionEnded skickas utanför ett anrop.
        if (s is not null)
        {
            // user_Id styr Users, Funnels och Retention i portalen; user_AuthenticatedId går att filtrera på.
            e.Context.User.Id = s.GolfId;
            e.Context.User.AuthenticatedUserId = s.GolfId;
            e.Context.Session.Id = s.Id;
        }
        foreach (var (k, v) in properties ?? []) e.Properties[k] = v;
        foreach (var (k, v) in metrics ?? []) e.Metrics[k] = v;
        telemetry.TrackEvent(e);
    }
}
