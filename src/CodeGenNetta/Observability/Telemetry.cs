using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace CodeGenNetta.Observability;

public static class Telemetry
{
    public const string ServiceName = "CodeGenNetta";
    public const string ServiceVersion = "1.0.0";

    public static readonly ActivitySource ActivitySource = new(ServiceName, ServiceVersion);
    public static readonly Meter Meter = new(ServiceName, ServiceVersion);

    public static readonly Counter<long> AgentRuns = Meter.CreateCounter<long>(
        "codegennetta.agent.runs", description: "Total agent runs started.");

    public static readonly Counter<long> AgentTurns = Meter.CreateCounter<long>(
        "codegennetta.agent.turns", description: "Total reasoning turns executed.");

    public static readonly Counter<long> LlmCalls = Meter.CreateCounter<long>(
        "codegennetta.llm.calls", description: "Total LLM completion requests.");

    public static readonly Counter<long> LlmTokensInput = Meter.CreateCounter<long>(
        "gen_ai.client.token.usage.input", unit: "{token}", description: "Input/prompt tokens consumed.");

    public static readonly Counter<long> LlmTokensOutput = Meter.CreateCounter<long>(
        "gen_ai.client.token.usage.output", unit: "{token}", description: "Output/completion tokens produced.");

    public static readonly Histogram<double> LlmLatencyMs = Meter.CreateHistogram<double>(
        "gen_ai.client.operation.duration", unit: "ms", description: "LLM completion latency in milliseconds.");

    public static readonly Counter<long> ToolCalls = Meter.CreateCounter<long>(
        "codegennetta.tool.calls", description: "Total tool invocations.");

    public static readonly Histogram<double> ToolLatencyMs = Meter.CreateHistogram<double>(
        "codegennetta.tool.duration", unit: "ms", description: "Tool execution duration in milliseconds.");

    public static readonly Counter<long> ContextCompactions = Meter.CreateCounter<long>(
        "codegennetta.context.compactions", description: "Total context window compaction operations.");

    public static readonly Counter<long> Delegations = Meter.CreateCounter<long>(
        "codegennetta.agent.delegations", description: "Total specialist sub-agent delegations.");

    public static readonly Counter<long> GuardrailBlocks = Meter.CreateCounter<long>(
        "codegennetta.guardrail.blocks", description: "Total actions blocked by validation, approval, or path guard.");

    public static readonly Counter<long> ModelRoutings = Meter.CreateCounter<long>(
        "codegennetta.llm.routings", description: "Total dynamic model routing decisions by tier, task kind, and model.");

    // Approximate per-1M-token USD rates for offline cost estimation (most-specific model names first)
    public static double EstimateCostUsd(string model, int inputTokens, int outputTokens)
    {
        (double inPerM, double outPerM) = model.ToLowerInvariant() switch
        {
            string m when m.Contains("gemini-2.5-flash-lite") => (0.10, 0.40),
            string m when m.Contains("gemini-2.5-flash") => (0.15, 0.60),
            string m when m.Contains("gemini-2.5-pro") => (1.25, 10.00),
            string m when m.Contains("gemini-2.0-flash-lite") => (0.075, 0.30),
            string m when m.Contains("gemini-2.0-flash") => (0.10, 0.40),
            string m when m.Contains("claude-haiku") => (0.80, 4.00),
            string m when m.Contains("claude-sonnet") => (3.00, 15.00),
            string m when m.Contains("claude-opus") => (15.00, 75.00),
            string m when m.Contains("gpt-4.1-nano") => (0.10, 0.40),
            string m when m.Contains("gpt-4.1-mini") => (0.40, 1.60),
            string m when m.Contains("gpt-4.1") => (2.00, 8.00),
            string m when m.Contains("gpt-4o-mini") => (0.15, 0.60),
            string m when m.Contains("gpt-4o") => (2.50, 10.00),
            _ => (0.50, 1.50)
        };

        return (inputTokens / 1_000_000.0 * inPerM) + (outputTokens / 1_000_000.0 * outPerM);
    }
}
