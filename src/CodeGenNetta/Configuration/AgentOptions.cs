namespace CodeGenNetta.Configuration;

public sealed class AgentOptions
{
    public const string SectionName = "CodeGenNetta";

    public string Provider { get; set; } = "auto";
    public bool EnableModelRouting { get; set; } = true;
    public string GeminiFastModel { get; set; } = "gemini-2.5-flash-lite";
    public string GeminiModel { get; set; } = "gemini-2.5-flash";
    public string GeminiReasoningModel { get; set; } = "gemini-2.5-pro";
    public string AnthropicFastModel { get; set; } = "claude-haiku-4-5";
    public string AnthropicModel { get; set; } = "claude-sonnet-4-6";
    public string AnthropicReasoningModel { get; set; } = "claude-opus-4-6";
    public string AnthropicBaseUrl { get; set; } = "https://api.anthropic.com";
    public string OpenAiFastModel { get; set; } = "gpt-4.1-nano";
    public string OpenAiModel { get; set; } = "gpt-4o-mini";
    public string OpenAiReasoningModel { get; set; } = "gpt-4o";
    public string OpenAiBaseUrl { get; set; } = "https://api.openai.com/v1";
    public int MaxTurns { get; set; } = 30;
    public int MaxSpecialistTurns { get; set; } = 10;
    public int MaxTokenBudget { get; set; } = 120_000;
    public int MaxContextTokens { get; set; } = 24_000;
    public int MaxToolOutputChars { get; set; } = 12_000;
    public int MaxIdenticalFailures { get; set; } = 3;
    public int MaxDelegationDepth { get; set; } = 2;
    public int CommandTimeoutSeconds { get; set; } = 300;
    public int LlmTimeoutSeconds { get; set; } = 90;
    public int MaxRetries { get; set; } = 3;
    public int DefaultCompatibilityLevel { get; set; } = 120;
    public int MaxParallelScaffolds { get; set; } = 1;
    public string StateDirectory { get; set; } = ".codegennetta";
    public bool JsonLogs { get; set; }
    public bool EnableReflection { get; set; } = true;
}
