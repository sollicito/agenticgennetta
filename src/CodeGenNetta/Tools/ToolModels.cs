using System.Text.Json;
using System.Text.Json.Serialization;
using CodeGenNetta.Database;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Memory;
using CodeGenNetta.Security;

namespace CodeGenNetta.Tools;

public enum ToolRiskLevel
{
    ReadOnly,
    Mutating,
    Destructive
}

public sealed record ToolResult
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public bool Success { get; init; }
    public string Output { get; init; } = string.Empty;
    public string? ErrorCode { get; init; }
    public bool IsRetryable { get; init; }
    public object? Data { get; init; }

    public static ToolResult Ok(string output, object? data = null) =>
        new() { Success = true, Output = SecretRedactor.Redact(output), Data = data };

    public static ToolResult Fail(string errorCode, string message, bool isRetryable = false, object? data = null) =>
        new() { Success = false, ErrorCode = errorCode, Output = SecretRedactor.Redact(message), IsRetryable = isRetryable, Data = data };

    public string ToJson() => SecretRedactor.Redact(JsonSerializer.Serialize(this, JsonOptions));
}

public delegate Task<ToolResult> DelegationHandler(string role, string task, CancellationToken ct);

public sealed class ToolExecutionContext
{
    public required string RunId { get; init; }
    public required MigrationRequest Request { get; set; }
    public required PathGuard PathGuard { get; init; }
    public required IFileSystem FileSystem { get; init; }
    public required MigrationPipeline Pipeline { get; init; }
    public required IMemoryStore MemoryStore { get; init; }
    public MigrationPlan? ActivePlan { get; set; }
    public DelegationHandler? DelegateAsync { get; init; }
    public int DelegationDepth { get; init; }
    public int MaxDelegationDepth { get; init; } = 2;
    public bool DryRun => Request.DryRun;
    public IReadOnlyList<string> ScopedModels { get; set; } = [];
    public DatabaseSchemaSnapshot? LastSchemaSnapshot { get; set; }
    public DatabaseAuditReport? LastAuditReport { get; set; }
    public DatabasePreMigrationPlan? LastPreMigrationPlan { get; set; }
    public DatabasePreMigrationResult? LastPreMigrationResult { get; set; }
}

public interface ITool
{
    string Name { get; }
    string Description { get; }
    ToolRiskLevel RiskLevel { get; }
    bool IsIdempotent { get; }
    JsonElement InputSchema { get; }
    Task<ToolResult> ExecuteAsync(JsonElement arguments, ToolExecutionContext context, CancellationToken ct = default);
}
