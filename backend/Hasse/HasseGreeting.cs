using System.Globalization;
using System.Text;
using backend.Rounds;

namespace backend.Hasse;

/// <summary>
/// Hasses första meddelande i chatten. Räknas fram med kod, utan AI.
/// Trenden bygger på handicapresultatet, som finns även för rundor som registrerats med bara poäng.
/// </summary>
public static class HasseGreeting
{
    private static readonly CultureInfo Sv = new("sv-SE");

    /// <param name="rounds">Alla spelarens rundor, nyaste först.</param>
    /// <returns>Markdown för chatten, och en kort sammanfattning som Hasse får veta om.</returns>
    public static (string Markdown, string Summary) Build(IReadOnlyList<Round> rounds, string? firstName)
    {
        var counted = rounds.Where(r => r.CountsForHandicap).ToList();
        var sb = new StringBuilder();
        sb.AppendLine(string.IsNullOrWhiteSpace(firstName) ? "Hej! Hasse här." : $"Hej {firstName}! Hasse här.");
        sb.AppendLine();

        string summary;
        if (counted.Count < 3)
        {
            sb.AppendLine("Jag hittar knappt några rundor att räkna på. " +
                          "Det är svårt att såga någon som inte spelar. Gå ut och spela, så har vi något att prata om.");
            summary = FormattableString.Invariant($"Only {counted.Count} handicap rounds found, no trend given.");
        }
        else
        {
            var last = counted.Take(10).ToList();
            var prev = counted.Skip(10).Take(10).ToList();
            var avgLast = last.Average(Diff);
            var best = last.OrderBy(Diff).ThenByDescending(r => r.Date).First();
            var worst = last.OrderByDescending(Diff).ThenByDescending(r => r.Date).First();

            sb.Append($"Jag har gått igenom dina senaste {last.Count} rundor " +
                      $"({Day(last[^1].Date)} – {Day(last[0].Date)}). " +
                      $"Du har spelat på ett handicapresultat på **{Num(avgLast)}** i snitt");
            if (prev.Count >= 5)
            {
                var change = avgLast - prev.Average(Diff);
                sb.Append($", mot **{Num(prev.Average(Diff))}** rundorna innan. ");
                sb.AppendLine(Pick(change <= -1 ? Better : change >= 1 ? Worse : Same));
            }
            else
            {
                sb.AppendLine(". För få rundor innan dess för att se någon trend, så jag får vänta med domen.");
            }

            sb.AppendLine();
            sb.AppendLine($"Bästa rundan var på {Short(best.Course)} den {Day(best.Date)}, {Describe(best)}. " +
                          $"Sämsta på {Short(worst.Course)} den {Day(worst.Date)}, {Describe(worst)}.");

            // Handicapindex nu, och som det var innan de här rundorna.
            var hcpNew = Handicap.Calculate(counted.Select(Diff).ToList()).Index;
            var hcpOld = Handicap.Calculate(counted.Where(r => r.Date < last[^1].Date).Select(Diff).ToList()).Index;
            if (hcpOld is { } o && hcpNew is { } n)
            {
                sb.Append($"Handicapet har gått från **{Num(o)}** till **{Num(n)}**. ");
                sb.AppendLine(n < o - 0.05 ? "Det får man ändå kalla framsteg."
                    : n > o + 0.05 ? "Åt fel håll, men det visste du nog redan."
                    : "Det står still, precis som ungdomen i kön till rangen.");
            }

            summary =
                FormattableString.Invariant($"Last {last.Count} handicap rounds: avg handicap result {avgLast:0.0}") +
                (prev.Count >= 5 ? FormattableString.Invariant($" (previous {prev.Count}: {prev.Average(Diff):0.0})") : "") +
                FormattableString.Invariant($"; best round {best.Course} {best.Date:yyyy-MM-dd} (result {Diff(best):0.0})") +
                FormattableString.Invariant($"; worst {worst.Course} {worst.Date:yyyy-MM-dd} (result {Diff(worst):0.0})") +
                (hcpOld.HasValue && hcpNew.HasValue ? FormattableString.Invariant($"; handicap index {hcpOld:0.0} -> {hcpNew:0.0}") : "") + ".";
        }

        sb.AppendLine();
        sb.AppendLine("Fråga mig vad du vill om din golf, till exempel:");
        sb.AppendLine("- Vilket hål borde jag träna mest på?");
        sb.AppendLine("- Med vem spelar jag bäst?");
        sb.AppendLine("- Hur går det på korthålen jämfört med långhålen?");
        sb.AppendLine("- Vilken är min bästa runda genom tiderna?");
        sb.AppendLine();
        sb.AppendLine("Och fråga gärna om vädret och vinden. Då får du höra vad jag tycker om den ursäkten.");

        return (sb.ToString().Trim(), summary);
    }

    private static double Diff(Round r) => r.HcpResult!.Value;

    private static string Describe(Round r)
    {
        var parts = new List<string> { $"handicapresultat **{Num(Diff(r))}**" };
        if (r.Points is { } points) parts.Add($"{points} poäng");
        if (r.Strokes is { } strokes) parts.Add($"{strokes} slag ({Signed(r.StrokesOverPar!.Value)})");
        return string.Join(", ", parts);
    }

    private static readonly string[] Better =
    [
        "Det går åt rätt håll. Jag är nästan imponerad, men bara nästan.",
        "Bättre. Säg inget till någon, men det märks.",
    ];
    private static readonly string[] Worse =
    [
        "Det går åt fel håll. Vi behöver prata om det, och nej, det var inte vinden.",
        "Sämre. Jag har sett ungdomar på rangen med bättre utveckling, och det säger inte lite.",
    ];
    private static readonly string[] Same =
    [
        "Stabilt. Lika förutsägbart som en ungdom som skriker i någons backswing.",
        "Ingen förändring att tala om. Varken bättre eller sämre, bara samma gamla du.",
    ];

    private static string Pick(string[] options) => options[Random.Shared.Next(options.Length)];
    private static string Num(double v) => v.ToString("0.0", Sv);
    private static string Signed(int v) => v > 0 ? $"+{v}" : v.ToString();
    private static string Day(DateTime d) => d.ToString("d MMMM yyyy", Sv);
    private static string Short(string course) => course.Replace("Golfklubb", "GK");
}
