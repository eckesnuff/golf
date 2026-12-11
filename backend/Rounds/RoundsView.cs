namespace backend.Rounds;

/// <summary>Allt som rundlistan i webben visar. Webben räknar ingenting själv.</summary>
public record RoundsView(
    double? Index,
    int Uncalculated,
    DateTime? LastSynced,
    IReadOnlyList<RoundsView.Row> Rounds,
    IReadOnlyList<Handicap.YearStat> Years,
    IReadOnlyList<RoundsView.CourseOption> Courses)
{
    /// <param name="Counts">Resultatet räknas till handicapindex.</param>
    /// <param name="Recent">Rundan är bland de 20 senaste.</param>
    /// <param name="Manual">En tänkt runda som spelaren lagt till.</param>
    public record Row(string Date, string Course, int Holes, int? Points, double Hcp, int Pcc,
        bool Counts = false, bool Recent = false, bool Manual = false);

    public record CourseOption(int Id, string Name, int PlayingHcp);

    public record ManualRound(int CourseId, int Score);

    /// <param name="rounds">Alla spelarens rundor, nyaste först.</param>
    /// <param name="manual">Tänkta rundor, i den ordning de lades till.</param>
    public static RoundsView Build(IReadOnlyList<Round> rounds, bool male, DateTime? lastSynced,
        IReadOnlyList<ManualRound>? manual = null)
    {
        var rows = rounds.Where(r => r.CountsForHandicap)
            .Select(r => new Row(r.Date.ToString("yyyy-MM-dd"), r.Course, r.HolesPlayed, r.Points, r.HcpResult!.Value, r.Pcc))
            .ToList();
        var courses = global::backend.Rounds.Courses.For(male).ToList();

        // Varje tänkt runda läggs först, och räknas med handicapet som gällde när den lades till.
        foreach (var m in manual ?? [])
        {
            if (courses.FirstOrDefault(c => c.Id == m.CourseId) is not { } course) continue;
            var (hcp, points) = Handicap.Manual(m.Score, course, IndexOf(rows) ?? 0);
            rows.Insert(0, new Row("Manuell", course.Name, 18, points, hcp, 0, Manual: true));
        }

        var handicap = Handicap.Calculate(rows.Select(r => r.Hcp).ToList());
        return new RoundsView(
            handicap.Index,
            rounds.Count(r => !r.CountsForHandicap),
            lastSynced,
            rows.Select((r, i) => r with { Counts = handicap.Counting.Contains(i), Recent = i < 20 }).ToList(),
            Handicap.PerYear(rounds.Where(r => r.CountsForHandicap).Select(r => (r.Date, r.HcpResult!.Value))),
            courses.Select(c => new CourseOption(c.Id, c.Name, Handicap.PlayingHcp(handicap.Index ?? 0, c))).ToList());
    }

    private static double? IndexOf(List<Row> rows) => Handicap.Calculate(rows.Select(r => r.Hcp).ToList()).Index;
}
