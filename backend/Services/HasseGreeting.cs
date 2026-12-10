using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace backend.Services
{
    /// <summary>
    /// Hasses första meddelande i chatten. Räknas fram med kod vid inloggning, ingen AI.
    ///
    /// Trenden bygger på handicapresultatet ("hcp" på rundan), som finns för alla rundor som räknas
    /// till handicap, även de som registrerats med bara totalpoäng och alltså saknar hålscorer.
    /// Antal slag visas bara för rundor där alla hål har registrerade slag.
    /// </summary>
    public static class HasseGreeting
    {
        private static readonly CultureInfo Sv = new("sv-SE");

        private record Played(DateTime Date, string Course, double Diff, int? Points, int? Brutto, int? OverPar);

        /// <param name="scores">Råa rundor från Min Golf.</param>
        /// <param name="firstName">Spelarens förnamn, eller null.</param>
        /// <returns>Markdown för chatten, och en kort sammanfattning som modellen får veta om.</returns>
        public static (string Markdown, string Summary) Build(JArray scores, string firstName)
        {
            var rounds = CalculatedRounds(scores);
            var sb = new StringBuilder();
            sb.AppendLine(string.IsNullOrWhiteSpace(firstName) ? "Hej! Hasse här." : $"Hej {firstName}! Hasse här.");
            sb.AppendLine();

            string summary;
            if (rounds.Count < 3)
            {
                sb.AppendLine("Jag hittar knappt några rundor att räkna på. " +
                              "Det är svårt att såga någon som inte spelar. Gå ut och spela, så har vi något att prata om.");
                summary = FormattableString.Invariant($"Only {rounds.Count} handicap rounds found, no trend given.");
            }
            else
            {
                var last = rounds.Take(10).ToList();
                var prev = rounds.Skip(10).Take(10).ToList();
                var avgLast = last.Average(r => r.Diff);
                var best = last.OrderBy(r => r.Diff).ThenByDescending(r => r.Date).First();
                var worst = last.OrderByDescending(r => r.Diff).ThenByDescending(r => r.Date).First();

                sb.Append($"Jag har gått igenom dina senaste {last.Count} rundor " +
                          $"({Day(last.Last().Date)} – {Day(last.First().Date)}). " +
                          $"Du har spelat på ett handicapresultat på **{Num(avgLast)}** i snitt");

                if (prev.Count >= 5)
                {
                    var avgPrev = prev.Average(r => r.Diff);
                    var diff = avgLast - avgPrev;
                    sb.Append($", mot **{Num(avgPrev)}** rundorna innan. ");
                    sb.AppendLine(diff <= -1 ? Pick(Better) : diff >= 1 ? Pick(Worse) : Pick(Same));
                }
                else
                {
                    sb.AppendLine(". För få rundor innan dess för att se någon trend, så jag får vänta med domen.");
                }

                sb.AppendLine();
                sb.AppendLine($"Bästa rundan var på {best.Course} den {Day(best.Date)}, {Describe(best)}. " +
                              $"Sämsta på {worst.Course} den {Day(worst.Date)}, {Describe(worst)}.");

                // Handicapindex nu, och som det var innan de här rundorna (samma regler som calcHcp i frontend).
                var hcpNew = HcpIndex(rounds);
                var hcpOld = HcpIndex(rounds.Where(r => r.Date < last.Last().Date).ToList());
                if (hcpOld.HasValue && hcpNew.HasValue)
                {
                    sb.Append($"Handicapet har gått från **{Num(hcpOld.Value)}** till **{Num(hcpNew.Value)}**. ");
                    sb.AppendLine(hcpNew < hcpOld - 0.05 ? "Det får man ändå kalla framsteg."
                        : hcpNew > hcpOld + 0.05 ? "Åt fel håll, men det visste du nog redan."
                        : "Det står still, precis som ungdomen i kön till rangen.");
                }

                summary =
                    FormattableString.Invariant($"Last {last.Count} handicap rounds: avg handicap result {avgLast:0.0}") +
                    (prev.Count >= 5 ? FormattableString.Invariant($" (previous {prev.Count}: {prev.Average(r => r.Diff):0.0})") : "") +
                    FormattableString.Invariant($"; best round {best.Course} {best.Date:yyyy-MM-dd} (result {best.Diff:0.0}); worst {worst.Course} {worst.Date:yyyy-MM-dd} (result {worst.Diff:0.0})") +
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

        private static string Describe(Played r)
        {
            var parts = new List<string> { $"handicapresultat **{Num(r.Diff)}**" };
            if (r.Points.HasValue) parts.Add($"{r.Points} poäng");
            if (r.Brutto.HasValue) parts.Add($"{r.Brutto} slag ({Signed(r.OverPar.Value)})");
            return string.Join(", ", parts);
        }

        private static readonly string[] Better =
        {
            "Det går åt rätt håll. Jag är nästan imponerad, men bara nästan.",
            "Bättre. Säg inget till någon, men det märks.",
        };
        private static readonly string[] Worse =
        {
            "Det går åt fel håll. Vi behöver prata om det, och nej, det var inte vinden.",
            "Sämre. Jag har sett ungdomar på rangen med bättre utveckling, och det säger inte lite.",
        };
        private static readonly string[] Same =
        {
            "Stabilt. Lika förutsägbart som en ungdom som skriker i någons backswing.",
            "Ingen förändring att tala om. Varken bättre eller sämre, bara samma gamla du.",
        };

        private static string Pick(string[] options) => options[Random.Shared.Next(options.Length)];

        private static string Num(double v) => v.ToString("0.0", Sv);
        private static string Signed(int v) => v > 0 ? $"+{v}" : v.ToString();
        private static string Day(DateTime d) => d.ToString("d MMMM yyyy", Sv);

        /// <summary>
        /// Rundor som räknas till handicap, nyaste först. Slag och över par fylls bara i när
        /// alla spelade hål har registrerade slag; rundor med bara totalpoäng är ändå med.
        /// </summary>
        private static List<Played> CalculatedRounds(JArray scores)
        {
            var list = new List<Played>();
            foreach (var s in scores.OfType<JObject>())
            {
                try
                {
                    if (s["date"]?.Type != JTokenType.Date) continue;
                    if ((bool?)s["isCalculated"] != true) continue;
                    if (s["hcp"]?.Type is not (JTokenType.Float or JTokenType.Integer)) continue;

                    int? brutto = null, overPar = null;
                    var nHoles = (int?)s["numberOfHolesPlayed"] ?? 0;
                    if (s["holes"] is JArray holes)
                    {
                        var played = holes.OfType<JObject>()
                            .Where(h => h["brutto"]?.Type == JTokenType.Integer && (int)h["brutto"] > 0 &&
                                        h["par"]?.Type == JTokenType.Integer && (int)h["par"] > 0)
                            .ToList();
                        if (nHoles > 0 && played.Count == nHoles)
                        {
                            brutto = played.Sum(h => (int)h["brutto"]);
                            overPar = brutto - played.Sum(h => (int)h["par"]);
                        }
                    }

                    var club = ShortClub((string)s["clubName"]);
                    var course = (string)s["courseName"];
                    list.Add(new Played(
                        (DateTime)s["date"],
                        string.IsNullOrWhiteSpace(course) ? club : $"{club} {course}",
                        (double)s["hcp"],
                        s["points"]?.Type == JTokenType.Integer ? (int)s["points"] : null,
                        brutto,
                        overPar));
                }
                catch
                {
                    // En trasig runda ska inte stoppa hälsningen.
                }
            }
            return list.OrderByDescending(r => r.Date).ToList();
        }

        /// <summary>
        /// WHS-index: snitt av de bästa resultaten bland de 20 senaste, med samma tabell och
        /// justering som getHcpCondition i docs/index.html. Null om det inte finns några rundor.
        /// </summary>
        private static double? HcpIndex(List<Played> newestFirst)
        {
            var recent = newestFirst.Take(20).Select(r => Math.Round(r.Diff, 1, MidpointRounding.AwayFromZero)).ToList();
            var n = recent.Count;
            if (n == 0) return null;

            int top; double seed = 0;
            if (n == 20) top = 8;
            else if (n == 19) top = 7;
            else if (n > 16) top = 6;
            else if (n > 14) top = 5;
            else if (n > 11) top = 4;
            else if (n > 8) top = 3;
            else if (n > 6) top = 2;
            else if (n > 5) { top = 2; seed = -1; }
            else { top = 1; seed = n == 4 ? -1 : n < 4 ? -2 : 0; }

            return Math.Round(recent.OrderBy(d => d).Take(top).Average() + seed, 1, MidpointRounding.AwayFromZero);
        }

        private static string ShortClub(string club) =>
            string.IsNullOrWhiteSpace(club) ? "" : club.Replace("Golfklubb", "GK").Trim();
    }
}
