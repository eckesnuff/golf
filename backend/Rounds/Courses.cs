namespace backend.Rounds;

public record Course(int Id, string Name, bool Male, double Slope, double CourseRating, int Par);

/// <summary>Banorna som går att välja för en tänkt runda ("Lägg till").</summary>
public static class Courses
{
    public static readonly IReadOnlyList<Course> All =
    [
        new(1, "Kalmar GK - Gamla (Gul)", true, 140, 72.3, 72),
        new(2, "Kalmar GK - Nya (Gul)", true, 132, 69.3, 71),
        new(3, "Kalmar GK - Gamla (Vit)", true, 143, 73.7, 72),
        new(4, "Kalmar GK - Nya (Vit)", true, 139, 70.8, 71),
        new(5, "Kalmar GK - Gamla (Röd)", true, 131, 67.9, 72),
        new(6, "Kalmar GK - Nya (Röd)", true, 124, 65.5, 71),
        new(7, "Västervik GK (Gul)", true, 131, 71.1, 72),
        new(8, "PGA SC (56)", true, 142, 71.3, 72),
        new(9, "PGA TC (54)", true, 136, 70.4, 72),
        new(10, "Emporda Forest (Gul)", true, 138, 71.4, 72),
        new(11, "Emporda Links (Gul)", true, 135, 72.1, 71),
        new(12, "Carlskrona GK (Gul)", true, 129, 69.7, 70),
        new(13, "Karlshamn GK Gamla (Gul)", true, 133, 70.7, 72),
        new(14, "Karlshamn GK Nya (Gul)", true, 133, 71.3, 72),
        new(15, "Ronneby (Gul)", true, 129, 69.6, 70),

        new(101, "Kalmar GK - Gamla (Röd)", false, 134, 73.2, 72),
        new(102, "Kalmar GK - Nya (Röd)", false, 128, 70.3, 71),
        new(103, "Kalmar GK - Gamla (Gul)", false, 145, 78.6, 72),
        new(104, "Kalmar GK - Nya (Gul)", false, 138, 75.2, 71),
        new(105, "Kalmar GK - Gamla (Blå)", false, 140, 76.1, 72),
        new(106, "Kalmar GK - Nya (Blå)", false, 133, 72.7, 71),
        new(107, "Västervik GK (Röd)", false, 129, 71.3, 72),
        new(108, "Carlskrona GK (Röd)", false, 124, 70.25, 70),
        new(109, "Karlshamn GK Gamla (Röd)", false, 126, 71, 72),
        new(110, "Karlshamn GK Nya (Röd)", false, 132, 71.7, 72),
        new(111, "Ronneby (Röd)", false, 126, 70.9, 70),
    ];

    public static IEnumerable<Course> For(bool male) => All.Where(c => c.Male == male);
}
