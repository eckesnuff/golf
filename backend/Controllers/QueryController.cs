using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.ApplicationInsights;
using backend.Models;
using backend.Services;

namespace backend.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class QueryController : ControllerBase
    {
        private readonly ClaudeService _claude;
        private readonly IMemoryCache _cache;
        private readonly TelemetryClient _telemetry;
        /// <summary>Max antal frågor per inloggning, så att ingen kan skripta frågor mot API-nyckeln.</summary>
        private readonly int _maxQuestions;
        /// <summary>Skicka med tokens, kod och verktygsresultat till klienten. På lokalt, av i produktion.</summary>
        private readonly bool _debugTrace;

        public QueryController(ClaudeService claude, IMemoryCache cache, TelemetryClient telemetry,
            IConfiguration config, IWebHostEnvironment env)
        {
            _claude = claude;
            _cache = cache;
            _telemetry = telemetry;
            _maxQuestions = config.GetValue("Chat:MaxQuestionsPerSession", 30);
            _debugTrace = config.GetValue("Chat:DebugTrace", env.IsDevelopment());
        }

        // POST api/query/greeting  { sessionToken }
        // Hasses första meddelande. Uträknat med kod vid inloggning, kostar inga AI-anrop.
        [HttpPost("greeting")]
        public ActionResult<Result> Greeting(QueryRequest request)
        {
            if (string.IsNullOrEmpty(request.SessionToken) ||
                !_cache.TryGetValue(request.SessionToken, out GolferSession session))
                return Unauthorized(Result.Error("Session expired or invalid"));

            return Result.OK().WithData(new { text = session.Greeting });
        }

        [HttpPost]
        public async Task<ActionResult<Result>> Post(QueryRequest request)
        {
            if (string.IsNullOrEmpty(request.SessionToken) ||
                !_cache.TryGetValue(request.SessionToken, out GolferSession session))
                return Unauthorized(Result.Error("Session expired or invalid"));

            // Räknas innan anropet, så att samtidiga frågor inte kan ta sig förbi taket.
            if (Interlocked.Increment(ref session.QuestionCount) > _maxQuestions)
                return Result.OK().WithData(new ClaudeReply
                {
                    Text = "Nu har du frågat mer än du har tränat. Logga in igen om du vill fortsätta."
                });

            session.History.Add(new ClaudeMessage { Role = "user", Content = request.Message });

            try
            {
                var reply = await _claude.AskAsync(session);
                session.History.Add(new ClaudeMessage { Role = "assistant", Content = reply.Text });
                _cache.Set(request.SessionToken, session, new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(10) });
                if (!_debugTrace) reply.Usage = null;
                return Result.OK().WithData(reply);
            }
            catch (Exception ex)
            {
                session.History.RemoveAt(session.History.Count - 1);
                _telemetry.TrackException(ex);
                return StatusCode(500, Result.Error(_debugTrace ? ex.Message : "Hasse tappade tråden. Försök igen."));
            }
        }
    }
}
