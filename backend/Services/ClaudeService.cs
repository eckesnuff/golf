using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using backend.Models;
using Microsoft.Extensions.Configuration;

namespace backend.Services
{
    /// <summary>
    /// Ett anrop till AskAsync = en fråga från spelaren. Inuti loopar vi:
    /// Claude ber om run_js -> vi kör koden i JsSandbox -> skickar tillbaka resultatet -> tills Claude svarar med text.
    /// </summary>
    public class ClaudeService
    {
        private const int MaxApiCalls = 6;          // 1 första anrop + högst 5 verktygsvarv
        private const int MaxHistoryMessages = 20;  // senaste 10 fråga/svar-paren

        private readonly AnthropicClient _client;
        private readonly string _model;

        public ClaudeService(IConfiguration config)
        {
            _client = new AnthropicClient { ApiKey = config["Anthropic:ApiKey"] };
            _model = config["Anthropic:Model"] ?? "claude-haiku-5-5";
        }

        private static readonly BetaToolUnion RunJsTool = new BetaTool
        {
            Name = Prompts.ToolName,
            Description = Prompts.ToolDescription,
            InputSchema = new()
            {
                Properties = new Dictionary<string, JsonElement>
                {
                    ["code"] = JsonSerializer.SerializeToElement(new
                    {
                        type = "string",
                        description = "JavaScript function body. Must `return` a small result."
                    }),
                },
                Required = ["code"],
            },
        };

        public async Task<ClaudeReply> AskAsync(GolferSession session)
        {
            // Historiken innehåller bara text. Kapa de äldsta så att den inte växer för evigt.
            var history = session.History.Skip(Math.Max(0, session.History.Count - MaxHistoryMessages))
                .SkipWhile(m => m.Role != "user")
                .ToList();

            var messages = history.Select(m => m.Role == "user"
                    ? (BetaMessageParam)new BetaUserMessageParam { Content = m.Content }
                    : new BetaAssistantMessageParam { Content = m.Content })
                .ToList();

            var system = new List<BetaTextBlockParam>
            {
                // Statiskt -> cachas (tools + system ligger före denna brytpunkt).
                new() { Text = Prompts.System, CacheControl = new BetaCacheControlEphemeral() },
                // Varierar -> efter brytpunkten.
                new() { Text = $"Today's date: {DateTime.Today:yyyy-MM-dd}\n{session.PlayerInfo}" +
                    (string.IsNullOrEmpty(session.GreetingSummary) ? "" :
                        $"\nYou opened the chat with a greeting computed by code from these numbers: {session.GreetingSummary}") },
            };

            var usage = new ClaudeUsage();
            var total = Stopwatch.StartNew();
            string lastText = null;

            ClaudeReply Done(string text)
            {
                usage.ElapsedMs = total.ElapsedMilliseconds;
                return new ClaudeReply { Text = text, Usage = usage };
            }

            for (var call = 0; call < MaxApiCalls; call++)
            {
                var callTimer = Stopwatch.StartNew();
                var request = new MessageCreateParams
                {
                    Model = _model,
                    MaxTokens = 16000,
                    System = system,
                    Tools = [RunJsTool],
                    Messages = messages,
                    // Automatisk cachning av konversationen: varv 2..n i loopen läser varv 1 från cache.
                    CacheControl = new BetaCacheControlEphemeral(),
                    OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                };
                // Haiku har ingen fallback på serversidan; skicka den bara för övriga modeller.
                if (!_model.StartsWith("claude-haiku"))
                    request = request with
                    {
                        Betas = ["server-side-fallback-2026-07-01"],
                        Fallbacks = new Default(),
                    };
                var response = await _client.Beta.Messages.Create(request);

                usage.ApiCalls++;
                usage.InputTokens += response.Usage.InputTokens;
                usage.OutputTokens += response.Usage.OutputTokens;
                usage.CacheCreationTokens = (usage.CacheCreationTokens ?? 0) + (response.Usage.CacheCreationInputTokens ?? 0);
                usage.CacheReadTokens = (usage.CacheReadTokens ?? 0) + (response.Usage.CacheReadInputTokens ?? 0);

                var trace = new ClaudeCallTrace
                {
                    Model = response.Model.Raw(),
                    StopReason = response.StopReason?.Raw(),
                    InputTokens = response.Usage.InputTokens,
                    OutputTokens = response.Usage.OutputTokens,
                    CacheCreationTokens = response.Usage.CacheCreationInputTokens ?? 0,
                    CacheReadTokens = response.Usage.CacheReadInputTokens ?? 0,
                    ElapsedMs = callTimer.ElapsedMilliseconds,
                };
                usage.Calls.Add(trace);

                var toolUses = new List<BetaToolUseBlock>();
                var texts = new List<string>();
                foreach (var block in response.Content)
                {
                    if (block.TryPickToolUse(out var toolUse)) toolUses.Add(toolUse);
                    else if (block.TryPickText(out var text)) texts.Add(text.Text);
                }
                if (texts.Count > 0) lastText = string.Join("\n", texts);

                var stop = response.StopReason?.Value();

                if (stop == BetaStopReason.Refusal)
                    return Done("Den frågan kan jag tyvärr inte svara på.");

                if (stop == BetaStopReason.MaxTokens && toolUses.Count > 0)
                    throw new InvalidOperationException("Svaret klipptes av vid max_tokens mitt i ett verktygsanrop.");

                if (stop != BetaStopReason.ToolUse || toolUses.Count == 0)
                    return Done(lastText ?? "");

                // Skicka tillbaka Claudes tur oförändrad (inkl. thinking-block) och svara på varje tool_use.
                messages.Add(new BetaAssistantMessageParam
                {
                    Content = response.Content.Select(b => new BetaContentBlockParam(b.Json)).ToList()
                });

                var results = new List<BetaContentBlockParam>();
                foreach (var toolUse in toolUses)
                {
                    usage.ToolCalls++;
                    var code = toolUse.Input.TryGetValue("code", out var codeEl) &&
                               codeEl.ValueKind == JsonValueKind.String ? codeEl.GetString() : null;
                    var toolTimer = Stopwatch.StartNew();
                    var (output, isError) = toolUse.Name == Prompts.ToolName && code != null
                        ? JsSandbox.Run(session.RoundsJson, code)
                        : ($"Okänt verktyg eller saknad parameter: {toolUse.Name}", true);

                    trace.ToolRuns.Add(new ToolRunTrace
                    {
                        Code = code,
                        Result = output.Length > 500 ? output[..500] + "…" : output,
                        ResultChars = output.Length,
                        IsError = isError,
                        ElapsedMs = toolTimer.ElapsedMilliseconds,
                    });

                    results.Add(new BetaToolResultBlockParam
                    {
                        ToolUseID = toolUse.ID,
                        Content = output,
                        IsError = isError,
                    });
                }
                messages.Add(new BetaUserMessageParam { Content = results });
            }

            return Done(lastText ?? "Jag kom inte fram till något svar den här gången. Försök formulera frågan enklare.");
        }
    }
}
