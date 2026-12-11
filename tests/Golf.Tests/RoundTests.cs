using backend.Rounds;
using Newtonsoft.Json.Linq;

namespace Golf.Tests;

public class RoundTests
{
    private static JObject Score(string brutto, bool calculated = true, string id = "1", string date = "2026-08-01T10:00:00") =>
        JObject.Parse($$"""
        {
          "id": "{{id}}", "date": "{{date}}", "clubName": "Kalmar Golfklubb", "courseName": "Nya Banan",
          "isCalculated": {{(calculated ? "true" : "false")}}, "hcp": 5.3, "points": 34, "pcc": 0,
          "numberOfHolesPlayed": 2, "markerName": "Bengt",
          "holes": [ { "number": 1, "par": 4, "brutto": {{brutto}} }, { "number": 2, "par": 3, "brutto": 3 } ]
        }
        """);

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("0")]
    public void Missing_strokes_become_null_and_the_round_still_counts(string brutto)
    {
        var round = Round.FromMinGolf(Score(brutto))!;

        Assert.Null(round.Holes[0].Brutto);
        Assert.False(round.HolesRegistered);
        Assert.Null(round.Strokes);
        Assert.True(round.CountsForHandicap);
        Assert.Equal(5.3, round.HcpResult);
        Assert.Equal(34, round.Points);
    }

    [Fact]
    public void A_fully_registered_round_has_strokes_and_strokes_over_par()
    {
        var round = Round.FromMinGolf(Score("5"))!;

        Assert.True(round.HolesRegistered);
        Assert.Equal(8, round.Strokes);
        Assert.Equal(1, round.StrokesOverPar);
        Assert.Equal("Kalmar Golfklubb Nya Banan", round.Course);
    }

    [Fact]
    public void A_round_not_calculated_by_min_golf_does_not_count()
    {
        var round = Round.FromMinGolf(Score("5", calculated: false))!;

        Assert.False(round.CountsForHandicap);
        Assert.Null(round.HcpResult);
    }

    [Fact]
    public void Merge_prefers_fetched_rounds_and_keeps_the_rest()
    {
        var stored = new JArray(Score("4", id: "a"), Score("4", id: "b"));
        var fetched = new[] { Score("6", id: "b"), Score("5", id: "c") };

        var merged = RoundStore.Merge(stored, fetched);

        Assert.Equal(["b", "c", "a"], merged.Select(s => (string)s["id"]!));
        Assert.Equal(6, (int)merged[0]["holes"]![0]!["brutto"]!);
    }

    [Fact]
    public void Rounds_view_marks_counting_rounds_and_adds_manual_rounds_first()
    {
        var rounds = Enumerable.Range(0, 25)
            .Select(i => Round.FromMinGolf(Score("4", id: $"{i}", date: $"{new DateTime(2026, 1, 1).AddDays(i * 7):yyyy-MM-dd}T10:00:00"))!)
            .OrderByDescending(r => r.Date).ToList();

        var view = RoundsView.Build(rounds, male: true, lastSynced: null, [new(CourseId: 2, Score: 40)]);

        Assert.True(view.Rounds[0].Manual);
        Assert.Equal(26, view.Rounds.Count);
        Assert.Equal(8, view.Rounds.Count(r => r.Counts));
        Assert.Equal(20, view.Rounds.Count(r => r.Recent));
        Assert.DoesNotContain(view.Years, y => y.Year < 2026);
    }
}

public class BrokenDataTests
{
    [Fact]
    public void A_round_with_an_unreadable_date_is_skipped()
    {
        Assert.Null(Round.FromMinGolf(JObject.Parse("""{ "date": "inte ett datum" }""")));
        Assert.Null(Round.FromMinGolf(JObject.Parse("""{ "clubName": "utan datum" }""")));
    }
}
