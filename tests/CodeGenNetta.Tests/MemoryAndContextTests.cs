using CodeGenNetta.Llm;
using CodeGenNetta.Memory;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Observability;
using FluentAssertions;

namespace CodeGenNetta.Tests;

public sealed class MemoryAndContextTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_mem_{Guid.NewGuid():N}");
    private readonly FileSystem _fs = new();

    public MemoryAndContextTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task JsonMemoryStore_Seeds_Deduplicates_Redacts_AndRanksScopedMatches()
    {
        var store = new JsonMemoryStore(_tempDir, _fs);
        int seeded = await store.SeedDefaultsIfEmptyAsync();
        seeded.Should().BeGreaterThanOrEqualTo(5);
        (await store.SeedDefaultsIfEmptyAsync()).Should().Be(0);

        MemoryEntry first = await store.SaveMemoryAsync("entity_note", "OrdersView is keyless in OrdersDb; Pwd=ShouldHide", scope: "OrdersDb", tags: ["ordersview", "keyless"]);
        MemoryEntry dup = await store.SaveMemoryAsync("entity_note", "OrdersView is keyless in OrdersDb; Pwd=ShouldHide", scope: "OrdersDb", tags: ["view"]);
        dup.Id.Should().Be(first.Id);
        dup.Content.Should().NotContain("ShouldHide");

        IReadOnlyList<MemorySearchResult> results = await store.SearchMemoriesAsync("OrdersView keyless", scope: "OrdersDb", topK: 3);
        results.Should().NotBeEmpty();
        results[0].Entry.Id.Should().Be(first.Id);
        results[0].Entry.HitCount.Should().Be(1);

        await store.ClearMemoriesAsync();
        (await store.ListMemoriesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task JsonMemoryStore_PersistsCheckpointsAndReportsWithRedaction()
    {
        var store = new JsonMemoryStore(_tempDir, _fs);
        var plan = new MigrationPlan { Goal = "Migrate", Steps = [new PlanStep { Id = "1", Title = "Scaffold", Status = "done" }] };
        await store.SaveCheckpointAsync(new RunCheckpoint
        {
            RunId = "run-1",
            Mode = "agent",
            SolutionName = "Shop",
            OutputDirectory = _tempDir,
            Database = "ShopDb",
            Plan = plan,
            Messages = [ChatMessage.User("Conn Password=Secret!")]
        });

        RunCheckpoint? loaded = await store.LoadCheckpointAsync("run-1");
        loaded.Should().NotBeNull();
        loaded!.Messages[0].Content.Should().NotContain("Secret!");
        loaded.Plan!.FormatMarkdown().Should().Contain("[x] `1` Scaffold");

        await store.SaveReportAsync(new RunReport
        {
            RunId = "run-1",
            Mode = "agent",
            Database = "ShopDb",
            OutputName = "Shop",
            OutputDirectory = _tempDir,
            Status = "succeeded",
            Summary = "Done with Bearer sk-secretkey1234567890",
            StartedAtUtc = DateTimeOffset.UtcNow.AddSeconds(-2),
            CompletedAtUtc = DateTimeOffset.UtcNow
        });

        RunReport? latest = await store.LoadReportAsync("latest");
        latest.Should().NotBeNull();
        latest!.Summary.Should().NotContain("sk-secretkey");
    }

    [Fact]
    public async Task ContextManager_TruncatesLargeOutputs_AndCompactsPreservingToolPairs()
    {
        var cm = new ContextManager(maxContextTokens: 1_000, maxToolOutputChars: 600, minRecentMessages: 2);
        string huge = new string('A', 400) + new string('B', 2000) + new string('C', 400);
        string truncated = cm.TruncateToolOutput(huge);
        truncated.Length.Should().BeLessThanOrEqualTo(600);
        truncated.Should().Contain("omitted");

        var messages = new List<ChatMessage> { ChatMessage.User("Pinned goal", pinned: true) };
        for (int i = 0; i < 12; i++)
        {
            string callId = $"c{i}";
            messages.Add(ChatMessage.Assistant($"Step {i}", [new ToolCall(callId, "read_file", "{}")]));
            messages.Add(ChatMessage.Tool(callId, "read_file", new string('x', 500)));
        }

        CompactionResult res = await cm.CompactIfNeededAsync("system", messages, existingSummary: null);
        res.Compacted.Should().BeTrue();
        res.EvictedCount.Should().BeGreaterThan(0);
        res.Messages[0].Pinned.Should().BeTrue();
        res.RollingSummary.Should().Contain("read_file");

        // Ensure no orphaned tool message at start of non-pinned history
        for (int i = 0; i < res.Messages.Count; i++)
        {
            if (res.Messages[i].Role == MessageRole.Tool)
            {
                i.Should().BeGreaterThan(0);
                res.Messages[i - 1].Role.Should().BeOneOf(MessageRole.Assistant, MessageRole.Tool);
            }
        }
    }

    [Fact]
    public async Task JsonlTraceExporter_RecordsRedactedSpanTree()
    {
        string tracePath = Path.Combine(_tempDir, "trace.jsonl");
        using (var exporter = new JsonlTraceExporter(tracePath, "run-trace-test"))
        using (var root = Telemetry.ActivitySource.StartActivity("agent.run"))
        {
            root?.SetTag("agent.run_id", "run-trace-test");
            root?.SetBaggage("agent.run_id", "run-trace-test");
            using (var child = Telemetry.ActivitySource.StartActivity("tool.execute"))
            {
                child?.SetTag("agent.run_id", "run-trace-test");
                child?.SetTag("gen_ai.tool.name", "scaffold_dbcontext");
                child?.SetTag("tool.arguments", "Password=HiddenValue");
            }
        }

        List<SpanRecord> spans = await JsonlTraceExporter.ReadTraceAsync(tracePath);
        spans.Should().HaveCount(2);
        string raw = await _fs.ReadAllTextAsync(tracePath);
        raw.Should().NotContain("HiddenValue");

        string tree = JsonlTraceExporter.FormatTraceTree(spans);
        tree.Should().Contain("agent.run");
        tree.Should().Contain("tool.execute tool=scaffold_dbcontext");
    }
}
