using System.Security.Cryptography;
using backend.Telemetry;
using Microsoft.Extensions.Caching.Memory;

namespace backend.Sessions;

/// <summary>Sessionerna i minnet. En session lever så länge den används minst var 30:e minut.</summary>
public class SessionStore(IMemoryCache cache, UsageLog usage)
{
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    /// <summary>Sparar sessionen och returnerar dess token.</summary>
    public string Add(Session session)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var options = new MemoryCacheEntryOptions { SlidingExpiration = Idle };
        // Loggar sessionens längd, frågor och kostnad när den tas bort. MemoryCache städar vid
        // nästa användning av cachen, så händelsen kan komma en stund efter att sessionen gick ut.
        options.RegisterPostEvictionCallback((_, value, reason, _) =>
        {
            if (value is Session s && reason != EvictionReason.Replaced) usage.SessionEnded(s);
        });
        cache.Set(Key(token), session, options);
        return token;
    }

    /// <summary>Sessionen för en Authorization-header ("Bearer token"), eller null.</summary>
    public Session? Find(string? authorization)
    {
        const string prefix = "Bearer ";
        if (authorization is null || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        if (!cache.TryGetValue(Key(authorization[prefix.Length..].Trim()), out Session? session) || session is null) return null;
        session.LastSeen = DateTime.UtcNow;
        return session;
    }

    private static string Key(string token) => "session:" + token;
}

/// <summary>Sessionen för det pågående anropet.</summary>
public static class HttpContextSessionExtensions
{
    public static void SetGolfer(this HttpContext ctx, Session session) => ctx.Items[typeof(Session)] = session;

    /// <summary>Sessionen som RequireSession har lagt på anropet.</summary>
    public static Session Golfer(this HttpContext ctx) => (Session)ctx.Items[typeof(Session)]!;
}
