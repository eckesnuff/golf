using System.Globalization;
using Newtonsoft.Json.Linq;

namespace backend.Rounds;

public record Hole(int Number, int Par, int? Brutto);

/// <summary>
/// En runda från Min Golf, tolkad en gång. All annan kod läser härifrån och aldrig från rådatan.
/// </summary>
public record Round(
    DateTime Date,
    string ClubName,
    string CourseName,
    int HolesPlayed,
    double? HcpResult,
    int? Points,
    int Pcc,
    double? PlayingHcp,
    double? AdjustedHcp,
    int? Par,
    string? Tee,
    string? MarkerName,
    IReadOnlyList<Hole> Holes)
{
    /// <summary>Rundan räknas till handicap: Min Golf har räknat fram ett handicapresultat.</summary>
    public bool CountsForHandicap => HcpResult.HasValue;

    /// <summary>Alla spelade hål har slag. Rundor som registrerats med bara poäng har det inte.</summary>
    public bool HolesRegistered => HolesPlayed > 0 && Holes.Count(h => h.Brutto.HasValue) == HolesPlayed;

    public int? Strokes => HolesRegistered ? Holes.Sum(h => h.Brutto) : null;
    public int? StrokesOverPar => HolesRegistered ? Holes.Sum(h => h.Brutto - h.Par) : null;

    public string Course => $"{ClubName} {CourseName}".Trim();

    /// <summary>Tolkar en runda ur Min Golfs JSON. Null om den saknar datum eller inte går att tolka.</summary>
    public static Round? FromMinGolf(JObject s)
    {
        if (s["date"] is not { Type: JTokenType.Date or JTokenType.String } date) return null;
        try { return Parse(s, date); }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { return null; }
    }

    private static Round Parse(JObject s, JToken date)
    {
        var calculated = s["isCalculated"]?.Type == JTokenType.Boolean && (bool)s["isCalculated"]!;
        return new Round(
            Date: (DateTime)date,
            ClubName: Str(s["clubName"]) ?? "",
            CourseName: Str(s["courseName"]) ?? "",
            HolesPlayed: Int(s["numberOfHolesPlayed"]) ?? 0,
            HcpResult: calculated ? Num(s["hcp"]) : null,
            Points: Int(s["points"]),
            Pcc: Int(s["pcc"]) ?? 0,
            PlayingHcp: Num(s["playingHcp"]),
            AdjustedHcp: Num(s["adjustedHcp"]),
            Par: Int(s["par"]),
            Tee: Str(s["tee"]),
            MarkerName: Str(s["markerName"]),
            // Slag saknas (null, "" eller 0) när rundan registrerats med bara totalpoäng.
            Holes: (s["holes"] as JArray)?.OfType<JObject>()
                .Select(h => new Hole(Int(h["number"]) ?? 0, Int(h["par"]) ?? 0, Int(h["brutto"]) is > 0 and var b ? b : null))
                .ToList() ?? []);
    }

    private static double? Num(JToken? t) => t?.Type switch
    {
        JTokenType.Integer or JTokenType.Float => (double)t,
        JTokenType.String when double.TryParse((string?)t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) => v,
        _ => null,
    };

    private static int? Int(JToken? t) => Num(t) is { } v ? (int)Math.Round(v) : null;

    private static string? Str(JToken? t) => t?.Type switch
    {
        null or JTokenType.Null or JTokenType.Undefined => null,
        JTokenType.String => (string?)t,
        _ => t.ToString(),
    };
}
