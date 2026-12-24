using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CodeGenNetta.Configuration;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Llm;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using CodeGenNetta.Security;
using CodeGenNetta.Tools;
using Microsoft.Extensions.Logging;

namespace CodeGenNetta.Agent;

public sealed class MigrationAgent
{
    private readonly ILlmClient _llm;
    private readonly ToolRegistry _tools;
    private readonly MigrationPipeline _pipeline;
    private readonly IFileSystem _fs;
    private readonly IMemoryStore _memory;
    private readonly ContextManager _contextManager;
    private readonly AgentOptions _options;
    private readonly ILogger<MigrationAgent> _logger;

    private sealed class RunCounters
    {
        public int Turns;
        public int LlmCalls;
        public int InputTokens;
        public int OutputTokens;
        public int ToolCalls;
        public int ToolFailures;
        public int Delegations;
        public int Compactions;
        public int GuardrailBlocks;
        public int TotalTokens => InputTokens + OutputTokens;
        public readonly List<string> Warnings = [];
        public readonly List<string> Errors = [];
        public readonly List<StepOutcome> Steps = [];
        public readonly object Sync = new();
    }

    public MigrationAgent(
        ILlmClient llm,
        ToolRegistry tools,
        MigrationPipeline pipeline,
        IFileSystem fs,
        IMemoryStore memory,
        ContextManager contextManager,
        AgentOptions options,
        ILogger<MigrationAgent> logger)
    {
        _llm = llm;
        _tools = tools;
        _pipeline = pipeline;
        _fs = fs;
        _memory = memory;
        _contextManager = contextManager;
        _options = options;
        _logger = logger;
    }

