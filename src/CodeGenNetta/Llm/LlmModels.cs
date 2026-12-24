using System.Text.Json;

namespace CodeGenNetta.Llm;

public enum MessageRole
{
    System,
    User,
    Assistant,
    Tool
}

public sealed record ToolCall(
    string Id,
    string Name,
    string ArgumentsJson)
{
    public JsonElement ParseArguments()
    {
        if (string.IsNullOrWhiteSpace(ArgumentsJson))
        {
            return JsonDocument.Parse("{}").RootElement.Clone();
        }

        using var doc = JsonDocument.Parse(ArgumentsJson);
        return doc.RootElement.Clone();
    }
}

public sealed record ChatMessage
{
    public required MessageRole Role { get; init; }
    public string Content { get; init; } = string.Empty;
    public List<ToolCall> ToolCalls { get; init; } = [];
    public string? ToolCallId { get; init; }
    public string? ToolName { get; init; }
    public bool Pinned { get; init; }
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;

    public static ChatMessage System(string content, bool pinned = true) =>
        new() { Role = MessageRole.System, Content = content, Pinned = pinned };

    public static ChatMessage User(string content, bool pinned = false) =>
        new() { Role = MessageRole.User, Content = content, Pinned = pinned };

    public static ChatMessage Assistant(string content, List<ToolCall>? toolCalls = null) =>
        new() { Role = MessageRole.Assistant, Content = content, ToolCalls = toolCalls ?? [] };

    public static ChatMessage Tool(string toolCallId, string toolName, string content) =>
        new() { Role = MessageRole.Tool, ToolCallId = toolCallId, ToolName = toolName, Content = content };
}

public sealed record ToolDefinition(
    string Name,
    string Description,
    JsonElement ParametersSchema);

public sealed record TokenUsage(int InputTokens, int OutputTokens)
{
    public int TotalTokens => InputTokens + OutputTokens;
    public static TokenUsage Zero => new(0, 0);
}

public sealed record LlmRequest(
    string SystemPrompt,
    IReadOnlyList<ChatMessage> Messages,
    IReadOnlyList<ToolDefinition> Tools,
    double Temperature = 0.1,
    int? MaxOutputTokens = null);

public sealed record LlmResponse(
    string Content,
    IReadOnlyList<ToolCall> ToolCalls,
    TokenUsage Usage,
    string FinishReason,
    string Provider,
    string Model)
{
    public bool HasToolCalls => ToolCalls.Count > 0;
}
