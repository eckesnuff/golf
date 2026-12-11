using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.ApplicationInsights;
using Newtonsoft.Json;
using backend.Models;

namespace backend.Services
{
    /// <summary>
    /// Singleton, så tjänsten får inte ha något tillstånd per användare: token skickas in i varje anrop.
    /// </summary>
    public class MyGolfService
    {
        // Utan cookies, så att ingen inloggning kan följa med till en annan användares anrop.
        private static readonly HttpClient Http = new(new SocketsHttpHandler
        {
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        });

        private readonly TelemetryClient telemetry;

        public MyGolfService(TelemetryClient telemetry)
        {
            this.telemetry = telemetry;
        }

        public record LoginTokens(string AccessToken, string PersonToken);

        public async Task<Result<LoginTokens>> Login(Credentials creds)
        {
            try
            {
                if (!creds.UserName.Contains("-"))
                    creds.UserName = creds.UserName.Insert(6, "-");

                var content = new StringContent(
                    JsonConvert.SerializeObject(new { GolfId = creds.UserName, Password = creds.Password }),
                    System.Text.Encoding.UTF8,
                    "application/json");

                using var response = await Http.PostAsync("https://mingolf.golf.se/login/api/Users/Login", content);
                if (!response.IsSuccessStatusCode)
                    return Result.Error($"Felaktigt user/pass: golfid:{creds.UserName}").WithData<LoginTokens>(null);

                dynamic loginResult = JsonConvert.DeserializeObject(await response.Content.ReadAsStringAsync());
                return Result.OK().WithData(new LoginTokens((string)loginResult.accessToken, (string)loginResult.personToken));
            }
            catch (Exception ex)
            {
                telemetry.TrackException(ex);
                return Result.Error(ex.Message).WithData<LoginTokens>(null);
            }
        }

        public async Task<Result<string[]>> GetMyGolfRawData(string accessToken, string latestKnownDate = null)
        {
            try
            {
                var results = new List<string>();
                var offset = 0;
                while (true)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, $"https://mingolf.golf.se/start/api/persons/scores?offset={offset}");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                    using var response = await Http.SendAsync(request);
                    if (!response.IsSuccessStatusCode)
                        return Result.Error($"Kunde inte hämta rundor: {response.ReasonPhrase}").WithData<string[]>(null);

                    var json = await response.Content.ReadAsStringAsync();
                    results.Add(json);

                    dynamic page = JsonConvert.DeserializeObject(json);
                    int totalCount = (int)page.totalCount;
                    if (totalCount < 50) break;

                    if (latestKnownDate != null)
                    {
                        var lastScore = page.scores[totalCount - 1];
                        var lastDateStr = ((DateTime)lastScore.date).ToString("yyyy-MM-dd HH:mm");
                        if (string.Compare(lastDateStr, latestKnownDate) <= 0) break;
                    }

                    offset += 50;
                }
                return Result.OK().WithData(results.ToArray());
            }
            catch (Exception ex)
            {
                telemetry.TrackException(ex);
                return Result.Error(ex.Message).WithData<string[]>(null);
            }
        }
    }
}
