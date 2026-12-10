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
    /// </summary>
    public static class HasseGreeting
    {
        private static readonly CultureInfo Sv = new("sv-SE");

        private record Played(DateTime Date, string Course, int Brutto, int Par)
        {
            public int OverPar => Brutto - Par;
        }

        /// <param name="scores">Råa rundor från Min Golf.</param>
        /// <param name="firstName">Spelarens förnamn, eller null.</param>
        /// <returns>Markdown för chatten, och en kort sammanfattning som modellen får veta om.</returns>
        public static (string Markdown, string Summary) Build(JArray scores, string firstName)
        {
            var rounds = CompleteRounds(scores);
            var sb = new StringBuilder();
            sb.AppendLine(string.IsNullOrWhiteSpace(firstName) ? "Hej! Hasse här." : $"Hej {firstName}! Hasse här.");
            sb.AppendLine();

            string summary;
            if (rounds.Count < 3)
            {
                sb.AppendLine("Jag hittar knappt några kompletta 18-hålsrundor att räkna på. " +
                              "Det är svårt att såga någon som inte spelar. Gå ut och spela, så har vi något att prata om.");
                summary = $"Only {rounds.Count} complete 18-hole rounds found, no trend given.";
            }
            else
            {
                var last = rounds.Take(10).ToList();
                var prev = rounds.Skip(10).Take(10).ToList();
                var avgLast = last.Average(r => r.OverPar);
                var best = last.OrderBy(r => r.OverPar).ThenByDescending(r => r.Date).First();
                var worst = last.OrderByDescending(r => r.OverPar).ThenByDescending(r => r.Date).First();

                sb.Append($"Jag har gått igenom dina senaste {last.Count} rundor " +
                          $"({Day(last.Last().Date)} – {Day(last.First().Date)}). " +
                          $"Du har gått på **{Signed(avgLast)}** över par i snitt");

                if (prev.Count >= 5)
                {
                    var avgPrev = prev.Average(r => r.OverPar);
                    var diff = avgLast - avgPrev;
                    sb.Append($", mot **{Signed(avgPrev)}** rundorna innan. ");
                    sb.AppendLine(diff <= -1 ? Pick(Better) : diff >= 1 ? Pick(Worse) : Pick(Same));
                }
                else
                {
                    sb.AppendLine(". För få rundor innan dess för att se någon trend, så jag får vänta med domen.");
                }

                sb.AppendLine();
                sb.AppendLine($"Bästa rundan var **{best.Brutto}** ({Signed(best.OverPar)}) på {best.Course} den {Day(best.Date)}, " +
                              $"sämsta **{worst.Brutto}** ({Signed(worst.OverPar)}) på {worst.Course} den {Day(worst.Date)}.");

                // Handicapindex nu, och som det var innan de här rundorna (samma regler som calcHcp i frontend).
                var differentials = Differentials(scores);
                var hcpNew = HcpIndex(differentials);
                var hcpOld = HcpIndex(differentials.Where(d => d.Date < last.Last().Date).ToList());
                if (hcpOld.HasValue && hcpNew.HasValue)
                {
                    sb.Append($"Handicapet har gått från **{hcpOld.Value.ToString("0.0", Sv)}** till **{hcpNew.Value.ToString("0.0", Sv)}**. ");
                    sb.AppendLine(hcpNew < hcpOld - 0.05 ? "Det får man ändå kalla framsteg."
                        : hcpNew > hcpOld + 0.05 ? "Åt fel håll, men det visste du nog redan."
                        : "Det står still, precis som ungdomen i kön till rangen.");
                }

                summary =
                    FormattableString.Invariant($"Last {last.Count} complete 18-hole rounds: avg {avgLast:+0.0;-0.0} over par") +
                    (prev.Count >= 5 ? FormattableString.Invariant($" (previous {prev.Count}: {prev.Average(r => r.OverPar):+0.0;-0.0})") : "") +
                    FormattableString.Invariant($"; best {best.Brutto} at {best.Course} {best.Date:yyyy-MM-dd}; worst {worst.Brutto} at {worst.Course} {worst.Date:yyyy-MM-dd}") +
                    (hcpOld.HasValue && hcpNew.HasValue ? FormattableString.Invariant($"; handicap {hcpOld:0.0} -> {hcpNew:0.0}") : "") + ".";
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

        private static string Signed(double v) => (v > 0 ? "+" : "") + v.ToString("0.0", Sv);
        private static string Signed(int v) => v > 0 ? $"+{v}" : v.ToString();
        private static string Day(DateTime d) => d.ToString("d MMMM yyyy", Sv);

        /// <summary>Handicapresultat (fältet "hcp") för rundor som räknas till handicap, nyaste först.</summary>
        private static List<(DateTime Date, double Diff)> Differentials(JArray scores) =>
            scores.OfType<JObject>()
                .Where(s => s["date"]?.Type == JTokenType.Date &&
                            (bool?)s["isCalculated"] == true &&
                            s["hcp"]?.Type is JTokenType.Float or JTokenType.Integer)
                .Select(s => ((DateTime)s["date"], (double)s["hcp"]))
                .OrderByDescending(d => d.Item1)
                .ToList();

        /// <summary>
        /// WHS-index: snitt av de bästa resultaten bland de 20 senaste, med samma tabell och
        /// justering som getHcpCondition i docs/index.html. Null om det inte finns några rundor.
        /// </summary>
        private static double? HcpIndex(List<(DateTime Date, double Diff)> newestFirst)
        {
            var recent = newestFirst.Take(20).Select(d => Math.Round(d.Diff, 1, MidpointRounding.AwayFromZero)).ToList();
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

        /// <summary>18-hålsrundor där alla hål har registrerade slag, nyaste först.</summary>
        private static List<Played> CompleteRounds(JArray scores)
        {
            var list = new List<Played>();
            foreach (var s in scores.OfType<JObject>())
            {
                try
                {
                    if (s["date"]?.Type != JTokenType.Date) continue;
                    if ((int?)s["numberOfHolesPlayed"] != 18 || s["holes"] is not JArray holes) continue;
                    var played = holes.OfType<JObject>()
                        .Where(h => (int?)h["brutto"] > 0 && (int?)h["par"] > 0).ToList();
                    if (played.Count != 18) continue;

                    var club = ShortClub((string)s["clubName"]);
                    var course = (string)s["courseName"];
                    list.Add(new Played(
                        (DateTime)s["date"],
                        string.IsNullOrWhiteSpace(course) ? club : $"{club} {course}",
                        played.Sum(h => (int)h["brutto"]),
                        played.Sum(h => (int)h["par"])));
                }
                catch
                {
                    // En trasig runda ska inte stoppa hälsningen.
                }
            }
            return list.OrderByDescending(r => r.Date).ToList();
        }

        private static string ShortClub(string club) =>
            string.IsNullOrWhiteSpace(club) ? "" : club.Replace("Golfklubb", "GK").Trim();
    }
}
