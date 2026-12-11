using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace backend.Sessions;

/// <summary>Sessionerna i minnet. En session lever så länge den används minst var 30:e minut.</summary>
public class SessionStore(IMemoryCache cache)
{
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    /// <summary>Sparar sessionen och returnerar dess token.</summary>
    public string Add(Session session)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        cache.Set(Key(token), session, new MemoryCacheEntryOptions { SlidingExpiration = Idle });
        return token;
    }

    /// <summary>Sessionen för en Authorization-header ("Bearer token"), eller null.</summary>
    public Session? Find(string? authorization)
    {
        const string prefix = "Bearer ";
        if (authorization is null || !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return cache.TryGetValue(Key(authorization[prefix.Length..].Trim()), out Session? session) ? session : null;
    }

    private static string Key(string token) => "session:" + token;
}
