using System.Buffers.Text;
using System.Text;
using Newtonsoft.Json.Linq;

namespace backend.MinGolf;

/// <summary>Det vi läser ur Min Golfs personToken (en JWT).</summary>
public record PersonToken(string Gender, string? FirstName, string? LastName)
{
    // Claim-namnen är inte verifierade, så vanliga varianter provas i tur och ordning.
    private static readonly string[] FirstNameClaims = ["firstName", "firstname", "given_name", "givenName"];
    private static readonly string[] LastNameClaims = ["lastName", "lastname", "family_name", "familyName", "surname"];
    private static readonly string[] FullNameClaims = ["name", "fullName", "fullname"];

    public static PersonToken Read(string? jwt)
    {
        try
        {
            var claims = JObject.Parse(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(jwt!.Split('.')[1])));
            var first = Claim(claims, FirstNameClaims);
            var last = Claim(claims, LastNameClaims);

            // Finns bara ett helt namn: första ordet är förnamnet, resten efternamnet.
            if ((first is null || last is null) && Claim(claims, FullNameClaims) is { } full)
            {
                var words = full.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                first ??= words[0];
                last ??= words.Length > 1 ? words[1] : null;
            }
            return new((string?)claims["gender"] ?? "", Capitalize(first), Capitalize(last));
        }
        catch
        {
            return new("", null, null);
        }
    }

    private static string? Claim(JObject claims, string[] keys) =>
        keys.Select(k => claims[k])
            .Where(t => t?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)t))
            .Select(t => ((string)t!).Trim())
            .FirstOrDefault();

    /// <summary>"ERIK" och "erik" blir "Erik"; "anna-carin" blir "Anna-Carin".</summary>
    private static string? Capitalize(string? name) => name is null ? null :
        string.Join(' ', name.Split(' ').Select(word => string.Join('-', word.Split('-')
            .Select(part => part.Length == 0 ? part : char.ToUpper(part[0]) + part[1..].ToLower()))));
}
