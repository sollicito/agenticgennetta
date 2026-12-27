using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Observability;
using CodeGenNetta.Security;

namespace CodeGenNetta.Memory;

public sealed partial class JsonMemoryStore : IMemoryStore
{
    private readonly IFileSystem _fs;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    [GeneratedRegex(@"[a-z0-9_]+", RegexOptions.Compiled)]
    private static partial Regex TokenRegex();

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "and", "or", "for", "to", "of", "in", "on", "is", "are", "was", "were",
        "be", "with", "that", "this", "it", "as", "by", "from", "at", "not", "do", "does"
    };

    public JsonMemoryStore(string stateDirectory, IFileSystem fs)
    {
        StateDirectory = Path.GetFullPath(stateDirectory);
        _fs = fs;
    }

    public string StateDirectory { get; }
    private string MemoryFilePath => Path.Combine(StateDirectory, "memory.json");
    private string CheckpointsDir => Path.Combine(StateDirectory, "checkpoints");
    private string ReportsDir => Path.Combine(StateDirectory, "reports");
    private string SessionsDir => Path.Combine(StateDirectory, "sessions");
    private string TracesDir => Path.Combine(StateDirectory, "traces");

    public string GetTracePath(string runId) => Path.Combine(TracesDir, $"{SanitizeId(runId)}.jsonl");

    public async Task<MemoryEntry> SaveMemoryAsync(
        string category,
        string content,
        string scope = "global",
        IEnumerable<string>? tags = null,
        double confidence = 0.9,
        CancellationToken ct = default)
    {
        string cleanCategory = string.IsNullOrWhiteSpace(category) ? "lesson" : category.Trim().ToLowerInvariant();
        string cleanScope = string.IsNullOrWhiteSpace(scope) ? "global" : scope.Trim();
        string cleanContent = SecretRedactor.Redact(content).Trim();
        List<string> cleanTags = (tags ?? [])
            .Select(t => t.Trim().ToLowerInvariant())
            .Where(t => t.Length > 0)
            .Distinct()
            .ToList();
        double clampedConfidence = Math.Clamp(confidence, 0.1, 1.0);

        await _gate.WaitAsync(ct);
        try
        {
            List<MemoryEntry> entries = await ReadEntriesUnsafeAsync(ct);
            MemoryEntry? existing = entries.FirstOrDefault(e =>
                string.Equals(e.Category, cleanCategory, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Scope, cleanScope, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Content, cleanContent, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.Confidence = Math.Max(existing.Confidence, clampedConfidence);
                existing.LastAccessedAtUtc = DateTimeOffset.UtcNow;
                foreach (string tag in cleanTags.Where(t => !existing.Tags.Contains(t)))
                {
                    existing.Tags.Add(tag);
                }
                await WriteEntriesUnsafeAsync(entries, ct);
                return existing;
            }

            var entry = new MemoryEntry
            {
                Category = cleanCategory,
                Scope = cleanScope,
                Content = cleanContent,
                Tags = cleanTags,
                Confidence = clampedConfidence
            };
            entries.Add(entry);
            await WriteEntriesUnsafeAsync(entries, ct);
            return entry;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<MemorySearchResult>> SearchMemoriesAsync(
        string query,
        string? scope = null,
        string? category = null,
        int topK = 5,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            List<MemoryEntry> entries = await ReadEntriesUnsafeAsync(ct);
            if (entries.Count == 0)
            {
                return [];
            }

            HashSet<string> queryTerms = Tokenize(query);
            IEnumerable<MemoryEntry> candidates = entries;
            if (!string.IsNullOrWhiteSpace(category))
            {
                candidates = candidates.Where(e => string.Equals(e.Category, category.Trim(), StringComparison.OrdinalIgnoreCase));
            }

            List<MemoryEntry> candidateList = candidates.ToList();
            if (candidateList.Count == 0)
            {
                return [];
            }

            // Compute inverse document frequency across candidate corpus
            int docCount = candidateList.Count;
            var docFreq = new Dictionary<string, int>(StringComparer.Ordinal);
            var docTokens = new List<HashSet<string>>(docCount);
            foreach (MemoryEntry entry in candidateList)
            {
                HashSet<string> tokens = Tokenize($"{entry.Category} {entry.Scope} {entry.Content} {string.Join(' ', entry.Tags)}");
                docTokens.Add(tokens);
                foreach (string tok in tokens)
                {
                    docFreq[tok] = docFreq.GetValueOrDefault(tok) + 1;
                }
            }

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var scored = new List<MemorySearchResult>();

            for (int i = 0; i < candidateList.Count; i++)
            {
                MemoryEntry entry = candidateList[i];
                HashSet<string> tokens = docTokens[i];

                double score = 0.0;
                if (queryTerms.Count == 0)
                {
                    score = 1.0;
                }
                else
                {
                    foreach (string term in queryTerms)
                    {
                        if (tokens.Contains(term))
                        {
                            double idf = Math.Log(1.0 + ((docCount - docFreq.GetValueOrDefault(term) + 0.5) / (docFreq.GetValueOrDefault(term) + 0.5)));
                            score += idf;
                        }
                        if (entry.Tags.Contains(term, StringComparer.OrdinalIgnoreCase))
                        {
                            score += 0.75;
                        }
                    }
                }

                if (queryTerms.Count > 0 && score <= 0.0)
                {
                    // Still allow exact scope match for cross-run database recall with modest baseline
                    if (!string.IsNullOrWhiteSpace(scope) &&
                        string.Equals(entry.Scope, scope, StringComparison.OrdinalIgnoreCase))
                    {
                        score = 0.5;
                    }
                    else
                    {
                        continue;
                    }
                }

                if (!string.IsNullOrWhiteSpace(scope))
                {
                    if (string.Equals(entry.Scope, scope, StringComparison.OrdinalIgnoreCase))
                    {
                        score *= 1.5;
                    }
                    else if (!string.Equals(entry.Scope, "global", StringComparison.OrdinalIgnoreCase))
                    {
                        score *= 0.7;
                    }
                }

                double ageDays = Math.Max(0, (now - entry.LastAccessedAtUtc).TotalDays);
                double recencyFactor = 1.0 / (1.0 + (ageDays / 90.0));
                double finalScore = score * entry.Confidence * (0.7 + (0.3 * recencyFactor));

                scored.Add(new MemorySearchResult(entry, Math.Round(finalScore, 4)));
            }

            List<MemorySearchResult> results = scored
                .OrderByDescending(r => r.Score)
                .ThenByDescending(r => r.Entry.HitCount)
                .Take(Math.Max(1, topK))
                .ToList();

            if (results.Count > 0)
            {
                foreach (MemorySearchResult r in results)
                {
                    r.Entry.HitCount++;
                    r.Entry.LastAccessedAtUtc = now;
                }
                await WriteEntriesUnsafeAsync(entries, ct);
            }

            return results;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<MemoryEntry>> ListMemoriesAsync(string? category = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            List<MemoryEntry> entries = await ReadEntriesUnsafeAsync(ct);
            if (!string.IsNullOrWhiteSpace(category))
            {
                entries = entries.Where(e => string.Equals(e.Category, category.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            }
            return entries.OrderByDescending(e => e.LastAccessedAtUtc).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<int> SeedDefaultsIfEmptyAsync(CancellationToken ct = default)
    {
        IReadOnlyList<MemoryEntry> existing = await ListMemoriesAsync(ct: ct);
        if (existing.Count > 0)
        {
            return 0;
        }

        (string Category, string Content, string[] Tags)[] defaults =
        [
            ("rule", "SQL Server 2014 requires options.UseSqlServer(..., sql => sql.UseCompatibilityLevel(120)) in EF Core 8 to avoid OPENJSON syntax errors on Contains() queries.", ["sql2014", "efcore8", "openjson", "compatibility"]),
            ("rule", "Never hardcode database connection strings in Program.cs. Read builder.Configuration.GetConnectionString(\"DefaultConnection\") and store secrets via user-secrets or environment variables.", ["security", "connectionstring", "program.cs"]),
            ("rule", "EF Core keyless entities (HasNoKey in OnModelCreating, e.g. SQL views or tables without primary keys) cannot be scaffolded with standard CRUD aspnet-codegenerator commands; inspect models with analyze_models and skip keyless entities for CRUD or create read-only endpoints.", ["keyless", "hasnokey", "scaffolding", "aspnet-codegenerator"]),
            ("rule", "Generated xUnit controller tests calling UseInMemoryDatabase require the Microsoft.EntityFrameworkCore.InMemory NuGet package and a real DbContext instance with a unique Guid database name, not an unconfigured Mock<DbContext>.", ["testing", "inmemory", "xunit", "efcore"]),
            ("rule", "When installing Swashbuckle.AspNetCore, register AddEndpointsApiExplorer() and AddSwaggerGen() plus UseSwagger() and UseSwaggerUI() inside app.Environment.IsDevelopment().", ["swagger", "swashbuckle", "api", "openapi"]),
            ("rule", "Always run run_dotnet_build and run_dotnet_test after scaffolding. If compilation fails, inspect the exact CS error via read_file/search_files, apply a minimal patch_file fix, and re-verify before completing.", ["verification", "build", "repair", "cs-error"])
        ];

        foreach ((string category, string content, string[] tags) in defaults)
        {
            await SaveMemoryAsync(category, content, "global", tags, 1.0, ct);
        }

        return defaults.Length;
    }

    public async Task ClearMemoriesAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await WriteEntriesUnsafeAsync([], ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveCheckpointAsync(RunCheckpoint checkpoint, CancellationToken ct = default)
    {
        checkpoint.UpdatedAtUtc = DateTimeOffset.UtcNow;
        RunCheckpoint sanitized = checkpoint with
        {
            RollingSummary = checkpoint.RollingSummary is null ? null : SecretRedactor.Redact(checkpoint.RollingSummary),
            Messages = checkpoint.Messages.Select(m => m with
            {
                Content = SecretRedactor.Redact(m.Content),
                ToolCalls = m.ToolCalls.Select(tc => tc with { ArgumentsJson = SecretRedactor.Redact(tc.ArgumentsJson) }).ToList()
            }).ToList()
        };
        string path = Path.Combine(CheckpointsDir, $"{SanitizeId(checkpoint.RunId)}.json");
        await _fs.WriteAllTextAtomicAsync(path, JsonSerializer.Serialize(sanitized, JsonOptions), ct);
    }

    public async Task<RunCheckpoint?> LoadCheckpointAsync(string runId, CancellationToken ct = default)
    {
        string path = Path.Combine(CheckpointsDir, $"{SanitizeId(runId)}.json");
        if (!_fs.FileExists(path))
        {
            return null;
        }
        string json = await _fs.ReadAllTextAsync(path, ct);
        return JsonSerializer.Deserialize<RunCheckpoint>(json, JsonOptions);
    }

    public async Task SaveReportAsync(RunReport report, CancellationToken ct = default)
    {
        RunReport sanitized = report with
        {
            Summary = report.Summary is null ? null : SecretRedactor.Redact(report.Summary),
            Steps = report.Steps.Select(s => s with { Detail = SecretRedactor.Redact(s.Detail) }).ToList(),
            RoutingDecisions = report.RoutingDecisions.Select(r => r with { Reason = SecretRedactor.Redact(r.Reason) }).ToList(),
            Warnings = report.Warnings.Select(SecretRedactor.Redact).ToList(),
            Errors = report.Errors.Select(SecretRedactor.Redact).ToList(),
            DatabaseAudit = report.DatabaseAudit is null
                ? null
                : report.DatabaseAudit with { Summary = SecretRedactor.Redact(report.DatabaseAudit.Summary) },
            PreMigration = report.PreMigration is null
                ? null
                : report.PreMigration with
                {
                    Summary = SecretRedactor.Redact(report.PreMigration.Summary),
                    EffectiveConnectionStringRedacted = report.PreMigration.EffectiveConnectionStringRedacted is null
                        ? null
                        : SecretRedactor.Redact(report.PreMigration.EffectiveConnectionStringRedacted),
                    Warnings = report.PreMigration.Warnings.Select(SecretRedactor.Redact).ToList()
                }
        };
        string path = Path.Combine(ReportsDir, $"{SanitizeId(report.RunId)}.json");
        await _fs.WriteAllTextAtomicAsync(path, JsonSerializer.Serialize(sanitized, JsonOptions), ct);
    }

    public async Task<RunReport?> LoadReportAsync(string runId, CancellationToken ct = default)
    {
        if (string.Equals(runId, "latest", StringComparison.OrdinalIgnoreCase))
        {
            IReadOnlyList<RunReport> recent = await ListReportsAsync(1, ct);
            return recent.FirstOrDefault();
        }

        string path = Path.Combine(ReportsDir, $"{SanitizeId(runId)}.json");
        if (!_fs.FileExists(path))
        {
            return null;
        }
        string json = await _fs.ReadAllTextAsync(path, ct);
        return JsonSerializer.Deserialize<RunReport>(json, JsonOptions);
    }

    public async Task<IReadOnlyList<RunReport>> ListReportsAsync(int limit = 20, CancellationToken ct = default)
    {
        if (!_fs.DirectoryExists(ReportsDir))
        {
            return [];
        }

        var reports = new List<RunReport>();
        foreach (string file in _fs.GetFiles(ReportsDir, "*.json"))
        {
            try
            {
                string json = await _fs.ReadAllTextAsync(file, ct);
                RunReport? report = JsonSerializer.Deserialize<RunReport>(json, JsonOptions);
                if (report is not null) reports.Add(report);
            }
            catch
            {
                // Skip malformed report file rather than crashing history view.
            }
        }

        return reports.OrderByDescending(r => r.StartedAtUtc).Take(Math.Max(1, limit)).ToList();
    }

    public async Task AppendSessionEventAsync(string runId, object payload, CancellationToken ct = default)
    {
        string path = Path.Combine(SessionsDir, $"{SanitizeId(runId)}.jsonl");
        string line = SecretRedactor.Redact(JsonSerializer.Serialize(payload, CompactJsonOptions));
        await _fs.AppendAllTextAsync(path, line + Environment.NewLine, ct);
    }

    private async Task<List<MemoryEntry>> ReadEntriesUnsafeAsync(CancellationToken ct)
    {
        if (!_fs.FileExists(MemoryFilePath))
        {
            return [];
        }
        string json = await _fs.ReadAllTextAsync(MemoryFilePath, ct);
        return JsonSerializer.Deserialize<List<MemoryEntry>>(json, JsonOptions) ?? [];
    }

    private Task WriteEntriesUnsafeAsync(List<MemoryEntry> entries, CancellationToken ct) =>
        _fs.WriteAllTextAtomicAsync(MemoryFilePath, JsonSerializer.Serialize(entries, JsonOptions), ct);

    private static HashSet<string> Tokenize(string text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in TokenRegex().Matches(text.ToLowerInvariant()))
        {
            string tok = match.Value;
            if (tok.Length >= 2 && !StopWords.Contains(tok))
            {
                set.Add(tok);
            }
        }
        return set;
    }

    private static string SanitizeId(string id)
    {
        string cleaned = new(id.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        return string.IsNullOrEmpty(cleaned) ? "default" : cleaned;
    }
}
