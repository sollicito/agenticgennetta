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
        string? anthropicKey = env("ANTHROPIC_API_KEY");
        string? openAiKey = env("OPENAI_API_KEY");

        if (provider == "auto")
        {
            if (!string.IsNullOrWhiteSpace(geminiKey)) provider = "gemini";
            else if (!string.IsNullOrWhiteSpace(anthropicKey)) provider = "anthropic";
            else if (!string.IsNullOrWhiteSpace(openAiKey)) provider = "openai";
            else
            {
                return (null, "No LLM API key found. Set GEMINI_API_KEY, ANTHROPIC_API_KEY, or OPENAI_API_KEY, pass --fallback to run the deterministic pipeline, or run 'codegennetta migrate'.");
            }
        }

        HttpClient http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(5, options.LlmTimeoutSeconds)) };

        return provider switch
        {
            "gemini" => string.IsNullOrWhiteSpace(geminiKey)
                ? (null, "Provider 'gemini' selected, but GEMINI_API_KEY is not set.")
                : (new GeminiLlmClient(http, geminiKey, modelOverride ?? options.GeminiModel, maxRetries: options.MaxRetries), null),

            "anthropic" or "claude" => string.IsNullOrWhiteSpace(anthropicKey)
                ? (null, "Provider 'anthropic' selected, but ANTHROPIC_API_KEY is not set.")
                : (new AnthropicLlmClient(http, anthropicKey, modelOverride ?? options.AnthropicModel, baseUrlOverride ?? options.AnthropicBaseUrl, options.MaxRetries), null),

            "openai" or "openai-compatible" => string.IsNullOrWhiteSpace(openAiKey)
                ? (null, "Provider 'openai' selected, but OPENAI_API_KEY is not set.")
                : (new OpenAiCompatibleLlmClient(http, openAiKey, modelOverride ?? options.OpenAiModel, baseUrlOverride ?? options.OpenAiBaseUrl, options.MaxRetries), null),

            _ => (null, $"Unknown LLM provider '{provider}'. Expected: auto, gemini, anthropic, or openai.")
        };
    }

    public static (IModelRouter? Router, string? Error) TryCreateRouter(
        AgentOptions options,
        string? providerOverride = null,
        string? modelOverride = null,
        string? fastModelOverride = null,
        string? reasoningModelOverride = null,
        bool? disableModelRouting = null,
        string? baseUrlOverride = null,
        Func<string, string?>? getEnv = null,
        HttpClient? httpClient = null)
    {
        HttpClient http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(Math.Max(5, options.LlmTimeoutSeconds)) };

        (ILlmClient? balanced, string? err) = TryCreate(options, providerOverride, modelOverride, baseUrlOverride, getEnv, http);
        if (balanced is null)
        {
            return (null, err);
        }

        // Explicit --model / API model override pins all tiers unless tier-specific overrides are also supplied
        bool hasExplicitPin = !string.IsNullOrWhiteSpace(modelOverride) &&
                              string.IsNullOrWhiteSpace(fastModelOverride) &&
                              string.IsNullOrWhiteSpace(reasoningModelOverride);
        bool routingEnabled = options.EnableModelRouting && !(disableModelRouting ?? false) && !hasExplicitPin;

        if (!routingEnabled)
        {
            return (new ComplexityModelRouter(balanced, balanced, balanced, routingEnabled: false, isPinnedOverride: hasExplicitPin), null);
        }

        (string defaultFast, string defaultReasoning) = balanced.ProviderName switch
        {
            "gemini" => (options.GeminiFastModel, options.GeminiReasoningModel),
            "anthropic" => (options.AnthropicFastModel, options.AnthropicReasoningModel),
            "openai" => (options.OpenAiFastModel, options.OpenAiReasoningModel),
            _ => (balanced.ModelName, balanced.ModelName)
        };

        string fastModel = string.IsNullOrWhiteSpace(fastModelOverride) ? defaultFast : fastModelOverride.Trim();
        string reasoningModel = string.IsNullOrWhiteSpace(reasoningModelOverride) ? defaultReasoning : reasoningModelOverride.Trim();

        ILlmClient fast = fastModel.Equals(balanced.ModelName, StringComparison.OrdinalIgnoreCase)
            ? balanced
            : TryCreate(options, balanced.ProviderName, fastModel, baseUrlOverride, getEnv, http).Client ?? balanced;

        ILlmClient reasoning = reasoningModel.Equals(balanced.ModelName, StringComparison.OrdinalIgnoreCase)
            ? balanced
            : TryCreate(options, balanced.ProviderName, reasoningModel, baseUrlOverride, getEnv, http).Client ?? balanced;

        return (new ComplexityModelRouter(fast, balanced, reasoning, routingEnabled: true, isPinnedOverride: false), null);
    }
}
