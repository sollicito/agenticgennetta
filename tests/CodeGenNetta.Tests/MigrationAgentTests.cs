using CodeGenNetta.Agent;
using CodeGenNetta.Configuration;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Llm;
using CodeGenNetta.Memory;
using CodeGenNetta.Tools;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CodeGenNetta.Tests;

public sealed class MigrationAgentTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_agent_{Guid.NewGuid():N}");
    private readonly FileSystem _fs = new();

    public MigrationAgentTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    private sealed class QueueLlm(params LlmResponse[] responses) : ILlmClient
    {
        private readonly Queue<LlmResponse> _queue = new(responses);
        public List<LlmRequest> Received { get; } = [];
        public string ProviderName => "mock";
        public string ModelName => "mock-model";

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
        {
            Received.Add(request);
            return Task.FromResult(_queue.Count > 0
                ? _queue.Dequeue()
                : new LlmResponse("NONE", [], new TokenUsage(10, 5), "stop", ProviderName, ModelName));
        }
    }

    [Fact]
    public async Task Agent_Plans_DelegatesToBuildRepair_PatchesError_AndCompletes()
    {
        string work = Path.Combine(_tempDir, "work");
        Directory.CreateDirectory(work);
        await _fs.WriteAllTextAsync(Path.Combine(work, "Broken.cs"), "public class Broken {{ }}");

        int buildAttempts = 0;
        var proc = new Mock<IProcessRunner>();
        proc.Setup(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.Contains("build")), work, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++buildAttempts == 1
                ? new ProcessResult(1, "", "Broken.cs(1,22): error CS1513: } expected", TimeSpan.FromMilliseconds(5), false, "dotnet build")
                : new ProcessResult(0, "Build succeeded.", "", TimeSpan.FromMilliseconds(5), false, "dotnet build"));

        var llm = new QueueLlm(
            // Turn 1 (supervisor): record plan + run build
            new LlmResponse("Planning and building.", [
                new ToolCall("1", "record_plan", """{"goal":"Repair build","steps":[{"id":"s1","title":"Build","status":"in_progress"}]}"""),
                new ToolCall("2", "run_dotnet_build", "{}")
            ], new TokenUsage(100, 40), "tool_calls", "mock", "mock-model"),
            // Turn 2 (supervisor): delegate to build_repair
            new LlmResponse("Delegating to build_repair.", [
                new ToolCall("3", "delegate_to_specialist", """{"role":"build_repair","task":"Fix CS1513 in Broken.cs and re-verify build."}""")
            ], new TokenUsage(120, 30), "tool_calls", "mock", "mock-model"),
            // Specialist turn 1: read Broken.cs
            new LlmResponse("", [
                new ToolCall("4", "read_file", """{"path":"Broken.cs"}""")
            ], new TokenUsage(80, 20), "tool_calls", "mock", "mock-model"),
            // Specialist turn 2: patch Broken.cs + rebuild
            new LlmResponse("", [
                new ToolCall("5", "patch_file", """{"path":"Broken.cs","target":"{{ }}","replacement":"{ }"}"""),
                new ToolCall("6", "run_dotnet_build", "{}")
            ], new TokenUsage(90, 30), "tool_calls", "mock", "mock-model"),
            // Specialist final
            new LlmResponse("Removed duplicate braces in Broken.cs; build now succeeds.", [], new TokenUsage(60, 20), "stop", "mock", "mock-model"),
            // Supervisor turn 3: update plan
            new LlmResponse("", [
                new ToolCall("7", "update_plan_step", """{"step_id":"s1","status":"done","notes":"Repaired"}""")
            ], new TokenUsage(100, 25), "tool_calls", "mock", "mock-model"),
            // Supervisor final
            new LlmResponse("Migration verified and build succeeded.", [], new TokenUsage(90, 20), "stop", "mock", "mock-model"),
            // Reflection turn
            new LlmResponse("Watch for duplicated braces in generated Razor or C# templates (CS1513).", [], new TokenUsage(50, 15), "stop", "mock", "mock-model"));

        var memory = new JsonMemoryStore(Path.Combine(_tempDir, ".state"), _fs);
        var pipeline = new MigrationPipeline(proc.Object, _fs, new ModelEnricher(_fs), new ModelAnalyzer(_fs), memory, NullLogger<MigrationPipeline>.Instance);
        var agent = new MigrationAgent(llm, new ToolRegistry(MigrationTools.CreateAll()), pipeline, _fs, memory, new ContextManager(), new AgentOptions(), NullLogger<MigrationAgent>.Instance);

        var req = MigrationRequest.CreateValidated("Server=.;Database=Shop;Password=TopSecret;", "Shop", work);
        AgentRunResult result = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "run-repair");

        result.Report.Status.Should().Be("succeeded");
        result.Report.Delegations.Should().Be(1);
        result.Plan!.Steps[0].Status.Should().Be("done");
        (await _fs.ReadAllTextAsync(Path.Combine(work, "Broken.cs"))).Should().Be("public class Broken { }");
        // Verify raw password never entered any LLM prompt
        llm.Received.SelectMany(r => r.Messages).Should().NotContain(m => m.Content.Contains("TopSecret"));
        // Verify specialist had restricted tool list (cannot delegate recursively)
        llm.Received[2].Tools.Select(t => t.Name).Should().NotContain("delegate_to_specialist");
        // Verify reflection persisted lesson
        (await memory.SearchMemoriesAsync("CS1513 braces", scope: "Shop")).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Agent_HaltsOnStuckLoop_AndEnforcesTokenBudget()
    {
        string work = Path.Combine(_tempDir, "stuck");
        Directory.CreateDirectory(work);
        var memory = new JsonMemoryStore(Path.Combine(_tempDir, ".state-stuck"), _fs);
        var pipeline = new MigrationPipeline(new Mock<IProcessRunner>().Object, _fs, new ModelEnricher(_fs), new ModelAnalyzer(_fs), memory, NullLogger<MigrationPipeline>.Instance);
        var opts = new AgentOptions { MaxIdenticalFailures = 3, MaxTurns = 10, EnableReflection = false };

        var repeating = new QueueLlm(
            new LlmResponse("", [new ToolCall("1", "read_file", """{"path":"missing.cs"}""")], new TokenUsage(10, 5), "tool_calls", "mock", "mock"),
            new LlmResponse("", [new ToolCall("2", "read_file", """{"path":"missing.cs"}""")], new TokenUsage(10, 5), "tool_calls", "mock", "mock"),
            new LlmResponse("", [new ToolCall("3", "read_file", """{"path":"missing.cs"}""")], new TokenUsage(10, 5), "tool_calls", "mock", "mock"));

        var agent = new MigrationAgent(repeating, new ToolRegistry(MigrationTools.CreateAll()), pipeline, _fs, memory, new ContextManager(), opts, NullLogger<MigrationAgent>.Instance);
        var req = MigrationRequest.CreateValidated("Server=.;Database=Shop;", "Shop", work);
        AgentRunResult stuckRes = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "run-stuck");
        stuckRes.Report.StopReason.Should().Be("stuck_loop_detected");

        // Token budget check
        var budgetOpts = new AgentOptions { MaxTokenBudget = 50, MaxTurns = 10, EnableReflection = false };
        var costly = new QueueLlm(
            new LlmResponse("", [new ToolCall("1", "inspect_workspace", "{}")], new TokenUsage(40, 20), "tool_calls", "mock", "mock"),
            new LlmResponse("Should not run", [], new TokenUsage(10, 10), "stop", "mock", "mock"));
        var budgetAgent = new MigrationAgent(costly, new ToolRegistry(MigrationTools.CreateAll()), pipeline, _fs, memory, new ContextManager(), budgetOpts, NullLogger<MigrationAgent>.Instance);
        AgentRunResult budgetRes = await budgetAgent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "run-budget");
        budgetRes.Report.StopReason.Should().Be("token_budget_exceeded");
        costly.Received.Should().HaveCount(1);
    }
}