    public async Task<AgentRunResult> RunAsync(
        MigrationRequest request,
        string? customGoal = null,
        IApprovalGate? approvalGate = null,
        string? runId = null,
        string? traceFile = null,
        CancellationToken ct = default)
    {
        string effectiveRunId = runId ?? $"run-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..28];
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        IApprovalGate gate = new PolicyApprovalGate(approvalGate ?? new AutoApproveGate());
        var counters = new RunCounters();

        using Activity? rootSpan = Telemetry.ActivitySource.StartActivity("agent.run");
        rootSpan?.SetTag("agent.run_id", effectiveRunId);
        rootSpan?.SetBaggage("agent.run_id", effectiveRunId);
        rootSpan?.SetTag("agent.role", SpecialistRoles.Supervisor.Name);
        rootSpan?.SetTag("gen_ai.system", _llm.ProviderName);
        rootSpan?.SetTag("gen_ai.request.model", _llm.ModelName);
        rootSpan?.SetTag("migration.database", request.DatabaseName);
        rootSpan?.SetTag("migration.solution", request.SolutionName);
        rootSpan?.SetTag("migration.dry_run", request.DryRun);

        Telemetry.AgentRuns.Add(1, new KeyValuePair<string, object?>("provider", _llm.ProviderName));

        await _memory.SeedDefaultsIfEmptyAsync(ct);

        string goal = string.IsNullOrWhiteSpace(customGoal)
            ? $"Migrate SQL Server database '{request.DatabaseName}' (compatibility level {request.CompatibilityLevel}) into a .NET 8 ASP.NET Core MVC" +
              (request.SkipApi ? string.Empty : " + REST API with Swagger") +
              $" solution named '{request.SolutionName}' under '{request.OutputDirectory}'" +
              (request.SkipTests ? "." : " with compiling, passing xUnit InMemory controller tests.")
            : customGoal.Trim();

        IReadOnlyList<MemorySearchResult> memories = await _memory.SearchMemoriesAsync(
            $"{goal} sql2014 {request.DatabaseName} keyless efcore testing",
            scope: request.DatabaseName,
            topK: 6,
            ct: ct);

        RunCheckpoint? resumed = !string.IsNullOrWhiteSpace(request.ResumeRunId)
            ? await _memory.LoadCheckpointAsync(request.ResumeRunId, ct)
            : null;

        List<ChatMessage> messages = resumed is not null
            ? [.. resumed.Messages]
            :
            [
                ChatMessage.User(BuildInitialUserPrompt(request, goal), pinned: true)
            ];

        if (resumed is not null)
        {
            counters.InputTokens = resumed.InputTokens;
            counters.OutputTokens = resumed.OutputTokens;
            messages.Add(ChatMessage.User("Resuming from saved checkpoint. Review the pinned plan and prior summary, then continue until verified."));
        }

        string? rollingSummary = resumed?.RollingSummary;
        var pathGuard = new PathGuard(request.OutputDirectory);

        ToolExecutionContext? rootToolContext = null;
        rootToolContext = new ToolExecutionContext
        {
            RunId = effectiveRunId,
            Request = request,
            PathGuard = pathGuard,
            FileSystem = _fs,
            Pipeline = _pipeline,
            MemoryStore = _memory,
            ActivePlan = resumed?.Plan,
            DelegationDepth = 0,
            MaxDelegationDepth = _options.MaxDelegationDepth,
            DelegateAsync = (role, task, token) => ExecuteSpecialistAsync(
                role, task, rootToolContext!, gate, counters, memories, token)
        };

        (string status, string stopReason, string finalMessage) = await ExecuteLoopAsync(
            SpecialistRoles.Supervisor,
            messages,
            rollingSummary,
            memories,
            rootToolContext,
            gate,
            counters,
            maxTurns: _options.MaxTurns,
            persistCheckpoints: true,
            ct: ct);

        // Optional post-run reflection to consolidate lessons into long-term memory
        if (_options.EnableReflection &&
            !request.DryRun &&
            status == "succeeded" &&
            counters.ToolCalls >= 2 &&
            counters.TotalTokens < (int)(_options.MaxTokenBudget * 0.85))
        {
            await RunReflectionAsync(request, effectiveRunId, finalMessage, rootToolContext.ActivePlan, counters, ct);
        }

        if (status == "succeeded" && counters.Warnings.Count > 0)
        {
            status = "succeeded_with_warnings";
        }
        else if (status != "succeeded")
        {
            rootSpan?.SetStatus(ActivityStatusCode.Error, stopReason);
        }

        double cost = Math.Round(Telemetry.EstimateCostUsd(_llm.ModelName, counters.InputTokens, counters.OutputTokens), 6);
        rootSpan?.SetTag("gen_ai.usage.input_tokens", counters.InputTokens);
        rootSpan?.SetTag("gen_ai.usage.output_tokens", counters.OutputTokens);
        rootSpan?.SetTag("agent.turns", counters.Turns);
        rootSpan?.SetTag("agent.stop_reason", stopReason);

        var report = new RunReport
        {
            RunId = effectiveRunId,
            Mode = "agent",
            Database = request.DatabaseName,
            OutputName = request.SolutionName,
            OutputDirectory = request.OutputDirectory,
            Provider = _llm.ProviderName,
            Model = _llm.ModelName,
            Status = status,
            StopReason = stopReason,
            Summary = SecretRedactor.Redact(finalMessage),
            StartedAtUtc = startedAt,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            Turns = counters.Turns,
            LlmCalls = counters.LlmCalls,
            InputTokens = counters.InputTokens,
            OutputTokens = counters.OutputTokens,
            EstimatedCostUsd = cost,
            ToolCalls = counters.ToolCalls,
            ToolFailures = counters.ToolFailures,
            Delegations = counters.Delegations,
            Compactions = counters.Compactions,
            GuardrailBlocks = counters.GuardrailBlocks,
            TraceFile = traceFile,
            Steps = counters.Steps,
            Warnings = counters.Warnings,
            Errors = counters.Errors
        };

        await _memory.SaveReportAsync(report, ct);
        return new AgentRunResult(report, SecretRedactor.Redact(finalMessage), rootToolContext.ActivePlan);
    }

