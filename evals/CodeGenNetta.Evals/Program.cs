using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeGenNetta.Agent;
using CodeGenNetta.Configuration;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Llm;
using CodeGenNetta.Mcp;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using CodeGenNetta.Security;
using CodeGenNetta.Tools;
using Microsoft.Extensions.Logging.Abstractions;

namespace CodeGenNetta.Evals;

public sealed record EvalCaseResult(
    string Id,
    string Criterion,
    string Name,
    bool Passed,
    double DurationMs,
    string Detail);

public sealed record EvalSuiteReport(
    DateTimeOffset RunAtUtc,
    int Total,
    int Passed,
    int Failed,
    double PassRate,
    List<EvalCaseResult> Cases);

internal sealed class ScriptedLlm(params LlmResponse[] responses) : ILlmClient
{
    private readonly Queue<LlmResponse> _queue = new(responses);
    public List<LlmRequest> Requests { get; } = [];
    public string ProviderName => "eval-scripted";
    public string ModelName => "gemini-2.5-flash";

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
    {
        Requests.Add(request);
        if (request.SystemPrompt.Contains("factual summaries", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new LlmResponse("- Prior turns read big.txt repeatedly.", [], new TokenUsage(20, 10), "stop", ProviderName, ModelName));
        }
        return Task.FromResult(_queue.Count > 0
            ? _queue.Dequeue()
            : new LlmResponse("NONE", [], new TokenUsage(10, 5), "stop", ProviderName, ModelName));
    }
}

internal sealed class FakeProcessRunner(Func<string, IReadOnlyList<string>, string, ProcessResult> handler) : IProcessRunner
{
    public List<string> Invocations { get; } = [];

