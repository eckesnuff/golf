using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Newtonsoft.Json.Linq;

namespace backend.MinGolf;

/// <summary>
/// En inloggning mot Min Golf: token och de cookies Min Golf satte. Hör till en enda spelare
/// och sparas i dennes session, så att rundor kan hämtas senare.
/// </summary>
public record MinGolfLogin(string AccessToken, string PersonToken, string Cookies);

/// <summary>Min Golf godkände inte inloggningen: fel lösenord, eller en inloggning som har gått ut.</summary>
public class MinGolfUnauthorizedException() : Exception("Min Golf godkände inte inloggningen.");

/// <summary>
/// Det enda stället som pratar med Min Golf. Håller inget tillstånd per användare:
/// inloggningen skickas in i varje anrop. HttpClient hanterar inga cookies själv,
/// så att ingen spelares inloggning kan följa med till någon annans anrop.
/// </summary>
public class MinGolfClient(HttpClient http, ILogger<MinGolfClient> log)
{
    private const string LoginUrl = "https://mingolf.golf.se/login/api/Users/Login";
    private const string ScoresUrl = "https://mingolf.golf.se/start/api/persons/scores";
    private const int PageSize = 50;
    private const int MaxPages = 40;

    // Min Golf vill ha egenskaperna som "GolfId" och "Password", inte camelCase.
    private static readonly JsonSerializerOptions AsIs = new();

    public async Task<MinGolfLogin> LoginAsync(string golfId, string password)
    {
        using var response = await http.PostAsJsonAsync(LoginUrl, new { GolfId = golfId, Password = password }, AsIs);
        if ((int)response.StatusCode is >= 400 and < 500) throw new MinGolfUnauthorizedException();
        response.EnsureSuccessStatusCode();

        var json = JObject.Parse(await response.Content.ReadAsStringAsync());
        // Bara "namn=värde" från varje Set-Cookie; attribut som Path och Expires behövs inte.
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var setCookies)
            ? string.Join("; ", setCookies.Select(c => c.Split(';')[0].Trim()))
            : "";
        return new((string?)json["accessToken"] ?? "", (string?)json["personToken"] ?? "", cookies);
    }

    /// <summary>
    /// Spelarens rundor i rådata. Med <paramref name="newerThan"/> slutar vi bläddra
    /// när en sida innehåller rundor vi redan har.
    /// </summary>
    public async Task<List<JObject>> FetchScoresAsync(MinGolfLogin login, DateTime? newerThan)
    {
        var scores = new List<JObject>();
        for (var page = 0; page < MaxPages; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ScoresUrl}?offset={page * PageSize}");
            if (login.AccessToken.Length > 0)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
            if (login.Cookies.Length > 0)
                request.Headers.Add("Cookie", login.Cookies);

            using var response = await http.SendAsync(request);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                log.LogWarning("Min Golf nekade hämtning av rundor: {Status}, token {HasToken}, cookies {Cookies}",
                    (int)response.StatusCode, login.AccessToken.Length > 0,
                    string.Join(", ", login.Cookies.Split("; ").Select(c => c.Split('=')[0])));
                throw new MinGolfUnauthorizedException();
            }
            response.EnsureSuccessStatusCode();

            var batch = (JObject.Parse(await response.Content.ReadAsStringAsync())["scores"] as JArray)?
                .OfType<JObject>().ToList() ?? [];
            scores.AddRange(batch);

            if (batch.Count < PageSize) break;
            if (newerThan.HasValue && batch.Any(s => (DateTime?)s["date"] <= newerThan)) break;
        }
        return scores;
    }
}
