using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.ApplicationInsights;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using backend.Services;
using backend.Models;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Security.Claims;

namespace backend.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class HcpBoardController : ControllerBase
    {
        private readonly MyGolfService myGolfService;
        private readonly TelemetryClient telemetry;
        private readonly IWebHostEnvironment env;
        private readonly Persistence persistence;
        private readonly IConfiguration configuration;
        private readonly MyGolfDataConverter dataConverter;
        private readonly IMemoryCache _cache;

        public HcpBoardController(TelemetryClient telemetry, IWebHostEnvironment env, Persistence persistence, IConfiguration configuration, MyGolfService myGolfService, IMemoryCache cache)
        {
            this.myGolfService = myGolfService;
            this.telemetry = telemetry;
            this.env = env;
            this.persistence = persistence;
            this.configuration = configuration;
            dataConverter = new MyGolfDataConverter(telemetry);
            _cache = cache;
        }
        // GET api/hcpboard
        [HttpGet]
        public async Task<ActionResult<Result>> Get(string userHash)
        {
            var result = await persistence.GetGolferV2Async(userHash);
            if (result == null)
                return NotFound();
            var data = dataConverter.ConvertFromRawScores(result.Scores, result.Gender, result.ObfuscatedGid);
            return Result.OK().WithData(data);
        }

        // POST api/hcpboard
        [HttpPost]
        public async Task<ActionResult<Result>> Post(Credentials creds)
        {
            if (!ModelState.IsValid)
            {
                return Unauthorized(Result.Error("Felaktigt golf-id eller lösenord"));
            }
            var obfuscatedGid=creds.UserName.Substring(0,6);
            telemetry.TrackEvent("user", new Dictionary<string, string>{
                {"id",obfuscatedGid}});

            var loginResult = await myGolfService.Login(creds);
            if (!loginResult.Success)
            {
                return Unauthorized(loginResult);
            }
            var hash=GenerateUniqueId(creds.UserName);
            this.HttpContext.User= new GenericPrincipal(new GenericIdentity(hash),new string[]{"golfer"});

            var existingDoc = await persistence.GetGolferV2Async(hash);
            var latestKnownDate = existingDoc?.Scores?.Count > 0
                ? existingDoc.Scores.Max(s => ((DateTime)s["date"]).ToString("yyyy-MM-dd HH:mm"))
                : null;
            var myGolfData = await myGolfService.GetMyGolfRawData(loginResult.Data.AccessToken, latestKnownDate);

            if (myGolfData.Success)
            {
                var fetchedScores = new JArray();
                var fetchedIds = new HashSet<string>();
                foreach (var pageJson in myGolfData.Data)
                {
                    dynamic page = JsonConvert.DeserializeObject(pageJson);
                    if (page.scores == null) continue;
                    foreach (var score in page.scores)
                    {
                        fetchedIds.Add((string)score.id);
                        fetchedScores.Add(score);
                    }
                }

                // fetched scores win; keep existing only for ids not covered by the fetch
                var mergedScores = new JArray();
                foreach (var s in fetchedScores) mergedScores.Add(s);
                if (existingDoc?.Scores != null)
                    foreach (var s in existingDoc.Scores)
                    {
                        if (!fetchedIds.Contains((string)s["id"]))
                            mergedScores.Add(s);
                    }

                if (mergedScores.Count == 0)
                    return Result.Error("Kunde inte parsa rundor");

                var gender = dataConverter.GetGenderFromToken(loginResult.Data.PersonToken);
                await persistence.SaveGolferV2Async(new GolferDocV2
                {
                    Id = hash,
                    Modified = DateTime.UtcNow,
                    Gender = gender,
                    ObfuscatedGid = obfuscatedGid,
                    Scores = mergedScores
                });
                var convertedResult = dataConverter.ConvertFromRawScores(mergedScores, gender, obfuscatedGid);
                if (!convertedResult.IsValid())
                    return Result.Error("Kunde inte parsa rundor");

                var sessionToken = Guid.NewGuid().ToString("N");
                var (greeting, greetingSummary) = HasseGreeting.Build(
                    mergedScores, dataConverter.GetFirstNameFromToken(loginResult.Data.PersonToken));
                _cache.Set(sessionToken, new GolferSession
                {
                    RoundsJson = BuildRoundsJson(mergedScores),
                    PlayerInfo = BuildPlayerInfo(gender, obfuscatedGid),
                    Greeting = greeting,
                    GreetingSummary = greetingSummary
                },new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(10) });

                var result = Result.OK().WithData(convertedResult);
                result.SessionToken = sessionToken;
                return result;
            }
            else if (existingDoc != null)
            {
                var fallback = dataConverter.ConvertFromRawScores(existingDoc.Scores, existingDoc.Gender, existingDoc.ObfuscatedGid);
                return Result.OK($"Kunde inte hämta från min golf, Rundorna är från {existingDoc.Modified.ToString("d")}").WithData(fallback);
            }
            return myGolfData;

        }

        private static string BuildRoundsJson(JArray scores)
        {
            var result = new JArray();
            foreach (JObject score in scores.OfType<JObject>()
                         .OrderByDescending(s => s["date"]?.Type == JTokenType.Date ? (DateTime)s["date"] : DateTime.MinValue))
            {
                var calculated = (bool?)score["isCalculated"] == true;
                var trimmed = new JObject
                {
                    ["date"]                = score["date"]?.Type == JTokenType.Date ? ((DateTime)score["date"]).ToString("yyyy-MM-dd") : score["date"],
                    ["clubName"]            = score["clubName"],
                    ["courseName"]          = score["courseName"],
                    ["playingHcp"]          = score["playingHcp"],
                    ["adjustedHcp"]         = score["adjustedHcp"],
                    // Handicapresultatet och poängen finns även när rundan registrerats utan hålscorer.
                    ["hcpResult"]           = calculated && score["hcp"]?.Type is JTokenType.Float or JTokenType.Integer ? score["hcp"] : null,
                    ["points"]              = score["points"]?.Type == JTokenType.Integer ? score["points"] : null,
                    ["par"]                 = score["par"],
                    ["tee"]                 = score["tee"],
                    ["numberOfHolesPlayed"] = score["numberOfHolesPlayed"],
                    ["markerName"]          = score["markerName"]
                };

                // Slag kan saknas (null, tomt eller 0) om rundan registrerats med bara totalpoäng.
                // Normalisera till ett heltal > 0 eller null, så att modellen bara har ett fall att hantera.
                var trimmedHoles = new JArray();
                if (score["holes"] is JArray holes)
                    foreach (JObject hole in holes.OfType<JObject>())
                    {
                        int? brutto = hole["brutto"]?.Type == JTokenType.Integer && (int)hole["brutto"] > 0
                            ? (int)hole["brutto"]
                            : int.TryParse(hole["brutto"]?.ToString(), out var b) && b > 0 ? b : null;
                        trimmedHoles.Add(new JObject
                        {
                            ["number"] = hole["number"],
                            ["par"]    = hole["par"],
                            ["brutto"] = brutto
                        });
                    }
                trimmed["holes"] = trimmedHoles;
                var nHoles = (int?)score["numberOfHolesPlayed"] ?? 0;
                trimmed["holesRegistered"] = nHoles > 0 &&
                    trimmedHoles.Count(h => h["brutto"]?.Type == JTokenType.Integer) == nHoles;

                result.Add(trimmed);
            }
            return result.ToString(Formatting.None);
        }

        private static string BuildPlayerInfo(string gender, string obfuscatedGid) =>
            $"Player: {obfuscatedGid} | Gender: {gender}";

        private string GenerateUniqueId(string golfId)
        {
            var salt = configuration["Salt"];
            var input = golfId+salt;
            using (MD5 md5Hash = MD5.Create())
            {
                byte[] data = md5Hash.ComputeHash(Encoding.UTF8.GetBytes(input));
                StringBuilder sBuilder = new StringBuilder();
                for (int i = 0; i < data.Length; i++)
                {
                    sBuilder.Append(data[i].ToString("x2"));
                }
                return sBuilder.ToString();
            }
        }
    }
}
    
