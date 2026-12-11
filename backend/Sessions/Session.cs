using backend.Hasse;
using backend.MinGolf;
using System.Security.Cryptography;
using backend.Rounds;
using Newtonsoft.Json.Linq;

namespace backend.Sessions;

/// <summary>En inloggad spelare. Lever i minnet på servern och nås med en slumpad token.</summary>
public class Session
{
    /// <summary>Spelarens golf-id (YYMMDD-NNN), också id i databasen.</summary>
    public required string GolfId { get; init; }
    public required string Gender { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    /// <summary>Inloggningen mot Min Golf (token och cookies). Stannar på servern och behövs för att hämta nya rundor.</summary>
    public required MinGolfLogin MinGolf { get; init; }

    public bool Male => Gender == "Male";

    /// <summary>Id för loggning i Application Insights. Slumpat, och aldrig samma som token.</summary>
    public string Id { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
    public DateTime Started { get; } = DateTime.UtcNow;
    /// <summary>Senaste anropet med sessionen, för att räkna ut hur länge den användes.</summary>
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;
    public int Syncs { get; set; }
    /// <summary>Hasses kostnad i sessionen, i USD.</summary>
    public double CostUsd { get; set; }

    /// <summary>Alla rundor, nyaste först.</summary>
    public IReadOnlyList<Round> Rounds { get; private set; } = [];
    public DateTime? LastSynced { get; private set; }

    public void SetRounds(JArray raw, DateTime? lastSynced)
    {
        Rounds = raw.OfType<JObject>().Select(Round.FromMinGolf).OfType<Round>()
            .OrderByDescending(r => r.Date).ToList();
        LastSynced = lastSynced;
    }

    /// <summary>Bara frågor och svar i text. Hasses verktygsresultat sparas inte mellan frågor.</summary>
    public List<ChatMessage> History { get; } = [];
    /// <summary>Sammanfattning av hälsningen, så att Hasse vet vad han redan sagt.</summary>
    public string? GreetingSummary { get; set; }
    /// <summary>Antal frågor. Ett fält, så att det kan räknas upp med Interlocked.</summary>
    public int QuestionCount;
}
