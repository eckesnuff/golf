using System.Diagnostics;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using backend.Sessions;

namespace backend.Hasse;

/// <summary>
/// En fråga till Hasse. Inuti loopar vi: Claude ber om run_js, vi kör koden i JsSandbox
/// och skickar tillbaka resultatet, tills Claude svarar med text.
/// </summary>
public class HasseChat(IConfiguration config)
{
    private const int MaxApiCalls = 6;          // 1 första anrop + högst 5 verktygsvarv
    private const int MaxHistoryMessages = 20;  // senaste 10 fråga/svar-paren

    private readonly AnthropicClient _client = new() { ApiKey = config["Anthropic:ApiKey"] };
    private readonly string _model = config["Anthropic:Model"] ?? "claude-sonnet-5-5";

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
                    description = "JavaScript function body. Must `return` a small result.",
                }),
            },
            Required = ["code"],
        },
    };

    /// <summary>Ställer frågan och lägger fråga och svar i sessionens historik.</summary>
    public async Task<ChatReply> AskAsync(Session session, string question)
    {
        session.History.Add(new ChatMessage("user", question));
        try
        {
            var reply = await RunAsync(session);
            session.History.Add(new ChatMessage("assistant", reply.Text));
            return reply;
        }
        catch
        {
            session.History.RemoveAt(session.History.Count - 1);
            throw;
        }
    }

    private async Task<ChatReply> RunAsync(Session session)
    {
        // Historiken innehåller bara text. Kapa de äldsta så att den inte växer för evigt.
        var messages = session.History
            .Skip(Math.Max(0, session.History.Count - MaxHistoryMessages))
            .SkipWhile(m => m.Role != "user")
            .Select(m => m.Role == "user"
                ? (BetaMessageParam)new BetaUserMessageParam { Content = m.Content }
                : new BetaAssistantMessageParam { Content = m.Content })
            .ToList();

        var system = new List<BetaTextBlockParam>
        {
            // Statiskt, så det cachas (verktyg och system ligger före denna brytpunkt).
            new() { Text = Prompts.System, CacheControl = new BetaCacheControlEphemeral() },
            // Varierar, så det ligger efter brytpunkten.
            new()
            {
                Text = $"Today's date: {DateTime.Today:yyyy-MM-dd}\nPlayer's first name: {session.FirstName ?? "unknown"} | Gender: {session.Gender}" +
                       (session.GreetingSummary is null ? "" :
                           $"\nYou opened the chat with a greeting computed by code from these numbers: {session.GreetingSummary}"),
            },
        };

        var roundsJson = HasseData.ToJson(session.Rounds);
        var usage = new ChatUsage();
        var total = Stopwatch.StartNew();
        string? lastText = null;

        ChatReply Done(string text)
        {
            usage.ElapsedMs = total.ElapsedMilliseconds;
            return new ChatReply { Text = text, Usage = usage };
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
                request = request with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };
            var response = await _client.Beta.Messages.Create(request);

            var model = response.Model.Raw();
            long inputTokens = response.Usage.InputTokens, outputTokens = response.Usage.OutputTokens;
            long cacheWrite = response.Usage.CacheCreationInputTokens ?? 0, cacheRead = response.Usage.CacheReadInputTokens ?? 0;
            var trace = new ApiCallTrace
            {
                Model = model,
                StopReason = response.StopReason?.Raw(),
                InputTokens = inputTokens,
                OutputTokens = outputTokens,
                CacheCreationTokens = cacheWrite,
                CacheReadTokens = cacheRead,
                CostUsd = Pricing.CostUsd(model, inputTokens, outputTokens, cacheWrite, cacheRead),
                ElapsedMs = callTimer.ElapsedMilliseconds,
            };
            usage.ApiCalls++;
            usage.InputTokens += inputTokens;
            usage.OutputTokens += outputTokens;
            usage.CacheCreationTokens += cacheWrite;
            usage.CacheReadTokens += cacheRead;
            usage.CostUsd += trace.CostUsd;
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
                Content = response.Content.Select(b => new BetaContentBlockParam(b.Json)).ToList(),
            });

            var results = new List<BetaContentBlockParam>();
            foreach (var toolUse in toolUses)
            {
                usage.ToolCalls++;
                var code = toolUse.Input.TryGetValue("code", out var codeEl) &&
                           codeEl.ValueKind == JsonValueKind.String ? codeEl.GetString() : null;
                var toolTimer = Stopwatch.StartNew();
                var (output, isError) = toolUse.Name == Prompts.ToolName && code != null
                    ? JsSandbox.Run(roundsJson, code)
                    : ($"Okänt verktyg eller saknad parameter: {toolUse.Name}", true);

                if (isError) usage.ToolErrors++;
                trace.ToolRuns.Add(new ToolRunTrace
                {
                    Code = code,
                    Result = output.Length > 500 ? output[..500] + "…" : output,
                    ResultChars = output.Length,
                    IsError = isError,
                    ElapsedMs = toolTimer.ElapsedMilliseconds,
                });
                results.Add(new BetaToolResultBlockParam { ToolUseID = toolUse.ID, Content = output, IsError = isError });
            }
            messages.Add(new BetaUserMessageParam { Content = results });
        }

        return Done(lastText ?? "Jag kom inte fram till något svar den här gången. Försök formulera frågan enklare.");
    }
}
