using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace backend.MinGolf;

/// <summary>Golf-id i formatet YYMMDD-NNN.</summary>
public static partial class GolfId
{
    [GeneratedRegex(@"^\d{6}-?\d{3}$")]
    private static partial Regex Format();

    /// <summary>Golf-id med bindestreck, eller null om formatet är fel.</summary>
    public static string? Normalize(string? golfId)
    {
        golfId = golfId?.Trim();
        if (golfId is null || !Format().IsMatch(golfId)) return null;
        return golfId.Contains('-') ? golfId : golfId.Insert(6, "-");
    }

    /// <summary>Spelarens id i databasen: en saltad hash, så att golf-id inte sparas i klartext.</summary>
    public static string Hash(string normalizedGolfId, string salt) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(normalizedGolfId + salt)));
}
