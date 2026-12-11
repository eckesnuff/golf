using System.Text.Encodings.Web;
using System.Text.Json;
using backend.Rounds;

namespace backend.Hasse;

/// <summary>
/// Rundorna som JSON för JsSandbox. Fälten måste stämma med typen Round i Prompts.System.
/// </summary>
public static class HasseData
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string ToJson(IEnumerable<Round> rounds) => JsonSerializer.Serialize(rounds.Select(r => new
    {
        date = r.Date.ToString("yyyy-MM-dd"),
        clubName = r.ClubName,
        courseName = r.CourseName,
        playingHcp = r.PlayingHcp,
        adjustedHcp = r.AdjustedHcp,
        hcpResult = r.HcpResult,
        points = r.Points,
        par = r.Par,
        tee = r.Tee,
        numberOfHolesPlayed = r.HolesPlayed,
        markerName = r.MarkerName,
        holesRegistered = r.HolesRegistered,
        holes = r.Holes.Select(h => new { number = h.Number, par = h.Par, brutto = h.Brutto }),
    }), Options);
}