    private async Task<ToolResult> ExecuteSpecialistAsync(
        string roleName,
        string task,
        ToolExecutionContext parentCtx,
        IApprovalGate gate,
        RunCounters counters,
        IReadOnlyList<MemorySearchResult> parentMemories,
        CancellationToken ct)
    {
        AgentRoleSpec? spec = SpecialistRoles.TryGetSpecialist(roleName);
        if (spec is null)
        {
            return ToolResult.Fail("UNKNOWN_SPECIALIST", $"Unknown specialist role '{roleName}'.");
        }

        using Activity? span = Telemetry.ActivitySource.StartActivity("agent.delegate");
        span?.SetTag("agent.run_id", parentCtx.RunId);
        span?.SetTag("agent.role", spec.Name);
        span?.SetTag("agent.delegation_depth", parentCtx.DelegationDepth + 1);
        lock (counters.Sync) { counters.Delegations++; }
        Telemetry.Delegations.Add(1, new KeyValuePair<string, object?>("role", spec.Name));

        ToolExecutionContext? childCtx = null;
        childCtx = new ToolExecutionContext
        {
            RunId = parentCtx.RunId,
            Request = parentCtx.Request,
            PathGuard = parentCtx.PathGuard,
            FileSystem = parentCtx.FileSystem,
            Pipeline = parentCtx.Pipeline,
            MemoryStore = parentCtx.MemoryStore,
            ActivePlan = parentCtx.ActivePlan,
            DelegationDepth = parentCtx.DelegationDepth + 1,
            MaxDelegationDepth = parentCtx.MaxDelegationDepth,
            ScopedModels = parentCtx.ScopedModels,
            DelegateAsync = (r, t, token) => ExecuteSpecialistAsync(r, t, childCtx!, gate, counters, parentMemories, token)
        };

        var childMessages = new List<ChatMessage>
        {
            ChatMessage.User($"Specialist assignment ({spec.Name}):\n{task}\n\nWorkspace: {parentCtx.Request.OutputDirectory}\nSolution: {parentCtx.Request.SolutionName}\nContext: {parentCtx.Request.ContextName}", pinned: true)
        };

        (string status, string stopReason, string finalMessage) = await ExecuteLoopAsync(
            spec,
            childMessages,
            rollingSummary: null,
            parentMemories,
            childCtx,
            gate,
            counters,
            maxTurns: _options.MaxSpecialistTurns,
            persistCheckpoints: false,
            ct: ct);

        // Propagate discovered models back to supervisor
        if (childCtx.ScopedModels.Count > 0)
        {
            parentCtx.ScopedModels = childCtx.ScopedModels;
        }

        if (status != "succeeded")
        {
            span?.SetStatus(ActivityStatusCode.Error, stopReason);
            return ToolResult.Fail("SPECIALIST_INCOMPLETE", $"Specialist '{spec.Name}' stopped ({stopReason}): {finalMessage}");
        }

        return ToolResult.Ok($"[{spec.Name}] {finalMessage}");
    }

