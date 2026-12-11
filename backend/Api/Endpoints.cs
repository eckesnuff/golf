using System.Diagnostics;
using backend.Hasse;
using backend.MinGolf;
using backend.Rounds;
using backend.Sessions;
using backend.Telemetry;

namespace backend.Api;

/// <summary>
/// Hela API:t. Logga in först; alla andra anrop kräver "Authorization: Bearer {token}".
/// <code>
/// POST /api/session          { golfId, password } → { token, golfId, firstName, gender, needsSync }
/// GET  /api/rounds           → RoundsView
/// POST /api/rounds/sync      → { newRounds, rounds: RoundsView }   hämtar nya rundor från Min Golf
/// POST /api/rounds/preview   { manual: [{ courseId, score }] } → RoundsView med tänkta rundor
/// GET  /api/hasse/greeting   → { text }
/// POST /api/hasse/messages   { message } → { text, usage }
/// </code>
/// </summary>
public static class Endpoints
{
    public record LoginRequest(string? GolfId, string? Password);
    public record LoginResponse(string Token, string GolfId, string? FirstName, string Gender, bool NeedsSync);
    public record PreviewRequest(IReadOnlyList<RoundsView.ManualRound>? Manual);
    public record ChatRequest(string? Message);

    /// <summary>Rundorna hämtas automatiskt från Min Golf om de är äldre än så här.</summary>
    private static readonly TimeSpan SyncAfter = TimeSpan.FromDays(1);
    private const int MaxMessageLength = 1000;

    public static void MapGolfApi(this WebApplication app)
    {
        app.MapGet("/", () => "Golf by Vilford API");
        app.MapPost("/api/session", Login);

        var api = app.MapGroup("/api").AddEndpointFilter(RequireSession);
        api.MapGet("/rounds", (HttpContext ctx) => View(ctx.Golfer()));
        api.MapPost("/rounds/sync", Sync);
        api.MapPost("/rounds/preview", Preview);
        api.MapGet("/hasse/greeting", Greeting);
        api.MapPost("/hasse/messages", Ask);
    }

    private static async Task<IResult> Login(LoginRequest req, HttpContext ctx, MinGolfClient minGolf,
        RoundStore store, SessionStore sessions, UsageLog usage)
    {
        var golfId = GolfId.Normalize(req.GolfId);
        if (golfId is null || string.IsNullOrEmpty(req.Password))
        {
            usage.LoginFailed("format");
            return Error(400, "Ange golf-id (YYMMDD-NNN) och lösenord.");
        }

        MinGolfLogin login;
        try
        {
            login = await minGolf.LoginAsync(golfId, req.Password);
        }
        catch (MinGolfUnauthorizedException)
        {
            usage.LoginFailed("wrongPassword");
            return Error(401, "Fel golf-id eller lösenord.");
        }

        var person = PersonToken.Read(login.PersonToken);
        var session = new Session
        {
            GolfId = golfId,
            Gender = person.Gender,
            FirstName = person.FirstName,
            LastName = person.LastName,
            MinGolf = login,
        };
        ctx.SetGolfer(session);

        // Visa det som redan är sparat direkt; nya rundor hämtas separat med /rounds/sync.
        var doc = await store.GetAsync(golfId);
        if (doc is not null && UpdateName(doc, session)) await store.SaveAsync(doc);
        session.SetRounds(doc?.Scores ?? [], doc?.LastSynced);
        var needsSync = session.LastSynced is not { } synced || DateTime.UtcNow - synced > SyncAfter;

        usage.LoggedIn(session, firstTime: doc is null, needsSync);
        return Results.Ok(new LoginResponse(sessions.Add(session), golfId, person.FirstName,
            session.Male ? "male" : "female", needsSync));
    }

    /// <summary>Sparar spelarens namn i dokumentet, så att det syns vem det tillhör. True om något ändrades.</summary>
    private static bool UpdateName(GolferDoc doc, Session session)
    {
        var first = session.FirstName ?? doc.FirstName;
        var last = session.LastName ?? doc.LastName;
        if (first == doc.FirstName && last == doc.LastName) return false;
        (doc.FirstName, doc.LastName) = (first, last);
        return true;
    }

