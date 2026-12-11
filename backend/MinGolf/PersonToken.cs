using System.Buffers.Text;
using System.Text;
using Newtonsoft.Json.Linq;

namespace backend.MinGolf;

/// <summary>Det vi läser ur Min Golfs personToken (en JWT).</summary>
public record PersonToken(string Gender, string? FirstName)
{
    // Claim-namnet för förnamn är inte verifierat, så vanliga varianter provas i tur och ordning.
    private static readonly string[] NameClaims =
        ["firstName", "firstname", "given_name", "givenName", "name", "fullName", "fullname"];

    public static PersonToken Read(string? jwt)
    {
        try
        {
            var claims = JObject.Parse(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(jwt!.Split('.')[1])));
            var name = NameClaims.Select(k => claims[k])
                .FirstOrDefault(t => t?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)t));
            return new((string?)claims["gender"] ?? "", name is null ? null : Capitalize(((string)name!).Trim().Split(' ')[0]));
        }
        catch
        {
            return new("", null);
        }
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..].ToLower();
}
