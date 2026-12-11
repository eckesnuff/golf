namespace backend.Hasse;

public record ChatMessage(string Role, string Content);

public class ChatReply
{
    public required string Text { get; init; }
    /// <summary>Tokens, anrop och kod för felsökning. Bara med när Chat:DebugTrace är på.</summary>
    public ChatUsage? Usage { get; set; }
}

public class ChatUsage
{
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long CacheCreationTokens { get; set; }
    public long CacheReadTokens { get; set; }
    public int ApiCalls { get; set; }
    public int ToolCalls { get; set; }
    public int ToolErrors { get; set; }
    public double CostUsd { get; set; }
    public long ElapsedMs { get; set; }
    /// <summary>Ett element per API-anrop i verktygsloopen.</summary>
    public List<ApiCallTrace> Calls { get; } = [];
}

public class ApiCallTrace
{
    public string? Model { get; init; }          // visar om en fallback-modell tog över
    public string? StopReason { get; init; }
    public long InputTokens { get; init; }
    public long OutputTokens { get; init; }
    public long CacheCreationTokens { get; init; }
    public long CacheReadTokens { get; init; }
    public double CostUsd { get; init; }
    public long ElapsedMs { get; init; }
    public List<ToolRunTrace> ToolRuns { get; } = [];
}

public class ToolRunTrace
{
    public string? Code { get; init; }
    public required string Result { get; init; }  // kapad till 500 tecken
    public int ResultChars { get; init; }
    public bool IsError { get; init; }
    public long ElapsedMs { get; init; }
}

/// <summary>Inställningar för chatten, från appsettings (Chat:...).</summary>
public record ChatOptions(int MaxQuestionsPerSession, bool DebugTrace);
