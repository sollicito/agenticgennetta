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
    private readonly IModelRouter _router;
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
        public double EstimatedCostUsd;
        public int ModelEscalations;
        public int ModelDowngrades;
        public int ModelFallbacks;
        public int ToolCalls;
        public int ToolFailures;
        public int Delegations;
        public int Compactions;
        public int GuardrailBlocks;
        public int TotalTokens => InputTokens + OutputTokens;
        public readonly Dictionary<string, ModelUsageSummary> ModelUsage = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<RoutingDecisionRecord> RoutingDecisions = [];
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
        : this(ComplexityModelRouter.Single(llm), tools, pipeline, fs, memory, contextManager, options, logger)
    {
    }

    public MigrationAgent(
        IModelRouter router,
        ToolRegistry tools,
        MigrationPipeline pipeline,
        IFileSystem fs,
        IMemoryStore memory,
        ContextManager contextManager,
        AgentOptions options,
        ILogger<MigrationAgent> logger)
    {
        _router = router;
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

        ILlmClient defaultClient = _router.DefaultClient;
        using Activity? rootSpan = Telemetry.ActivitySource.StartActivity("agent.run");
        rootSpan?.SetTag("agent.run_id", effectiveRunId);
        rootSpan?.SetBaggage("agent.run_id", effectiveRunId);
        rootSpan?.SetTag("agent.role", SpecialistRoles.Supervisor.Name);
        rootSpan?.SetTag("gen_ai.system", defaultClient.ProviderName);
        rootSpan?.SetTag("gen_ai.request.model", defaultClient.ModelName);
        rootSpan?.SetTag("llm.routing.enabled", _router.IsRoutingEnabled);
        rootSpan?.SetTag("llm.routing.fast_model", _router.GetClient(ModelTier.Fast).ModelName);
        rootSpan?.SetTag("llm.routing.balanced_model", defaultClient.ModelName);
        rootSpan?.SetTag("llm.routing.reasoning_model", _router.GetClient(ModelTier.Reasoning).ModelName);
        rootSpan?.SetTag("migration.database", request.DatabaseName);
        rootSpan?.SetTag("migration.solution", request.SolutionName);
        rootSpan?.SetTag("migration.dry_run", request.DryRun);

        Telemetry.AgentRuns.Add(1, new KeyValuePair<string, object?>("provider", defaultClient.ProviderName));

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
            counters.EstimatedCostUsd = Telemetry.EstimateCostUsd(defaultClient.ModelName, resumed.InputTokens, resumed.OutputTokens);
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
            promptHint: goal,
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

        double cost = Math.Round(counters.EstimatedCostUsd, 6);
        rootSpan?.SetTag("gen_ai.usage.input_tokens", counters.InputTokens);
        rootSpan?.SetTag("gen_ai.usage.output_tokens", counters.OutputTokens);
        rootSpan?.SetTag("agent.turns", counters.Turns);
        rootSpan?.SetTag("agent.stop_reason", stopReason);
        rootSpan?.SetTag("llm.routing.escalations", counters.ModelEscalations);
        rootSpan?.SetTag("llm.routing.downgrades", counters.ModelDowngrades);
        rootSpan?.SetTag("llm.routing.fallbacks", counters.ModelFallbacks);

        var report = new RunReport
        {
            RunId = effectiveRunId,
            Mode = "agent",
            Database = rootToolContext.Request.DatabaseName,
            OutputName = rootToolContext.Request.SolutionName,
            OutputDirectory = rootToolContext.Request.OutputDirectory,
            Provider = defaultClient.ProviderName,
            Model = defaultClient.ModelName,
            ModelRoutingEnabled = _router.IsRoutingEnabled,
            ModelEscalations = counters.ModelEscalations,
            ModelDowngrades = counters.ModelDowngrades,
            ModelFallbacks = counters.ModelFallbacks,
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
            ModelUsage = counters.ModelUsage.ToDictionary(
                kv => kv.Key,
                kv => kv.Value with { EstimatedCostUsd = Math.Round(kv.Value.EstimatedCostUsd, 6) },
                StringComparer.OrdinalIgnoreCase),
            RoutingDecisions = [.. counters.RoutingDecisions],
            ToolCalls = counters.ToolCalls,
            ToolFailures = counters.ToolFailures,
            Delegations = counters.Delegations,
            Compactions = counters.Compactions,
            GuardrailBlocks = counters.GuardrailBlocks,
            TraceFile = traceFile,
            DatabaseAudit = rootToolContext.LastAuditReport,
            PreMigration = rootToolContext.LastPreMigrationResult,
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
            LastSchemaSnapshot = parentCtx.LastSchemaSnapshot,
            LastAuditReport = parentCtx.LastAuditReport,
            LastPreMigrationPlan = parentCtx.LastPreMigrationPlan,
            LastPreMigrationResult = parentCtx.LastPreMigrationResult,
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
            promptHint: task,
            ct: ct);

        // Propagate discovered models and schema audit/pre-migration artifacts back to supervisor
        if (childCtx.ScopedModels.Count > 0)
        {
            parentCtx.ScopedModels = childCtx.ScopedModels;
        }
        if (childCtx.LastSchemaSnapshot is not null) parentCtx.LastSchemaSnapshot = childCtx.LastSchemaSnapshot;
        if (childCtx.LastAuditReport is not null) parentCtx.LastAuditReport = childCtx.LastAuditReport;
        if (childCtx.LastPreMigrationPlan is not null) parentCtx.LastPreMigrationPlan = childCtx.LastPreMigrationPlan;
        if (childCtx.LastPreMigrationResult is not null) parentCtx.LastPreMigrationResult = childCtx.LastPreMigrationResult;
        parentCtx.Request = childCtx.Request;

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
        string? promptHint,
        CancellationToken ct)
    {
        IReadOnlyList<ToolDefinition> toolDefs = _tools.GetDefinitions(role.AllowedTools);
        var consecutiveFailureCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        bool previousTurnHadFailure = false;
        int consecutiveFailedTurns = 0;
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

            bool hasActivePlan = toolCtx.ActivePlan is { Steps.Count: > 0 };
            int estimatedContextTokens = ContextManager.EstimateTokens(dynamicSystem, messages);
            int currentTokens;
            lock (counters.Sync) { currentTokens = counters.TotalTokens; }

            var routingContext = new RoutingContext(
                RoleName: role.Name,
                TaskKind: ClassifyTaskKind(role, turn, hasActivePlan, previousTurnHadFailure),
                Turn: turn,
                HasActivePlan: hasActivePlan,
                EstimatedContextTokens: estimatedContextTokens,
                MaxContextTokens: _options.MaxContextTokens,
                ToolCount: toolDefs.Count,
                ScopedModelCount: toolCtx.ScopedModels.Count,
                ConsecutiveFailures: consecutiveFailedTurns,
                PreviousTurnHadFailure: previousTurnHadFailure,
                TokensUsed: currentTokens,
                MaxTokenBudget: _options.MaxTokenBudget,
                PreferredTier: role.Name.Equals(SpecialistRoles.Supervisor.Name, StringComparison.OrdinalIgnoreCase) ? null : role.DefaultTier,
                PromptHint: promptHint);

            LlmResponse response;
            RoutingDecision routingDecision;
            bool fallbackUsed;
            try
            {
                (response, routingDecision, fallbackUsed) = await CallLlmWithSpanAsync(
                    new LlmRequest(dynamicSystem, [.. messages], toolDefs, role.Temperature),
                    role.Name,
                    routingContext,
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

            string effectiveTier = (fallbackUsed ? ModelTier.Balanced : routingDecision.Tier).ToString().ToLowerInvariant();
            string effectiveModel = string.IsNullOrWhiteSpace(response.Model) ? routingDecision.Model : response.Model;
            turnSpan?.SetTag("gen_ai.request.model", effectiveModel);
            turnSpan?.SetTag("llm.routing.tier", effectiveTier);
            turnSpan?.SetTag("llm.routing.complexity_score", routingDecision.ComplexityScore);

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
                    model = effectiveModel,
                    tier = effectiveTier,
                    complexityScore = routingDecision.ComplexityScore,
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
            previousTurnHadFailure = results.Any(r => !r.Result.Success);
            consecutiveFailedTurns = previousTurnHadFailure ? consecutiveFailedTurns + 1 : 0;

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

    private async Task<(LlmResponse Response, RoutingDecision Decision, bool FallbackUsed)> CallLlmWithSpanAsync(
        LlmRequest request,
        string roleName,
        RoutingContext routingContext,
        string runId,
        RunCounters counters,
        CancellationToken ct)
    {
        RoutingDecision decision = _router.Select(routingContext);
        ILlmClient activeClient = decision.Client;
        bool fallbackUsed = false;

        using Activity? span = Telemetry.ActivitySource.StartActivity("llm.complete");
        span?.SetTag("agent.run_id", runId);
        span?.SetTag("agent.role", roleName);
        span?.SetTag("gen_ai.system", activeClient.ProviderName);
        span?.SetTag("gen_ai.request.model", activeClient.ModelName);
        span?.SetTag("llm.routing.tier", decision.Tier.ToString().ToLowerInvariant());
        span?.SetTag("llm.routing.task_kind", routingContext.TaskKind.ToString());
        span?.SetTag("llm.routing.complexity_score", decision.ComplexityScore);
        span?.SetTag("llm.routing.reason", decision.Reason);
        span?.SetTag("llm.routing.escalated", decision.WasEscalated);
        span?.SetTag("llm.routing.downgraded", decision.WasDowngraded);
        span?.SetTag("llm.routing.fallback_used", false);
        span?.SetTag("llm.message_count", request.Messages.Count);
        span?.SetTag("llm.tool_count", request.Tools.Count);

        var sw = Stopwatch.StartNew();
        LlmResponse response;
        try
        {
            response = await activeClient.CompleteAsync(request, ct);
        }
        catch (HttpRequestException ex) when (!ct.IsCancellationRequested &&
                                              !decision.IsPinnedOverride &&
                                              !activeClient.ModelName.Equals(_router.DefaultClient.ModelName, StringComparison.OrdinalIgnoreCase))
        {
            fallbackUsed = true;
            string failedModel = activeClient.ModelName;
            activeClient = _router.DefaultClient;
            span?.SetTag("llm.routing.fallback_from", failedModel);
            span?.SetTag("llm.routing.fallback_used", true);
            span?.SetTag("llm.routing.tier", ModelTier.Balanced.ToString().ToLowerInvariant());
            span?.SetTag("gen_ai.request.model", activeClient.ModelName);
            _logger.LogWarning(
                "Model routing fallback for {Role} ({Tier}): {FailedModel} failed ({Error}); retrying with default {FallbackModel}",
                roleName, decision.Tier, failedModel, SecretRedactor.Redact(ex.Message), activeClient.ModelName);
            response = await activeClient.CompleteAsync(request, ct);
        }
        sw.Stop();

        string actualModel = string.IsNullOrWhiteSpace(response.Model) ? activeClient.ModelName : response.Model;
        string actualProvider = string.IsNullOrWhiteSpace(response.Provider) ? activeClient.ProviderName : response.Provider;
        ModelTier effectiveTier = fallbackUsed ? ModelTier.Balanced : decision.Tier;
        string tierTag = effectiveTier.ToString().ToLowerInvariant();
        double callCost = Telemetry.EstimateCostUsd(actualModel, response.Usage.InputTokens, response.Usage.OutputTokens);

        lock (counters.Sync)
        {
            counters.LlmCalls++;
            counters.InputTokens += response.Usage.InputTokens;
            counters.OutputTokens += response.Usage.OutputTokens;
            counters.EstimatedCostUsd += callCost;
            if (decision.WasEscalated) counters.ModelEscalations++;
            if (decision.WasDowngraded) counters.ModelDowngrades++;
            if (fallbackUsed) counters.ModelFallbacks++;

            if (counters.ModelUsage.TryGetValue(actualModel, out ModelUsageSummary? existing))
            {
                counters.ModelUsage[actualModel] = existing with
                {
                    Calls = existing.Calls + 1,
                    InputTokens = existing.InputTokens + response.Usage.InputTokens,
                    OutputTokens = existing.OutputTokens + response.Usage.OutputTokens,
                    EstimatedCostUsd = existing.EstimatedCostUsd + callCost
                };
            }
            else
            {
                counters.ModelUsage[actualModel] = new ModelUsageSummary(
                    actualProvider,
                    actualModel,
                    tierTag,
                    1,
                    response.Usage.InputTokens,
                    response.Usage.OutputTokens,
                    callCost);
            }

            if (counters.RoutingDecisions.Count < 200)
            {
                string recordedReason = fallbackUsed
                    ? $"{decision.Reason}; fallback_from={decision.Model}"
                    : decision.Reason;
                counters.RoutingDecisions.Add(new RoutingDecisionRecord(
                    counters.LlmCalls,
                    roleName,
                    routingContext.TaskKind.ToString(),
                    tierTag,
                    actualModel,
                    decision.ComplexityScore,
                    decision.WasEscalated,
                    decision.WasDowngraded,
                    fallbackUsed,
                    recordedReason));
            }
        }

        if (decision.WasEscalated)
        {
            _logger.LogInformation(
                "Escalated {Role} ({TaskKind}) to {Tier}/{Model} (score={Score}): {Reason}",
                roleName, routingContext.TaskKind, tierTag, actualModel, decision.ComplexityScore, decision.Reason);
        }

        Telemetry.LlmCalls.Add(1,
            new KeyValuePair<string, object?>("provider", actualProvider),
            new KeyValuePair<string, object?>("tier", tierTag));
        Telemetry.ModelRoutings.Add(1,
            new KeyValuePair<string, object?>("tier", tierTag),
            new KeyValuePair<string, object?>("task_kind", routingContext.TaskKind.ToString()),
            new KeyValuePair<string, object?>("model", actualModel),
            new KeyValuePair<string, object?>("escalated", decision.WasEscalated),
            new KeyValuePair<string, object?>("fallback", fallbackUsed));
        Telemetry.LlmTokensInput.Add(response.Usage.InputTokens, new KeyValuePair<string, object?>("model", actualModel));
        Telemetry.LlmTokensOutput.Add(response.Usage.OutputTokens, new KeyValuePair<string, object?>("model", actualModel));
        Telemetry.LlmLatencyMs.Record(sw.Elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("provider", actualProvider));

        span?.SetTag("gen_ai.response.model", actualModel);
        span?.SetTag("gen_ai.usage.input_tokens", response.Usage.InputTokens);
        span?.SetTag("gen_ai.usage.output_tokens", response.Usage.OutputTokens);
        span?.SetTag("gen_ai.response.finish_reason", response.FinishReason);
        span?.SetTag("llm.tool_calls_returned", response.ToolCalls.Count);
        return (response, decision, fallbackUsed);
    }

    private static LlmTaskKind ClassifyTaskKind(AgentRoleSpec role, int turn, bool hasActivePlan, bool previousTurnHadFailure) =>
        role.Name switch
        {
            "schema_analyst" => LlmTaskKind.Analysis,
            "code_scaffolder" => LlmTaskKind.Scaffolding,
            "build_repair" => LlmTaskKind.BuildRepair,
            "test_auditor" => LlmTaskKind.TestAudit,
            "supervisor" => (turn == 1 || !hasActivePlan || previousTurnHadFailure)
                ? LlmTaskKind.Planning
                : LlmTaskKind.Execution,
            _ => LlmTaskKind.Execution
        };

    private async Task<string> SummarizeWithLlmAsync(string prompt, string runId, RunCounters counters, CancellationToken ct)
    {
        using Activity? span = Telemetry.ActivitySource.StartActivity("agent.compact");
        span?.SetTag("agent.run_id", runId);
        int totalTokens;
        lock (counters.Sync) { totalTokens = counters.TotalTokens; }
        var routingCtx = new RoutingContext(
            "compactor",
            LlmTaskKind.Compaction,
            EstimatedContextTokens: ContextManager.EstimateTokens(prompt),
            MaxContextTokens: _options.MaxContextTokens,
            TokensUsed: totalTokens,
            MaxTokenBudget: _options.MaxTokenBudget);
        (LlmResponse res, _, _) = await CallLlmWithSpanAsync(
            new LlmRequest("You produce terse, accurate factual summaries of migration tool execution logs. Never invent details.", [ChatMessage.User(prompt)], [], Temperature: 0.0, MaxOutputTokens: 400),
            "compactor",
            routingCtx,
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
            int totalTokens;
            lock (counters.Sync) { totalTokens = counters.TotalTokens; }
            var routingCtx = new RoutingContext(
                "reflector",
                LlmTaskKind.Reflection,
                EstimatedContextTokens: ContextManager.EstimateTokens(prompt),
                MaxContextTokens: _options.MaxContextTokens,
                TokensUsed: totalTokens,
                MaxTokenBudget: _options.MaxTokenBudget);
            (LlmResponse res, _, _) = await CallLlmWithSpanAsync(
                new LlmRequest("Extract only concrete, non-obvious, reusable engineering lessons. Reply NONE if none exist.", [ChatMessage.User(prompt)], [], Temperature: 0.0, MaxOutputTokens: 200),
                "reflector",
                routingCtx,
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