    private async Task<(string Status, string StopReason, string FinalMessage)> ExecuteLoopAsync(
        AgentRoleSpec role,
        List<ChatMessage> messages,
        string? rollingSummary,
        IReadOnlyList<MemorySearchResult> memories,
        ToolExecutionContext toolCtx,
        IApprovalGate gate,
        RunCounters counters,
        int maxTurns,
        bool persistCheckpoints,
        CancellationToken ct)
    {
        IReadOnlyList<ToolDefinition> toolDefs = _tools.GetDefinitions(role.AllowedTools);
        var consecutiveFailureCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        bool nudgeInjected = false;

        for (int turn = 1; turn <= maxTurns; turn++)
        {
            ct.ThrowIfCancellationRequested();

            int totalTokens;
            lock (counters.Sync) { totalTokens = counters.TotalTokens; }
            if (totalTokens >= _options.MaxTokenBudget)
            {
                string msg = $"Stopped: total token budget ({_options.MaxTokenBudget}) reached (used {totalTokens}).";
                lock (counters.Sync) { counters.Warnings.Add(msg); }
                return ("stopped", "token_budget_exceeded", msg);
            }

            using Activity? turnSpan = Telemetry.ActivitySource.StartActivity("agent.turn");
            turnSpan?.SetTag("agent.run_id", toolCtx.RunId);
            turnSpan?.SetTag("agent.role", role.Name);
            turnSpan?.SetTag("agent.turn_number", turn);
            lock (counters.Sync) { counters.Turns++; }
            Telemetry.AgentTurns.Add(1, new KeyValuePair<string, object?>("role", role.Name));

            string dynamicSystem = _contextManager.BuildDynamicSystemPrompt(role.SystemPrompt, rollingSummary, toolCtx.ActivePlan, memories);

            CompactionResult compaction = await _contextManager.CompactIfNeededAsync(
                dynamicSystem,
                messages,
                rollingSummary,
                llmSummarizer: totalTokens < (int)(_options.MaxTokenBudget * 0.9)
                    ? (prompt, token) => SummarizeWithLlmAsync(prompt, toolCtx.RunId, counters, token)
                    : null,
                ct: ct);

            if (compaction.Compacted)
            {
                messages = compaction.Messages;
                rollingSummary = compaction.RollingSummary;
                lock (counters.Sync) { counters.Compactions++; }
                Telemetry.ContextCompactions.Add(1);
                dynamicSystem = _contextManager.BuildDynamicSystemPrompt(role.SystemPrompt, rollingSummary, toolCtx.ActivePlan, memories);
                _logger.LogInformation(
                    "Compacted context for {Role}: evicted {Evicted} messages ({Before} -> {After} est. tokens)",
                    role.Name, compaction.EvictedCount, compaction.EstimatedTokensBefore, compaction.EstimatedTokensAfter);
            }

            LlmResponse response;
            try
            {
                response = await CallLlmWithSpanAsync(
                    new LlmRequest(dynamicSystem, [.. messages], toolDefs, role.Temperature),
                    role.Name,
                    toolCtx.RunId,
                    counters,
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                string err = $"LLM call failed: {SecretRedactor.Redact(ex.Message)}";
                lock (counters.Sync) { counters.Errors.Add(err); }
                turnSpan?.SetStatus(ActivityStatusCode.Error, err);
                return ("failed", "llm_error", err);
            }

            string safeAssistantContent = SecretRedactor.Redact(response.Content);
            var assistantMsg = ChatMessage.Assistant(safeAssistantContent, response.ToolCalls.ToList());
            messages.Add(assistantMsg);

            if (persistCheckpoints)
            {
                await _memory.AppendSessionEventAsync(toolCtx.RunId, new
                {
                    type = "assistant",
                    role = role.Name,
                    turn,
                    content = safeAssistantContent,
                    toolCalls = response.ToolCalls.Select(t => t.Name).ToArray(),
                    inputTokens = response.Usage.InputTokens,
                    outputTokens = response.Usage.OutputTokens
                }, ct);
            }

            if (!response.HasToolCalls)
            {
                if (persistCheckpoints)
                {
                    await SaveCheckpointAsync(toolCtx, messages, rollingSummary, counters, ct);
                }
                string final = string.IsNullOrWhiteSpace(safeAssistantContent)
                    ? "Completed without additional commentary."
                    : safeAssistantContent;
                return ("succeeded", "completed", final);
            }

            // Dispatch ReadOnly batches in parallel; Mutating/Destructive tools sequentially for safety
            List<(ToolCall Call, ToolResult Result, double DurationMs)> results =
                await DispatchToolCallsAsync(response.ToolCalls, toolCtx, gate, role.AllowedTools, ct);

            bool stuckTriggered = false;
            string? stuckSignature = null;

            foreach ((ToolCall call, ToolResult result, double durationMs) in results)
            {
                string serialized = _contextManager.TruncateToolOutput(result.ToJson());
                messages.Add(ChatMessage.Tool(call.Id, call.Name, serialized));

                string sig = $"{call.Name}:{NormalizeArgsKey(call.ArgumentsJson)}";
                lock (counters.Sync)
                {
                    counters.ToolCalls++;
                    if (!result.Success) counters.ToolFailures++;
                    if (result.ErrorCode is "PATH_FORBIDDEN" or "APPROVAL_DENIED" or "INVALID_ARGUMENTS" or "INVALID_JSON" or "TOOL_NOT_ALLOWED" or "UNKNOWN_TOOL")
                    {
                        counters.GuardrailBlocks++;
                    }
                    counters.Steps.Add(new StepOutcome($"{role.Name}:{call.Name}", result.Success ? "ok" : "failed", Math.Round(durationMs, 2), result.ErrorCode));
                }

                if (result.Success)
                {
                    consecutiveFailureCounts.Remove(sig);
                }
                else
                {
                    int count = consecutiveFailureCounts.GetValueOrDefault(sig) + 1;
                    consecutiveFailureCounts[sig] = count;
                    if (count >= _options.MaxIdenticalFailures)
                    {
                        stuckTriggered = true;
                        stuckSignature = $"{call.Name} ({result.ErrorCode})";
                    }
                }

                if (persistCheckpoints)
                {
                    await _memory.AppendSessionEventAsync(toolCtx.RunId, new
                    {
                        type = "tool",
                        role = role.Name,
                        turn,
                        tool = call.Name,
                        success = result.Success,
                        errorCode = result.ErrorCode,
                        durationMs = Math.Round(durationMs, 2)
                    }, ct);
                }
            }

            if (persistCheckpoints)
            {
                await SaveCheckpointAsync(toolCtx, messages, rollingSummary, counters, ct);
            }

            if (stuckTriggered)
            {
                string msg = $"Stopped: identical failing tool call '{stuckSignature}' repeated {_options.MaxIdenticalFailures} times.";
                lock (counters.Sync) { counters.Errors.Add(msg); }
                turnSpan?.SetStatus(ActivityStatusCode.Error, "stuck_loop_detected");
                return ("failed", "stuck_loop_detected", msg);
            }

            if (!nudgeInjected && consecutiveFailureCounts.Values.Any(v => v >= Math.Max(2, _options.MaxIdenticalFailures - 1)))
            {
                nudgeInjected = true;
                messages.Add(ChatMessage.User(
                    "Note: a tool call just failed repeatedly with the same arguments. Do not repeat it identically—inspect the error, search memory, or try a different strategy."));
            }
        }

        string maxMsg = $"Stopped: reached maximum turn limit ({maxTurns}) for role '{role.Name}'.";
        lock (counters.Sync) { counters.Warnings.Add(maxMsg); }
        return ("stopped", "max_turns_exceeded", maxMsg);
    }

    private async Task<List<(ToolCall Call, ToolResult Result, double DurationMs)>> DispatchToolCallsAsync(
        IReadOnlyList<ToolCall> calls,
        ToolExecutionContext toolCtx,
        IApprovalGate gate,
        IReadOnlySet<string>? allowedNames,
        CancellationToken ct)
    {
        bool allReadOnly = calls.Count > 1 && calls.All(c =>
            _tools.TryGetTool(c.Name, out ITool tool) && tool.RiskLevel == ToolRiskLevel.ReadOnly && c.Name != "delegate_to_specialist");

        if (allReadOnly)
        {
            Task<(ToolCall, ToolResult, double)>[] tasks = calls.Select(async call =>
            {
                var sw = Stopwatch.StartNew();
                ToolResult res = await _tools.ExecuteAsync(call.Name, call.ArgumentsJson, toolCtx, gate, allowedNames, ct);
                sw.Stop();
                return (call, res, sw.Elapsed.TotalMilliseconds);
            }).ToArray();

            return [.. await Task.WhenAll(tasks)];
        }

        var results = new List<(ToolCall, ToolResult, double)>(calls.Count);
        foreach (ToolCall call in calls)
        {
            var sw = Stopwatch.StartNew();
            ToolResult res = await _tools.ExecuteAsync(call.Name, call.ArgumentsJson, toolCtx, gate, allowedNames, ct);
            sw.Stop();
            results.Add((call, res, sw.Elapsed.TotalMilliseconds));
        }
        return results;
    }

    private async Task<LlmResponse> CallLlmWithSpanAsync(
        LlmRequest request,
        string roleName,
        string runId,
        RunCounters counters,
        CancellationToken ct)
    {
        using Activity? span = Telemetry.ActivitySource.StartActivity("llm.complete");
        span?.SetTag("agent.run_id", runId);
        span?.SetTag("agent.role", roleName);
        span?.SetTag("gen_ai.system", _llm.ProviderName);
        span?.SetTag("gen_ai.request.model", _llm.ModelName);
        span?.SetTag("llm.message_count", request.Messages.Count);
        span?.SetTag("llm.tool_count", request.Tools.Count);

        var sw = Stopwatch.StartNew();
        LlmResponse response = await _llm.CompleteAsync(request, ct);
        sw.Stop();

        lock (counters.Sync)
        {
            counters.LlmCalls++;
            counters.InputTokens += response.Usage.InputTokens;
            counters.OutputTokens += response.Usage.OutputTokens;
        }

        Telemetry.LlmCalls.Add(1, new KeyValuePair<string, object?>("provider", _llm.ProviderName));
        Telemetry.LlmTokensInput.Add(response.Usage.InputTokens, new KeyValuePair<string, object?>("model", _llm.ModelName));
        Telemetry.LlmTokensOutput.Add(response.Usage.OutputTokens, new KeyValuePair<string, object?>("model", _llm.ModelName));
        Telemetry.LlmLatencyMs.Record(sw.Elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("provider", _llm.ProviderName));

        span?.SetTag("gen_ai.usage.input_tokens", response.Usage.InputTokens);
        span?.SetTag("gen_ai.usage.output_tokens", response.Usage.OutputTokens);
        span?.SetTag("gen_ai.response.finish_reason", response.FinishReason);
        span?.SetTag("llm.tool_calls_returned", response.ToolCalls.Count);
        return response;
    }

    private async Task<string> SummarizeWithLlmAsync(string prompt, string runId, RunCounters counters, CancellationToken ct)
    {
        using Activity? span = Telemetry.ActivitySource.StartActivity("agent.compact");
        span?.SetTag("agent.run_id", runId);
        LlmResponse res = await CallLlmWithSpanAsync(
            new LlmRequest("You produce terse, accurate factual summaries of migration tool execution logs. Never invent details.", [ChatMessage.User(prompt)], [], Temperature: 0.0, MaxOutputTokens: 400),
            "compactor",
            runId,
            counters,
            ct);
        return res.Content;
    }

    private async Task RunReflectionAsync(
        MigrationRequest request,
        string runId,
        string finalSummary,
        MigrationPlan? plan,
        RunCounters counters,
        CancellationToken ct)
    {
        try
        {
            using Activity? span = Telemetry.ActivitySource.StartActivity("agent.reflect");
            span?.SetTag("agent.run_id", runId);
            string prompt = $"Based on this completed migration of database '{request.DatabaseName}', extract 0 to 2 concise, reusable lessons (one per line, no secrets, no generic filler). Reply 'NONE' if nothing novel was learned.\n\nSummary:\n{finalSummary}\n\nPlan:\n{plan?.FormatMarkdown() ?? "(none)"}";
            LlmResponse res = await CallLlmWithSpanAsync(
                new LlmRequest("Extract only concrete, non-obvious, reusable engineering lessons. Reply NONE if none exist.", [ChatMessage.User(prompt)], [], Temperature: 0.0, MaxOutputTokens: 200),
                "reflector",
                runId,
                counters,
                ct);

            if (string.IsNullOrWhiteSpace(res.Content) || res.Content.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            foreach (string raw in res.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(2))
            {
                string lesson = raw.TrimStart('-', '*', '•', ' ');
                if (lesson.Length >= 15 && !lesson.Equals("NONE", StringComparison.OrdinalIgnoreCase))
                {
                    await _memory.SaveMemoryAsync("lesson", lesson, request.DatabaseName, ["reflection", request.DatabaseName.ToLowerInvariant()], 0.85, ct);
                }
            }
        }
        catch
        {
            // Reflection is best-effort and must never fail a completed migration.
        }
    }

    private Task SaveCheckpointAsync(
        ToolExecutionContext ctx,
        List<ChatMessage> messages,
        string? rollingSummary,
        RunCounters counters,
        CancellationToken ct)
    {
        if (ctx.DryRun) return Task.CompletedTask;
        int turns, inTok, outTok;
        lock (counters.Sync)
        {
            turns = counters.Turns;
            inTok = counters.InputTokens;
            outTok = counters.OutputTokens;
        }

        return _memory.SaveCheckpointAsync(new RunCheckpoint
        {
            RunId = ctx.RunId,
            Mode = "agent",
            SolutionName = ctx.Request.SolutionName,
            OutputDirectory = ctx.Request.OutputDirectory,
            Database = ctx.Request.DatabaseName,
            Plan = ctx.ActivePlan,
            RollingSummary = rollingSummary,
            Messages = [.. messages],
            TurnsCompleted = turns,
            InputTokens = inTok,
            OutputTokens = outTok
        }, ct);
    }

    private static string BuildInitialUserPrompt(MigrationRequest request, string goal)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Goal: {goal}");
        sb.AppendLine();
        sb.AppendLine("Parameters (connection string is securely injected into tools and intentionally omitted from prompt text):");
        sb.AppendLine($"- Database: {request.DatabaseName}");
        sb.AppendLine($"- SolutionName: {request.SolutionName}");
        sb.AppendLine($"- OutputDirectory: {request.OutputDirectory}");
        sb.AppendLine($"- CompatibilityLevel: {request.CompatibilityLevel}");
        sb.AppendLine($"- SkipApi: {request.SkipApi}");
        sb.AppendLine($"- SkipTests: {request.SkipTests}");
        sb.AppendLine($"- DryRun: {request.DryRun}");
        sb.AppendLine($"- Force: {request.Force}");
        if (request.Tables.Count > 0)
        {
            sb.AppendLine($"- Tables: {string.Join(", ", request.Tables)}");
        }
        return sb.ToString().TrimEnd();
    }

    private static string NormalizeArgsKey(string argsJson)
    {
        if (string.IsNullOrWhiteSpace(argsJson)) return "{}";
        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            return doc.RootElement.GetRawText();
        }
        catch
        {
            return argsJson.Trim();
        }
    }
}
