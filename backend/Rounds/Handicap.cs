namespace backend.Rounds;

/// <summary>
/// Handicapregler enligt WHS. Det enda stället där handicap räknas, för både rundlistan och Hasse.
/// </summary>
public static class Handicap
{
    public record Result(double? Index, IReadOnlySet<int> Counting);

    public record YearStat(int Year, double Average, double Median);

    /// <summary>Avrundar till en decimal med halvor uppåt, som JavaScripts Math.round.</summary>
    public static double Round1(double v) => Math.Floor(v * 10 + 0.5) / 10;

    /// <summary>
    /// Handicapindex: snittet av de bästa resultaten bland de 20 senaste, plus justeringen för få rundor.
    /// <paramref name="newestFirst"/> är handicapresultaten med det senaste först.
    /// Counting är positionerna (i listan) för resultaten som räknas.
    /// </summary>
    public static Result Calculate(IReadOnlyList<double> newestFirst)
    {
        var recent = newestFirst.Take(20).Select((hcp, i) => (hcp, i)).ToList();
        if (recent.Count == 0) return new(null, new HashSet<int>());

        var (take, adjustment) = Rule(recent.Count);
        var best = recent.OrderBy(r => r.hcp).Take(take).ToList();
        return new(Round1(best.Average(r => Round1(r.hcp)) + adjustment), best.Select(r => r.i).ToHashSet());
    }

    /// <summary>Hur många av de senaste resultaten som räknas, och justeringen, för n rundor.</summary>
    private static (int Take, double Adjustment) Rule(int n) => n switch
    {
        >= 20 => (8, 0),
        19 => (7, 0),
        >= 17 => (6, 0),
        >= 15 => (5, 0),
        >= 12 => (4, 0),
        >= 9 => (3, 0),
        >= 7 => (2, 0),
        6 => (2, -1),
        5 => (1, 0),
        4 => (1, -1),
        _ => (1, -2),
    };

    /// <summary>Spelhandicap på en bana.</summary>
    public static int PlayingHcp(double index, Course course) =>
        (int)Math.Floor(Round1(index) * (course.Slope / 113) + (course.CourseRating - course.Par) + 0.5);

    /// <summary>
    /// En tänkt runda: poäng (under 50) eller slag brutto, max netto dubbelbogey.
    /// Ger rundans handicapresultat och poäng.
    /// </summary>
    public static (double HcpResult, int Points) Manual(int pointsOrStrokes, Course course, double index)
    {
        var playingHcp = PlayingHcp(index, course);
        var strokes = pointsOrStrokes < 50 ? course.Par + playingHcp - (pointsOrStrokes - 36) : pointsOrStrokes;
        return (113 / course.Slope * (strokes - course.CourseRating), 36 + playingHcp + course.Par - strokes);
    }

    /// <summary>Snitt och median av handicapresultaten per år, äldsta året först.</summary>
    public static List<YearStat> PerYear(IEnumerable<(DateTime Date, double HcpResult)> rounds) =>
        rounds.GroupBy(r => r.Date.Year)
            .OrderBy(g => g.Key)
            .Select(g => new YearStat(g.Key, Round1(g.Average(r => r.HcpResult)), Round1(Median(g.Select(r => r.HcpResult)))))
            .ToList();

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 0 ? (sorted[mid - 1] + sorted[mid]) / 2 : sorted[mid];
    }
}
