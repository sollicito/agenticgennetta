using CodeGenNetta.Database;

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
    public bool ModelRoutingEnabled { get; init; }
    public int ModelEscalations { get; init; }
    public int ModelDowngrades { get; init; }
    public int ModelFallbacks { get; init; }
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
    public Dictionary<string, ModelUsageSummary> ModelUsage { get; init; } = [];
    public List<RoutingDecisionRecord> RoutingDecisions { get; init; } = [];
    public int ToolCalls { get; init; }
    public int ToolFailures { get; init; }
    public int Delegations { get; init; }
    public int Compactions { get; init; }
    public int GuardrailBlocks { get; init; }
    public string? TraceFile { get; init; }
    public DatabaseAuditReport? DatabaseAudit { get; init; }
    public DatabasePreMigrationResult? PreMigration { get; init; }
    public List<StepOutcome> Steps { get; init; } = [];
    public List<string> Warnings { get; init; } = [];
    public List<string> Errors { get; init; } = [];
}

public sealed record ModelUsageSummary(
    string Provider,
    string Model,
    string Tier,
    int Calls,
    int InputTokens,
    int OutputTokens,
    double EstimatedCostUsd);

public sealed record RoutingDecisionRecord(
    int CallIndex,
    string Role,
    string TaskKind,
    string Tier,
    string Model,
    int ComplexityScore,
    bool Escalated,
    bool Downgraded,
    bool FallbackUsed,
    string Reason);

public sealed record StepOutcome(
    string Name,
    string Status,
    double DurationMs,
    string? Detail = null);
