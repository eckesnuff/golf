using backend.Hasse;
using backend.Rounds;
using Newtonsoft.Json.Linq;

namespace backend.Sessions;

/// <summary>En inloggad spelare. Lever i minnet på servern och nås med en slumpad token.</summary>
public class Session
{
    /// <summary>Spelarens id i databasen (saltad hash av golf-id).</summary>
    public required string UserId { get; init; }
    /// <summary>De sex första siffrorna i golf-id, för loggning.</summary>
    public required string ObfuscatedGid { get; init; }
    public required string Gender { get; init; }
    public string? FirstName { get; init; }
    /// <summary>Min Golfs token. Stannar på servern och behövs för att hämta nya rundor senare.</summary>
    public required string MinGolfToken { get; init; }

    public bool Male => Gender == "Male";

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