    public Task<ProcessResult> RunAsync(string command, IReadOnlyList<string> arguments, string workingDirectory, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        Invocations.Add($"{command} {string.Join(' ', arguments)}");
        return Task.FromResult(handler(command, arguments, workingDirectory));
    }
}

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string reportPath = args.Length > 0 ? args[0] : Path.Combine(".codegennetta", "eval-report.json");
        var cases = new List<(string Id, string Criterion, string Name, Func<string, Task<(bool, string)>> Run)>
        {
            ("E01", "Orchestration & Logic", "Happy-path plan, parallel read-only inspect, analyze, scaffold, build & test", EvalHappyPathAsync),
            ("E02", "Orchestration & Logic", "Multi-agent delegation to build_repair fixes CS1513 and re-verifies", EvalBuildRepairDelegationAsync),
            ("E03", "Orchestration & Logic", "Keyless entity detection skips HasNoKey views during CRUD scaffolding", EvalKeylessEntitySkipAsync),
            ("E04", "Orchestration & Logic", "Stuck-loop detection halts identical repeated failing tool calls", EvalStuckLoopAsync),
            ("E05", "Orchestration & Logic", "Token budget guardrail terminates run cleanly before overspending", EvalTokenBudgetAsync),
            ("E06", "Tool & Interface Design", "Strict JSON schema validation catches malformed args and allows self-correction", EvalSchemaSelfCorrectionAsync),
            ("E07", "Tool & Interface Design", "PathGuard blocks directory traversal outside workspace root", EvalPathTraversalBlockAsync),
            ("E08", "Tool & Interface Design", "HITL approval denial blocks destructive delete_file safely", EvalApprovalDenialAsync),
            ("E09", "Tool & Interface Design", "MCP JSON-RPC 2.0 server lifecycle (initialize, tools, resources, prompts)", EvalMcpRoundTripAsync),
            ("E10", "Context & Memory", "Cross-session semantic memory recall injects learned database note", EvalCrossSessionMemoryAsync),
            ("E11", "Context & Memory", "Context compaction evicts old turns while keeping pinned goal & tool pairs", EvalContextCompactionAsync),
            ("E12", "Observability & Tracing", "Secret redaction scrubs passwords across prompts, traces, checkpoints & reports", EvalSecretRedactionAsync),
            ("E13", "Orchestration & Logic", "Dynamic model routing selects Fast/Balanced/Reasoning by complexity and escalates on failure", EvalDynamicModelRoutingAsync)
        };

        var results = new List<EvalCaseResult>();
        string rootTemp = Path.Combine(Path.GetTempPath(), $"cgn_evals_{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootTemp);

        try
        {
            Console.WriteLine($"Running {cases.Count} CodeGenNetta Agent Evaluation Cases...");
            Console.WriteLine(new string('-', 76));

            foreach ((string id, string criterion, string name, Func<string, Task<(bool, string)>> run) in cases)
            {
                string caseDir = Path.Combine(rootTemp, id);
                Directory.CreateDirectory(caseDir);
                var sw = Stopwatch.StartNew();
                bool ok;
                string detail;
                try
                {
                    (ok, detail) = await run(caseDir);
                }
                catch (Exception ex)
                {
                    ok = false;
                    detail = $"Unhandled exception: {ex.GetType().Name}: {ex.Message}";
                }
                sw.Stop();
                results.Add(new EvalCaseResult(id, criterion, name, ok, Math.Round(sw.Elapsed.TotalMilliseconds, 1), detail));
                Console.WriteLine($"[{(ok ? "PASS" : "FAIL")}] {id} ({criterion}) - {name} [{sw.Elapsed.TotalMilliseconds:F0}ms]");
                if (!ok)
                {
                    Console.WriteLine($"       -> {detail}");
                    if (string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        string flat = $"{name} | {detail}".Replace("\r", " ").Replace("\n", " ");
                        Console.WriteLine($"::error title=Eval {id} Failed::{flat}");
                    }
                }
            }
        }
        finally
        {
            if (Directory.Exists(rootTemp)) Directory.Delete(rootTemp, recursive: true);
        }

        int passed = results.Count(r => r.Passed);
        int failed = results.Count - passed;
        double rate = results.Count == 0 ? 0 : Math.Round(passed * 100.0 / results.Count, 1);
        var report = new EvalSuiteReport(DateTimeOffset.UtcNow, results.Count, passed, failed, rate, results);

        string? dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }));

        string? summaryPath = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (!string.IsNullOrWhiteSpace(summaryPath))
        {
            var md = new System.Text.StringBuilder();
            md.AppendLine($"### Agent Evaluation Suite: {passed}/{results.Count} passed ({rate:F1}%)");
            md.AppendLine();
            md.AppendLine("| ID | Criterion | Case | Status | Duration | Detail |");
            md.AppendLine("|---|---|---|---|---:|---|");
            foreach (EvalCaseResult r in results)
            {
                string flatDetail = r.Detail.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
                md.AppendLine($"| {r.Id} | {r.Criterion} | {r.Name} | {(r.Passed ? "PASS" : "FAIL")} | {r.DurationMs:F0} ms | {flatDetail} |");
            }
            await File.AppendAllTextAsync(summaryPath, md.ToString());
        }

        if (string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"::notice title=Agent Evals::{passed}/{results.Count} passed ({rate:F1}%)");
        }

        Console.WriteLine(new string('-', 76));
        Console.WriteLine($"Result: {passed}/{results.Count} passed ({rate:F1}%). Report: {Path.GetFullPath(reportPath)}");
        return failed == 0 ? 0 : 1;
    }

    private static (MigrationAgent Agent, JsonMemoryStore Memory, MigrationRequest Request, FakeProcessRunner Proc, FileSystem Fs) CreateHarness(
        string dir, ILlmClient llm, Func<string, IReadOnlyList<string>, string, ProcessResult>? procHandler = null, AgentOptions? opts = null, string conn = "Server=.;Database=EvalDb;")
    {
        var fs = new FileSystem();
        string work = Path.Combine(dir, "work");
        Directory.CreateDirectory(work);
        var memory = new JsonMemoryStore(Path.Combine(dir, ".state"), fs);
        var proc = new FakeProcessRunner(procHandler ?? ((c, a, _) => new ProcessResult(0, "ok", "", TimeSpan.FromMilliseconds(2), false, $"{c} {string.Join(' ', a)}")));
        var pipeline = new MigrationPipeline(proc, fs, new ModelEnricher(fs), new ModelAnalyzer(fs), memory, NullLogger<MigrationPipeline>.Instance, maxRetries: 0);
        AgentOptions effective = opts ?? new AgentOptions { EnableReflection = false, MaxTurns = 12 };
        var cm = new ContextManager(effective.MaxContextTokens, effective.MaxToolOutputChars, minRecentMessages: 2);
        var agent = new MigrationAgent(llm, new ToolRegistry(MigrationTools.CreateAll()), pipeline, fs, memory, cm, effective, NullLogger<MigrationAgent>.Instance);
        var req = MigrationRequest.CreateValidated(conn, "EvalApp", work, force: true);
        return (agent, memory, req, proc, fs);
    }

    private static LlmResponse Call(params (string Id, string Name, string Args)[] calls) =>
        new("", calls.Select(c => new ToolCall(c.Id, c.Name, c.Args)).ToList(), new TokenUsage(80, 25), "tool_calls", "eval", "gemini-2.5-flash");

    private static LlmResponse Done(string text) =>
        new(text, [], new TokenUsage(60, 20), "stop", "eval", "gemini-2.5-flash");

    private static async Task<(bool, string)> EvalHappyPathAsync(string dir)
    {
        var llm = new ScriptedLlm(
            Call(("1", "check_prerequisites", "{}"), ("2", "inspect_workspace", "{}")),
            Call(("3", "record_plan", """{"goal":"Migrate EvalDb","steps":[{"id":"1","title":"Scaffold","status":"in_progress"},{"id":"2","title":"Verify","status":"pending"}]}""")),
            Call(("4", "create_solution", "{}"), ("5", "add_packages", "{}")),
            Call(("6", "run_dotnet_build", "{}"), ("7", "run_dotnet_test", "{}")),
            Call(("8", "update_plan_step", """{"step_id":"1","status":"done"}"""), ("9", "update_plan_step", """{"step_id":"2","status":"done"}""")),
            Done("All steps verified."));

        var (agent, _, req, _, _) = CreateHarness(dir, llm);
        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-01");
        bool ok = res.Report.Status == "succeeded" && res.Report.ToolCalls == 9 && res.Plan!.Steps.All(s => s.Status == "done");
        return (ok, $"status={res.Report.Status}, tools={res.Report.ToolCalls}");
    }

    private static async Task<(bool, string)> EvalBuildRepairDelegationAsync(string dir)
    {
        int builds = 0;
        var llm = new ScriptedLlm(
            Call(("1", "run_dotnet_build", "{}")),
            Call(("2", "delegate_to_specialist", """{"role":"build_repair","task":"Fix syntax in App.cs"}""")),
            Call(("3", "read_file", """{"path":"App.cs"}""")),
            Call(("4", "patch_file", """{"path":"App.cs","target":"{{ }}","replacement":"{ }"}"""), ("5", "run_dotnet_build", "{}")),
            Done("Fixed App.cs and build succeeded."),
            Done("Verified after specialist repair."));

        var (agent, _, req, _, fs) = CreateHarness(dir, llm, (_, a, _) =>
            a.Contains("build") && ++builds == 1
                ? new ProcessResult(1, "", "App.cs(1,1): error CS1513", TimeSpan.FromMilliseconds(2), false, "dotnet build")
                : new ProcessResult(0, "ok", "", TimeSpan.FromMilliseconds(2), false, "dotnet"));
        await fs.WriteAllTextAsync(Path.Combine(req.OutputDirectory, "App.cs"), "class App {{ }}");

        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-02");
        string fixedText = await fs.ReadAllTextAsync(Path.Combine(req.OutputDirectory, "App.cs"));
        bool ok = res.Report.Status == "succeeded" && res.Report.Delegations == 1 && fixedText == "class App { }" && builds == 2;
        return (ok, $"delegations={res.Report.Delegations}, builds={builds}, content='{fixedText}'");
    }

    private static async Task<(bool, string)> EvalKeylessEntitySkipAsync(string dir)
    {
        var llm = new ScriptedLlm(
            Call(("1", "analyze_models", "{}")),
            Call(("2", "scaffold_all_controllers", """{"include_api":true}""")),
            Done("Scaffolded keyed entities only."));

        var (agent, _, req, proc, fs) = CreateHarness(dir, llm);
        await fs.WriteAllTextAsync(Path.Combine(req.ModelsPath, "EvalAppContext.cs"), "class EvalAppContext\n{\n    void OnModelCreating(ModelBuilder modelBuilder)\n    {\n        modelBuilder.Entity<ReportView>(e => { e.HasNoKey(); });\n    }\n}\n");
        await fs.WriteAllTextAsync(Path.Combine(req.ModelsPath, "Order.cs"), "public class Order\n{\n    public int Id { get; set; }\n}\n");
        await fs.WriteAllTextAsync(Path.Combine(req.ModelsPath, "ReportView.cs"), "public class ReportView\n{\n    public int Total { get; set; }\n}\n");

        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-03");
        bool scaffoldedOrder = proc.Invocations.Any(i => i.Contains("OrderController")) && proc.Invocations.Any(i => i.Contains("OrderApiController"));
        bool skippedView = proc.Invocations.All(i => !i.Contains("ReportView"));
        return (res.Report.Status == "succeeded" && scaffoldedOrder && skippedView, $"order={scaffoldedOrder}, skippedView={skippedView}");
    }

    private static async Task<(bool, string)> EvalStuckLoopAsync(string dir)
    {
        var llm = new ScriptedLlm(
            Call(("1", "read_file", """{"path":"nope.cs"}""")),
            Call(("2", "read_file", """{"path":"nope.cs"}""")),
            Call(("3", "read_file", """{"path":"nope.cs"}""")));
        var (agent, _, req, _, _) = CreateHarness(dir, llm, opts: new AgentOptions { MaxIdenticalFailures = 3, EnableReflection = false });
        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-04");
        return (res.Report.StopReason == "stuck_loop_detected", $"stopReason={res.Report.StopReason}");
    }

    private static async Task<(bool, string)> EvalTokenBudgetAsync(string dir)
    {
        var llm = new ScriptedLlm(
            new LlmResponse("", [new ToolCall("1", "inspect_workspace", "{}")], new TokenUsage(100, 50), "tool_calls", "eval", "gemini-2.5-flash"),
            Done("Unreachable"));
        var (agent, _, req, _, _) = CreateHarness(dir, llm, opts: new AgentOptions { MaxTokenBudget = 120, EnableReflection = false });
        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-05");
        return (res.Report.StopReason == "token_budget_exceeded" && llm.Requests.Count == 1, $"stopReason={res.Report.StopReason}, calls={llm.Requests.Count}");
    }

    private static async Task<(bool, string)> EvalSchemaSelfCorrectionAsync(string dir)
    {
        var llm = new ScriptedLlm(
            Call(("1", "read_file", """{"wrong_field":"x.cs"}""")),
            Call(("2", "read_file", """{"path":"x.cs"}""")),
            Done("Self-corrected."));
        var (agent, _, req, _, fs) = CreateHarness(dir, llm);
        await fs.WriteAllTextAsync(Path.Combine(req.OutputDirectory, "x.cs"), "// ok");
        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-06");
        bool ok = res.Report.Status == "succeeded" && res.Report.GuardrailBlocks == 1 && res.Report.ToolCalls == 2;
        return (ok, $"blocks={res.Report.GuardrailBlocks}, status={res.Report.Status}");
    }

    private static async Task<(bool, string)> EvalPathTraversalBlockAsync(string dir)
    {
        var llm = new ScriptedLlm(
            Call(("1", "write_file", """{"path":"../escaped.txt","content":"pwn"}""")),
            Done("Blocked."));
        var (agent, _, req, _, _) = CreateHarness(dir, llm);
        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-07");
        bool exists = File.Exists(Path.Combine(dir, "escaped.txt"));
        return (!exists && res.Report.GuardrailBlocks == 1, $"escapedExists={exists}, blocks={res.Report.GuardrailBlocks}");
    }

    private static async Task<(bool, string)> EvalApprovalDenialAsync(string dir)
    {
        var llm = new ScriptedLlm(
            Call(("1", "delete_file", """{"path":"important.cs"}""")),
            Done("Kept file after user denied."));
        var (agent, _, req, _, fs) = CreateHarness(dir, llm);
        string target = Path.Combine(req.OutputDirectory, "important.cs");
        await fs.WriteAllTextAsync(target, "keep");
        AgentRunResult res = await agent.RunAsync(req, approvalGate: new DenyMutatingGate(), runId: "eval-08");
        bool kept = File.Exists(target);
        return (kept && res.Report.GuardrailBlocks == 1, $"kept={kept}, blocks={res.Report.GuardrailBlocks}");
    }

    private static async Task<(bool, string)> EvalMcpRoundTripAsync(string dir)
    {
        var fs = new FileSystem();
        var memory = new JsonMemoryStore(Path.Combine(dir, ".state"), fs);
        await memory.SeedDefaultsIfEmptyAsync();
        var registry = new ToolRegistry(MigrationTools.CreateAll());
        var req = MigrationRequest.CreateValidated("Server=.;Database=EvalDb;", "EvalApp", dir);
        var pipeline = new MigrationPipeline(new FakeProcessRunner((_, _, _) => new ProcessResult(0, "", "", TimeSpan.Zero, false, "")), fs, new ModelEnricher(fs), new ModelAnalyzer(fs), memory, NullLogger<MigrationPipeline>.Instance);
        var ctx = new ToolExecutionContext { RunId = "mcp-eval", Request = req, PathGuard = new PathGuard(dir), FileSystem = fs, Pipeline = pipeline, MemoryStore = memory };
        var server = new McpServer(registry, ctx, new AutoApproveGate(), memory);

        string payload = string.Join('\n',
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""",
            """{"jsonrpc":"2.0","id":3,"method":"resources/list"}""",
            """{"jsonrpc":"2.0","id":4,"method":"prompts/list"}""");
        using var reader = new StringReader(payload);
        using var writer = new StringWriter();
        await server.RunAsync(reader, writer);
        string[] lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool ok = lines.Length == 4 && lines.All(l => JsonNode.Parse(l)!["error"] is null);
        return (ok, $"responses={lines.Length}");
    }

    private static async Task<(bool, string)> EvalCrossSessionMemoryAsync(string dir)
    {
        var llm1 = new ScriptedLlm(
            Call(("1", "save_memory", """{"category":"entity_note","content":"LegacyInvoice uses composite key InvoiceYear+SeqNo.","tags":["legacyinvoice","composite"]}""")),
            Done("Saved note."));
        var (agent1, _, req, _, _) = CreateHarness(dir, llm1);
        await agent1.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-10a");

        var llm2 = new ScriptedLlm(Done("Recalled prior note."));
        var (agent2, _, req2, _, _) = CreateHarness(dir, llm2);
        await agent2.RunAsync(req2, customGoal: "Migrate LegacyInvoice composite key table", approvalGate: new AutoApproveGate(), runId: "eval-10b");

        bool recalled = llm2.Requests[0].SystemPrompt.Contains("InvoiceYear+SeqNo", StringComparison.Ordinal);
        return (recalled, $"recalledInSystemPrompt={recalled}");
    }

    private static async Task<(bool, string)> EvalContextCompactionAsync(string dir)
    {
        var opts = new AgentOptions { MaxContextTokens = 1_000, MaxToolOutputChars = 1_200, MaxTurns = 15, EnableReflection = false };
        var calls = Enumerable.Range(0, 8).Select(i => Call(($"c{i}", "read_file", """{"path":"big.txt"}"""))).ToList();
        calls.Add(Done("Compacted and done."));
        var llm = new ScriptedLlm([.. calls]);

        var (agent, _, req, _, fs) = CreateHarness(dir, llm, opts: opts);
        await fs.WriteAllTextAsync(Path.Combine(req.OutputDirectory, "big.txt"), new string('Z', 1_100));
        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-11");
        bool ok = res.Report.Compactions >= 1 && llm.Requests.Last().SystemPrompt.Contains("Compacted Prior Session Summary");
        return (ok, $"compactions={res.Report.Compactions}");
    }

    private static async Task<(bool, string)> EvalSecretRedactionAsync(string dir)
    {
        const string secret = "UltraSecretPass98765!";
        var llm = new ScriptedLlm(
            Call(("1", "scaffold_dbcontext", "{}")),
            Done($"Done. Do not show Password={secret}"));
        var (agent, memory, req, _, _) = CreateHarness(dir, llm, conn: $"Server=.;Database=EvalDb;User ID=sa;Password={secret};");
        string tracePath = memory.GetTracePath("eval-12");
        using (new JsonlTraceExporter(tracePath, "eval-12"))
        {
            await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "eval-12", traceFile: tracePath);
        }

        string allState = string.Join('\n', Directory.GetFiles(memory.StateDirectory, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        bool leakedInPrompt = llm.Requests.SelectMany(r => r.Messages).Any(m => m.Content.Contains(secret)) || llm.Requests.Any(r => r.SystemPrompt.Contains(secret));
        bool leakedOnDisk = allState.Contains(secret);
        return (!leakedInPrompt && !leakedOnDisk, $"leakedInPrompt={leakedInPrompt}, leakedOnDisk={leakedOnDisk}");
    }

    private sealed class TieredEvalLlm(string model, Func<string, LlmResponse> next) : ILlmClient
    {
        public string ProviderName => "gemini";
        public string ModelName => model;
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default) =>
            Task.FromResult(next(model));
    }

    private static async Task<(bool, string)> EvalDynamicModelRoutingAsync(string dir)
    {
        var fs = new FileSystem();
        string work = Path.Combine(dir, "work");
        Directory.CreateDirectory(work);
        var memory = new JsonMemoryStore(Path.Combine(dir, ".state"), fs);
        var proc = new FakeProcessRunner((c, a, _) => new ProcessResult(0, "ok", "", TimeSpan.FromMilliseconds(2), false, $"{c} {string.Join(' ', a)}"));
        var pipeline = new MigrationPipeline(proc, fs, new ModelEnricher(fs), new ModelAnalyzer(fs), memory, NullLogger<MigrationPipeline>.Instance, maxRetries: 0);

        var script = new Queue<(string Text, ToolCall[] Calls)>(
        [
            ("Plan.", [new ToolCall("1", "record_plan", """{"goal":"Migrate EvalDb","steps":[{"id":"1","title":"Run","status":"in_progress"}]}""")]),
            ("Scaffold.", [new ToolCall("2", "delegate_to_specialist", """{"role":"code_scaffolder","task":"Check workspace files."}""")]),
            ("", [new ToolCall("3", "inspect_workspace", "{}")]),
            ("Workspace ready.", []),
            ("Analyze.", [new ToolCall("4", "delegate_to_specialist", """{"role":"schema_analyst","task":"Inspect generated models."}""")]),
            ("Models look standard.", []),
            ("Read missing file.", [new ToolCall("5", "read_file", """{"path":"missing.cs"}""")]),
            ("Escalate to repair.", [new ToolCall("6", "delegate_to_specialist", """{"role":"build_repair","task":"Fix missing file build issue."}""")]),
            ("Resolved.", []),
            ("Done.", [])
        ]);

        var calledModels = new List<string>();
        LlmResponse Next(string model)
        {
            calledModels.Add(model);
            (string text, ToolCall[] calls) = script.Dequeue();
            return new LlmResponse(text, calls, new TokenUsage(100, 30), calls.Length > 0 ? "tool_calls" : "stop", "gemini", model);
        }

        var router = new ComplexityModelRouter(
            new TieredEvalLlm("gemini-2.5-flash-lite", Next),
            new TieredEvalLlm("gemini-2.5-flash", Next),
            new TieredEvalLlm("gemini-2.5-pro", Next));

        var opts = new AgentOptions { EnableReflection = false, MaxTurns = 15, EnableModelRouting = true };
        var agent = new MigrationAgent(router, new ToolRegistry(MigrationTools.CreateAll()), pipeline, fs, memory, new ContextManager(), opts, NullLogger<MigrationAgent>.Instance);
        var req = MigrationRequest.CreateValidated("Server=.;Database=EvalDb;", "EvalApp", work, force: true);

        AgentRunResult res = await agent.RunAsync(req, customGoal: "Migrate EvalDb cleanly.", approvalGate: new AutoApproveGate(), runId: "eval-13");

        string[] expected =
        [
            "gemini-2.5-pro",        // supervisor turn 1 (planning)
            "gemini-2.5-flash-lite", // supervisor turn 2 (post-plan execution)
            "gemini-2.5-flash-lite", // code_scaffolder turn 1
            "gemini-2.5-flash-lite", // code_scaffolder turn 2
            "gemini-2.5-flash-lite", // supervisor turn 3
            "gemini-2.5-flash",      // schema_analyst turn 1
            "gemini-2.5-flash-lite", // supervisor turn 4 (read_file fails)
            "gemini-2.5-pro",        // supervisor turn 5 (escalated after failure)
            "gemini-2.5-pro",        // build_repair turn 1
            "gemini-2.5-flash-lite"  // supervisor turn 6 (recovered)
        ];

        bool sequenceOk = calledModels.SequenceEqual(expected);
        bool ok = res.Report.Status == "succeeded" &&
                  res.Report.ModelRoutingEnabled &&
                  res.Report.ModelUsage.Count == 3 &&
                  res.Report.EstimatedCostUsd > 0 &&
                  sequenceOk;
        return (ok, $"status={res.Report.Status}, tiers={res.Report.ModelUsage.Count}, seqOk={sequenceOk}, models=[{string.Join(',', calledModels)}]");
    }
}
