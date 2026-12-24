namespace CodeGenNetta.Observability;

public sealed record RunReport
{
    public required string RunId { get; init; }
    public required string Mode { get; init; }
    public required string Database { get; init; }
    public required string OutputName { get; init; }
    public required string OutputDirectory { get; init; }
    public string? Provider { get; init; }
    public string? Model { get; init; }
    public required string Status { get; init; }
    public string? StopReason { get; init; }
    public string? Summary { get; init; }
    public DateTimeOffset StartedAtUtc { get; init; }
    public DateTimeOffset CompletedAtUtc { get; init; }
    public double DurationMs => Math.Round((CompletedAtUtc - StartedAtUtc).TotalMilliseconds, 2);
    public int Turns { get; init; }
    public int LlmCalls { get; init; }
    public int InputTokens { get; init; }
    public int OutputTokens { get; init; }
    public int TotalTokens => InputTokens + OutputTokens;
    public double EstimatedCostUsd { get; init; }
    public int ToolCalls { get; init; }
    public int ToolFailures { get; init; }
    public int Delegations { get; init; }
    public int Compactions { get; init; }
    public int GuardrailBlocks { get; init; }
    public string? TraceFile { get; init; }
    public List<StepOutcome> Steps { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

public sealed record StepOutcome(
    string Name,
    string Status,
    double DurationMs,
    string? Detail = null);
