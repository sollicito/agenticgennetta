using CodeGenNetta.Llm;

namespace CodeGenNetta.Memory;

public sealed record MemoryEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
    public required string Category { get; init; }
    public string Scope { get; init; } = "global";
    public required string Content { get; init; }
    public List<string> Tags { get; init; } = [];
    public double Confidence { get; set; } = 0.9;
    public int HitCount { get; set; }
    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastAccessedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record MemorySearchResult(MemoryEntry Entry, double Score);

public sealed record PlanStep
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Status { get; set; } = "pending";
    public string? Owner { get; set; }
    public string? Notes { get; set; }
}

public sealed record MigrationPlan
{
    public required string Goal { get; init; }
    public List<PlanStep> Steps { get; init; } = [];
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public string FormatMarkdown()
    {
        var lines = new List<string> { $"Goal: {Goal}" };
        foreach (PlanStep step in Steps)
        {
            string box = step.Status.ToLowerInvariant() switch
            {
                "done" => "[x]",
                "in_progress" => "[~]",
                "failed" => "[!]",
                "skipped" => "[-]",
                _ => "[ ]"
            };
            string owner = string.IsNullOrWhiteSpace(step.Owner) ? string.Empty : $" ({step.Owner})";
            string notes = string.IsNullOrWhiteSpace(step.Notes) ? string.Empty : $" - {step.Notes}";
            lines.Add($"- {box} `{step.Id}` {step.Title}{owner}{notes}");
        }
        return string.Join(Environment.NewLine, lines);
    }
}

public sealed record RunCheckpoint
{
    public required string RunId { get; init; }
    public required string Mode { get; init; }
    public required string SolutionName { get; init; }
    public required string OutputDirectory { get; init; }
    public required string Database { get; init; }
    public HashSet<string> CompletedSteps { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public MigrationPlan? Plan { get; set; }
    public string? RollingSummary { get; set; }
    public List<ChatMessage> Messages { get; set; } = [];
    public int TurnsCompleted { get; set; }
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