    private static async Task<IResult> Sync(HttpContext ctx, MinGolfClient minGolf, RoundStore store, UsageLog usage)
    {
        var session = ctx.Golfer();
        var timer = Stopwatch.StartNew();
        var doc = await store.GetAsync(session.GolfId) ?? new GolferDoc { Id = session.GolfId };

        List<Newtonsoft.Json.Linq.JObject> fetched;
        try
        {
            fetched = await minGolf.FetchScoresAsync(session.MinGolf, RoundStore.Newest(doc.Scores));
        }
        catch (MinGolfUnauthorizedException)
        {
            usage.RoundsSyncFailed(session, "minGolfLoginExpired");
            return Error(403, "Inloggningen mot Min Golf har gått ut. Logga in igen för att hämta nya rundor.");
        }

        var before = doc.Scores.Count;
        doc.Scores = RoundStore.Merge(doc.Scores, fetched);
        doc.Modified = DateTime.UtcNow;
        doc.LastSynced = doc.Modified;
        doc.Gender = session.Gender;
        UpdateName(doc, session);
        await store.SaveAsync(doc);

        session.SetRounds(doc.Scores, doc.LastSynced);
        session.Syncs++;
        var newRounds = doc.Scores.Count - before;
        usage.RoundsSynced(session, newRounds, timer.ElapsedMilliseconds);
        return Results.Ok(new { newRounds, rounds = RoundsView.Build(session.Rounds, session.Male, session.LastSynced) });
    }

    private static IResult Preview(PreviewRequest req, HttpContext ctx, UsageLog usage)
    {
        var session = ctx.Golfer();
        usage.RoundAdded(session, req.Manual?.Count ?? 0);
        return View(session, req.Manual);
    }

    private static IResult View(Session session, IReadOnlyList<RoundsView.ManualRound>? manual = null) =>
        Results.Ok(RoundsView.Build(session.Rounds, session.Male, session.LastSynced, manual));

    private static IResult Greeting(HttpContext ctx, UsageLog usage)
    {
        var session = ctx.Golfer();
        var (text, summary) = HasseGreeting.Build(session.Rounds, session.FirstName);
        session.GreetingSummary = summary;
        usage.ChatOpened(session);
        return Results.Ok(new { text });
    }

    private static async Task<IResult> Ask(ChatRequest req, HttpContext ctx, HasseChat hasse, ChatOptions options, UsageLog usage)
    {
        var session = ctx.Golfer();
        var message = req.Message?.Trim();
        if (string.IsNullOrEmpty(message) || message.Length > MaxMessageLength)
            return Error(400, $"Frågan måste vara mellan 1 och {MaxMessageLength} tecken.");

        // Räknas före anropet, så att samtidiga frågor inte kan ta sig förbi taket.
        if (Interlocked.Increment(ref session.QuestionCount) > options.MaxQuestionsPerSession)
        {
            usage.QuestionLimitReached(session);
            return Results.Ok(new ChatReply { Text = "Nu har du frågat mer än du har tränat. Logga in igen om du vill fortsätta." });
        }

        ChatReply reply;
        try
        {
            reply = await hasse.AskAsync(session, message);
        }
        catch (Exception ex)
        {
            usage.QuestionFailed(session, ex);
            throw;
        }

        if (reply.Usage is { } u)
        {
            session.CostUsd += u.CostUsd;
            usage.Question(session, message, u);
        }
        if (!options.DebugTrace) reply.Usage = null;
        return Results.Ok(reply);
    }

    /// <summary>Släpper bara igenom anrop med en giltig session, och lägger sessionen på anropet.</summary>
    private static async ValueTask<object?> RequireSession(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        var session = http.RequestServices.GetRequiredService<SessionStore>().Find(http.Request.Headers.Authorization);
        if (session is null) return Error(401, "Sessionen har gått ut. Logga in igen.");

        http.SetGolfer(session);
        return await next(ctx);
    }

    private static IResult Error(int status, string message) => Results.Json(new { message }, statusCode: status);
}
