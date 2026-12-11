using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace backend.MinGolf;

/// <summary>Golf-id i formatet YYMMDD-NNN. Det är också spelarens id i databasen.</summary>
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

    /// <summary>
    /// Id:t som dokumenten hade innan golf-id användes (saltad MD5). Behövs bara för att flytta
    /// gamla dokument vid inloggning; kan tas bort när alla aktiva spelare har loggat in en gång.
    /// </summary>
    public static string LegacyId(string golfId, string salt) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(golfId + salt)));
}
