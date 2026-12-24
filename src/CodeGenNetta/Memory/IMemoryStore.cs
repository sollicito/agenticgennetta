using CodeGenNetta.Observability;

namespace CodeGenNetta.Memory;

public interface IMemoryStore
{
    string StateDirectory { get; }
    string GetTracePath(string runId);

    Task<MemoryEntry> SaveMemoryAsync(
        string category,
        string content,
        string scope = "global",
        IEnumerable<string>? tags = null,
        double confidence = 0.9,
        CancellationToken ct = default);

    Task<IReadOnlyList<MemorySearchResult>> SearchMemoriesAsync(
        string query,
        string? scope = null,
        string? category = null,
        int topK = 5,
        CancellationToken ct = default);

    Task<IReadOnlyList<MemoryEntry>> ListMemoriesAsync(string? category = null, CancellationToken ct = default);
    Task<int> SeedDefaultsIfEmptyAsync(CancellationToken ct = default);
    Task ClearMemoriesAsync(CancellationToken ct = default);

    Task SaveCheckpointAsync(RunCheckpoint checkpoint, CancellationToken ct = default);
    Task<RunCheckpoint?> LoadCheckpointAsync(string runId, CancellationToken ct = default);

    Task SaveReportAsync(RunReport report, CancellationToken ct = default);
    Task<RunReport?> LoadReportAsync(string runId, CancellationToken ct = default);
    Task<IReadOnlyList<RunReport>> ListReportsAsync(int limit = 20, CancellationToken ct = default);

    Task AppendSessionEventAsync(string runId, object payload, CancellationToken ct = default);
}
