using System.Diagnostics;
using System.Text.Json;
using CodeGenNetta.Security;

namespace CodeGenNetta.Observability;

public sealed record SpanRecord(
    string TraceId,
    string SpanId,
    string? ParentSpanId,
    string Name,
    DateTimeOffset StartTimeUtc,
    double DurationMs,
    string Status,
    string? StatusDescription,
    Dictionary<string, string> Attributes,
    List<SpanEventRecord> Events);

public sealed record SpanEventRecord(
    string Name,
    DateTimeOffset TimestampUtc,
    Dictionary<string, string> Attributes);

public sealed class JsonlTraceExporter : IDisposable
{
    private readonly string _traceFilePath;
    private readonly ActivityListener _listener;
    private readonly object _lock = new();
    private readonly List<SpanRecord> _recorded = [];
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public JsonlTraceExporter(string traceFilePath, string? filterRunId = null)
    {
        _traceFilePath = traceFilePath;
        string? dir = Path.GetDirectoryName(traceFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == Telemetry.ServiceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (filterRunId is not null)
                {
                    string? tagRunId = activity.GetBaggageItem("agent.run_id") ?? activity.GetTagItem("agent.run_id")?.ToString();
                    if (!string.Equals(tagRunId, filterRunId, StringComparison.Ordinal))
                    {
                        return;
                    }
                }

                var record = ToRecord(activity);
                lock (_lock)
                {
                    _recorded.Add(record);
                    File.AppendAllText(_traceFilePath, JsonSerializer.Serialize(record, JsonOptions) + Environment.NewLine);
                }
            }
        };

        ActivitySource.AddActivityListener(_listener);
    }

    public string TraceFilePath => _traceFilePath;

    public IReadOnlyList<SpanRecord> GetRecordedSpans()
    {
        lock (_lock)
        {
            return [.. _recorded];
        }
    }

    public static SpanRecord ToRecord(Activity activity)
    {
        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, object?> tag in activity.TagObjects)
        {
            attrs[tag.Key] = SecretRedactor.Redact(tag.Value?.ToString());
        }

        var events = activity.Events.Select(ev => new SpanEventRecord(
            ev.Name,
            ev.Timestamp,
            ev.Tags.ToDictionary(t => t.Key, t => SecretRedactor.Redact(t.Value?.ToString())))).ToList();

        return new SpanRecord(
            activity.TraceId.ToString(),
            activity.SpanId.ToString(),
            activity.ParentSpanId == default ? null : activity.ParentSpanId.ToString(),
            activity.DisplayName,
            new DateTimeOffset(DateTime.SpecifyKind(activity.StartTimeUtc, DateTimeKind.Utc)),
            Math.Round(activity.Duration.TotalMilliseconds, 2),
            activity.Status.ToString(),
            SecretRedactor.Redact(activity.StatusDescription),
            attrs,
            events);
    }

    public static async Task<List<SpanRecord>> ReadTraceAsync(string traceFilePath, CancellationToken ct = default)
    {
        var spans = new List<SpanRecord>();
        if (!File.Exists(traceFilePath))
        {
            return spans;
        }

        string[] lines = await File.ReadAllLinesAsync(traceFilePath, ct);
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            SpanRecord? span = JsonSerializer.Deserialize<SpanRecord>(line, JsonOptions);
            if (span is not null) spans.Add(span);
        }

        return spans;
    }

    public static string FormatTraceTree(IReadOnlyList<SpanRecord> spans)
    {
        if (spans.Count == 0)
        {
            return "No spans recorded.";
        }

        var byParent = spans.GroupBy(s => s.ParentSpanId ?? string.Empty)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.StartTimeUtc).ToList());
        var spanIds = spans.Select(s => s.SpanId).ToHashSet();
        var roots = spans.Where(s => s.ParentSpanId is null || !spanIds.Contains(s.ParentSpanId))
            .OrderBy(s => s.StartTimeUtc)
            .ToList();

        var lines = new List<string>();
        void Render(SpanRecord span, int depth)
        {
            string indent = new(' ', depth * 2);
            string marker = span.Status == "Error" ? "[ERR]" : "[OK ]";
            string extra = span.Attributes.TryGetValue("gen_ai.tool.name", out string? tool)
                ? $" tool={tool}"
                : span.Attributes.TryGetValue("agent.role", out string? role)
                    ? $" role={role}"
                    : string.Empty;
            lines.Add($"{indent}{marker} {span.Name}{extra} ({span.DurationMs:F1}ms)");
            if (byParent.TryGetValue(span.SpanId, out List<SpanRecord>? children))
            {
                foreach (SpanRecord child in children)
                {
                    Render(child, depth + 1);
                }
            }
        }

        foreach (SpanRecord root in roots)
        {
            Render(root, 0);
        }

        return string.Join(Environment.NewLine, lines);
    }

    public void Dispose() => _listener.Dispose();
}
