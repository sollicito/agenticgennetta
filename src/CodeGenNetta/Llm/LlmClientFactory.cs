using CodeGenNetta.Configuration;

namespace CodeGenNetta.Llm;

public static class LlmClientFactory
{
    public static (ILlmClient? Client, string? Error) TryCreate(
        AgentOptions options,
        string? providerOverride = null,
        string? modelOverride = null,
        string? baseUrlOverride = null,
        Func<string, string?>? getEnv = null,
        HttpClient? httpClient = null)
    {
        Func<string, string?> env = getEnv ?? Environment.GetEnvironmentVariable;
        string provider = (providerOverride ?? options.Provider).Trim().ToLowerInvariant();
        string? geminiKey = env("GEMINI_API_KEY");
        string? openAiKey = env("OPENAI_API_KEY");

        if (provider == "auto")
        {
            if (!string.IsNullOrWhiteSpace(geminiKey)) provider = "gemini";
            else if (!string.IsNullOrWhiteSpace(openAiKey)) provider = "openai";
            else
            {
                return (null, "No LLM API key found. Set GEMINI_API_KEY or OPENAI_API_KEY, pass --fallback to run the deterministic pipeline, or run 'codegennetta migrate'.");
            }
        }

        HttpClient http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(5, options.LlmTimeoutSeconds)) };

        return provider switch
        {
            "gemini" => string.IsNullOrWhiteSpace(geminiKey)
                ? (null, "Provider 'gemini' selected, but GEMINI_API_KEY is not set.")
                : (new GeminiLlmClient(http, geminiKey, modelOverride ?? options.GeminiModel, maxRetries: options.MaxRetries), null),

            "openai" or "openai-compatible" => string.IsNullOrWhiteSpace(openAiKey)
                ? (null, "Provider 'openai' selected, but OPENAI_API_KEY is not set.")
                : (new OpenAiCompatibleLlmClient(http, openAiKey, modelOverride ?? options.OpenAiModel, baseUrlOverride ?? options.OpenAiBaseUrl, options.MaxRetries), null),

            _ => (null, $"Unknown LLM provider '{provider}'. Expected: auto, gemini, or openai.")
        };
    }
}
