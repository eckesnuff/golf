using backend.Rounds;

namespace Golf.Tests;

public class HandicapTests
{
    [Theory]
    // antal rundor, hur många som räknas, justering: samma tabell som den gamla getHcpCondition i webben
    [InlineData(20, 8, 0)]
    [InlineData(19, 7, 0)]
    [InlineData(17, 6, 0)]
    [InlineData(15, 5, 0)]
    [InlineData(12, 4, 0)]
    [InlineData(9, 3, 0)]
    [InlineData(7, 2, 0)]
    [InlineData(6, 2, -1)]
    [InlineData(5, 1, 0)]
    [InlineData(4, 1, -1)]
    [InlineData(3, 1, -2)]
    public void Uses_the_whs_table_for_few_rounds(int rounds, int counting, double adjustment)
    {
        // Resultat 1, 2, 3 … så att de bästa är de lägsta talen.
        var results = Enumerable.Range(1, rounds).Select(i => (double)i).ToList();

        var handicap = Handicap.Calculate(results);

        Assert.Equal(counting, handicap.Counting.Count);
        Assert.Equal(Handicap.Round1(Enumerable.Range(1, counting).Average() + adjustment), handicap.Index);
    }

    [Fact]
    public void Only_the_20_latest_rounds_count()
    {
        // 20 dåliga rundor först (nyast), sedan 10 fantastiska som är för gamla för att räknas.
        var results = Enumerable.Repeat(10.0, 20).Concat(Enumerable.Repeat(0.0, 10)).ToList();

        var handicap = Handicap.Calculate(results);

        Assert.Equal(10.0, handicap.Index);
        Assert.All(handicap.Counting, i => Assert.True(i < 20));
    }

    [Fact]
    public void Each_result_is_rounded_before_the_average_like_the_old_web_page()
    {
        // 3,45 + 3,45 avrundas till 3,5 + 3,5 innan snittet: 3,5 (inte 3,45 → 3,5 ändå, men 3,44 → 3,4)
        Assert.Equal(3.4, Handicap.Calculate([3.44, 3.44, 3.44, 3.44, 3.44, 3.44, 3.44, 3.44, 3.44, 3.44]).Index);
        Assert.Equal(3.5, Handicap.Calculate([3.45, 3.45, 3.45, 3.45, 3.45, 3.45, 3.45, 3.45, 3.45, 3.45]).Index);
    }

    [Theory]
    [InlineData(2.25, 2.3)]
    [InlineData(-0.05, 0.0)]  // som JavaScripts Math.round: halvor avrundas uppåt
    [InlineData(-0.06, -0.1)]
    public void Rounds_halves_up_like_javascript(double value, double expected) =>
        Assert.Equal(expected, Handicap.Round1(value));

    [Fact]
    public void Manual_round_from_points_and_from_strokes()
    {
        var course = new Course(2, "Kalmar GK - Nya (Gul)", true, 132, 69.3, 71);

        // Spelhandicap: 3,5 × 132/113 + (69,3 − 71) = 2,39 → 2
        Assert.Equal(2, Handicap.PlayingHcp(3.5, course));

        // 36 poäng = 73 slag; 113/132 × (73 − 69,3) = 3,17
        var (fromPoints, points) = Handicap.Manual(36, course, 3.5);
        Assert.Equal(36, points);
        Assert.Equal(3.17, fromPoints, 2);

        // 73 slag brutto ger samma sak
        var (fromStrokes, pointsFromStrokes) = Handicap.Manual(73, course, 3.5);
        Assert.Equal(fromPoints, fromStrokes, 6);
        Assert.Equal(36, pointsFromStrokes);
    }

    [Fact]
    public void Year_stats_have_average_and_median_per_year()
    {
        var stats = Handicap.PerYear([
            (new DateTime(2025, 5, 1), 10.0), (new DateTime(2025, 6, 1), 8.0), (new DateTime(2025, 7, 1), 3.0),
            (new DateTime(2026, 5, 1), 4.0), (new DateTime(2026, 6, 1), 6.0),
        ]);

        Assert.Equal([new(2025, 7.0, 8.0), new(2026, 5.0, 5.0)], stats);
    }
}
