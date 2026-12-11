using System.Collections.Generic;

namespace backend.Models
{
    public class GolferSession
    {
        /// <summary>Spelarens rundor som JSON. Skickas aldrig till modellen, bara till JsSandbox.</summary>
        public string RoundsJson { get; set; }
        /// <summary>Liten per-spelare-info som läggs efter den cachade systemprompten.</summary>
        public string PlayerInfo { get; set; }
        /// <summary>Hasses hälsning (markdown), uträknad med kod vid inloggning.</summary>
        public string Greeting { get; set; }
        /// <summary>Kort engelsk sammanfattning av hälsningen, så att modellen vet vad som sagts.</summary>
        public string GreetingSummary { get; set; }
        /// <summary>Bara frågor och svar i text. Råa verktygsresultat sparas inte mellan frågor.</summary>
        public List<ClaudeMessage> History { get; set; } = new();
        /// <summary>Antal frågor i sessionen. Ett fält, så att det kan räknas upp med Interlocked.</summary>
        public int QuestionCount;
    }

    public class ClaudeMessage
    {
        public string Role { get; set; }
        public string Content { get; set; }
    }

    public class ClaudeReply
    {
        public string Text { get; set; }
        public ClaudeUsage Usage { get; set; }
    }

    public class ClaudeUsage
    {
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public long? CacheCreationTokens { get; set; }
        public long? CacheReadTokens { get; set; }
        public int ApiCalls { get; set; }
        public int ToolCalls { get; set; }
        public long ElapsedMs { get; set; }
        /// <summary>Ett element per API-anrop i verktygsloopen. För felsökning.</summary>
        public List<ClaudeCallTrace> Calls { get; set; } = new();
    }

    public class ClaudeCallTrace
    {
        public string Model { get; set; }          // visar om en fallback-modell tog över
        public string StopReason { get; set; }
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public long CacheCreationTokens { get; set; }
        public long CacheReadTokens { get; set; }
        public long ElapsedMs { get; set; }
        public List<ToolRunTrace> ToolRuns { get; set; } = new();
    }

    public class ToolRunTrace
    {
        public string Code { get; set; }
        public string Result { get; set; }         // kapad till 500 tecken
        public int ResultChars { get; set; }
        public bool IsError { get; set; }
        public long ElapsedMs { get; set; }
    }
}
