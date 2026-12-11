using System.Security.Claims;
using backend.Hasse;
using backend.MinGolf;
using backend.Rounds;
using backend.Sessions;
using Microsoft.ApplicationInsights;

namespace backend.Api;

/// <summary>
/// Hela API:t. Logga in först; alla andra anrop kräver "Authorization: Bearer {token}".
/// <code>
/// POST /api/session          { golfId, password } → { token, firstName, gender, needsSync }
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
    public record LoginResponse(string Token, string? FirstName, string Gender, bool NeedsSync);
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
        api.MapPost("/rounds/preview", (PreviewRequest req, HttpContext ctx) => View(ctx.Golfer(), req.Manual));
        api.MapGet("/hasse/greeting", Greeting);
        api.MapPost("/hasse/messages", Ask);
    }

    private static async Task<IResult> Login(LoginRequest req, MinGolfClient minGolf, RoundStore store,
        SessionStore sessions, IConfiguration config, TelemetryClient telemetry)
    {
        var golfId = GolfId.Normalize(req.GolfId);
        if (golfId is null || string.IsNullOrEmpty(req.Password))
            return Error(400, "Ange golf-id (YYMMDD-NNN) och lösenord.");

        MinGolfLogin login;
        try
        {
            login = await minGolf.LoginAsync(golfId, req.Password);
        }
        catch (MinGolfUnauthorizedException)
        {
            return Error(401, "Fel golf-id eller lösenord.");
        }

        telemetry.TrackEvent("login");
        var person = PersonToken.Read(login.PersonToken);
        var session = new Session
        {
            GolfId = golfId,
            Gender = person.Gender,
            FirstName = person.FirstName,
            LastName = person.LastName,
            MinGolfToken = login.AccessToken,
        };

        // Visa det som redan är sparat direkt; nya rundor hämtas separat med /rounds/sync.
        // Dokument med det gamla id:t (saltad hash) flyttas till golf-id:t här.
        var salt = config["Salt"];
        var doc = await store.GetOrMoveAsync(golfId, string.IsNullOrEmpty(salt) ? null : GolfId.LegacyId(golfId, salt));
        if (doc is not null && UpdateName(doc, session)) await store.SaveAsync(doc);
        session.SetRounds(doc?.Scores ?? [], doc?.LastSynced ?? doc?.Modified);
        var needsSync = session.LastSynced is not { } synced || DateTime.UtcNow - synced > SyncAfter;

        return Results.Ok(new LoginResponse(sessions.Add(session), person.FirstName,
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

    private static async Task<IResult> Sync(HttpContext ctx, MinGolfClient minGolf, RoundStore store)
    {
        var session = ctx.Golfer();
        var doc = await store.GetAsync(session.GolfId) ?? new GolferDoc { Id = session.GolfId };

        List<Newtonsoft.Json.Linq.JObject> fetched;
        try
        {
            fetched = await minGolf.FetchScoresAsync(session.MinGolfToken, RoundStore.Newest(doc.Scores));
        }
        catch (MinGolfUnauthorizedException)
        {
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
        return Results.Ok(new { newRounds = doc.Scores.Count - before, rounds = RoundsView.Build(session.Rounds, session.Male, session.LastSynced) });
    }

    private static IResult View(Session session, IReadOnlyList<RoundsView.ManualRound>? manual = null) =>
        Results.Ok(RoundsView.Build(session.Rounds, session.Male, session.LastSynced, manual));

    private static IResult Greeting(HttpContext ctx)
    {
        var session = ctx.Golfer();
        var (text, summary) = HasseGreeting.Build(session.Rounds, session.FirstName);
        session.GreetingSummary = summary;
        return Results.Ok(new { text });
    }

    private static async Task<IResult> Ask(ChatRequest req, HttpContext ctx, HasseChat hasse, ChatOptions options)
    {
        var session = ctx.Golfer();
        var message = req.Message?.Trim();
        if (string.IsNullOrEmpty(message) || message.Length > MaxMessageLength)
            return Error(400, $"Frågan måste vara mellan 1 och {MaxMessageLength} tecken.");

        // Räknas före anropet, så att samtidiga frågor inte kan ta sig förbi taket.
        if (Interlocked.Increment(ref session.QuestionCount) > options.MaxQuestionsPerSession)
            return Results.Ok(new ChatReply { Text = "Nu har du frågat mer än du har tränat. Logga in igen om du vill fortsätta." });

        var reply = await hasse.AskAsync(session, message);
        if (!options.DebugTrace) reply.Usage = null;
        return Results.Ok(reply);
    }

    /// <summary>Släpper bara igenom anrop med en giltig session, och lägger sessionen på anropet.</summary>
    private static async ValueTask<object?> RequireSession(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var http = ctx.HttpContext;
        var session = http.RequestServices.GetRequiredService<SessionStore>().Find(http.Request.Headers.Authorization);
        if (session is null) return Error(401, "Sessionen har gått ut. Logga in igen.");

        http.Items[typeof(Session)] = session;
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, session.GolfId)], "session"));
        return await next(ctx);
    }

    private static Session Golfer(this HttpContext ctx) => (Session)ctx.Items[typeof(Session)]!;

    private static IResult Error(int status, string message) => Results.Json(new { message }, statusCode: status);
}
