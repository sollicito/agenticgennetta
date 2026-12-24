using CodeGenNetta.Agent;
using CodeGenNetta.Configuration;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Llm;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using CodeGenNetta.Tools;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CodeGenNetta.Tests;

public sealed class ModelRouterTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_route_{Guid.NewGuid():N}");
    private readonly FileSystem _fs = new();

    public ModelRouterTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    private sealed class NamedStubLlm(string provider, string model, Func<LlmRequest, LlmResponse>? handler = null) : ILlmClient
    {
        public string ProviderName => provider;
        public string ModelName => model;
        public int Calls { get; private set; }

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
        {
            Calls++;
            if (handler is not null)
            {
                return Task.FromResult(handler(request));
            }
            return Task.FromResult(new LlmResponse("ok", [], new TokenUsage(100, 50), "stop", provider, model));
        }
    }

    private static ComplexityModelRouter CreateTestRouter() => new(
        new NamedStubLlm("gemini", "gemini-2.5-flash-lite"),
        new NamedStubLlm("gemini", "gemini-2.5-flash"),
        new NamedStubLlm("gemini", "gemini-2.5-pro"));

    [Fact]
    public void Router_RoutesTasksByBaseComplexityTier()
    {
        ComplexityModelRouter router = CreateTestRouter();

        router.Select(new RoutingContext("compactor", LlmTaskKind.Compaction, EstimatedContextTokens: 20_000, MaxContextTokens: 24_000))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Fast && d.Model == "gemini-2.5-flash-lite");

        router.Select(new RoutingContext("reflector", LlmTaskKind.Reflection))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Fast && d.Model == "gemini-2.5-flash-lite");

        router.Select(new RoutingContext("code_scaffolder", LlmTaskKind.Scaffolding, PreferredTier: ModelTier.Fast))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Fast && d.Model == "gemini-2.5-flash-lite");

        router.Select(new RoutingContext("supervisor", LlmTaskKind.Execution, Turn: 2, HasActivePlan: true, ToolCount: 25))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Fast && d.Model == "gemini-2.5-flash-lite");

        router.Select(new RoutingContext("schema_analyst", LlmTaskKind.Analysis, ToolCount: 5, PreferredTier: ModelTier.Balanced))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Balanced && d.Model == "gemini-2.5-flash");

        router.Select(new RoutingContext("test_auditor", LlmTaskKind.TestAudit, ToolCount: 9, PreferredTier: ModelTier.Balanced))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Balanced && d.Model == "gemini-2.5-flash");

        router.Select(new RoutingContext("supervisor", LlmTaskKind.Planning, Turn: 1, HasActivePlan: false, ToolCount: 25))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Reasoning && d.Model == "gemini-2.5-pro");

        router.Select(new RoutingContext("build_repair", LlmTaskKind.BuildRepair, PreferredTier: ModelTier.Reasoning))
            .Should().Match<RoutingDecision>(d => d.Tier == ModelTier.Reasoning && d.Model == "gemini-2.5-pro");
    }

    [Fact]
    public void Router_EscalatesOnFailuresContextPressureSchemaSizeAndKeywords()
    {
        ComplexityModelRouter router = CreateTestRouter();

        // Single failure escalates Fast scaffolding -> Balanced
        RoutingDecision oneFail = router.Select(new RoutingContext(
            "code_scaffolder", LlmTaskKind.Scaffolding, PreviousTurnHadFailure: true, ConsecutiveFailures: 1, PreferredTier: ModelTier.Fast));
        oneFail.Tier.Should().Be(ModelTier.Balanced);
        oneFail.WasEscalated.Should().BeTrue();
        oneFail.Reason.Should().Contain("streak_failures=1");

        // Two consecutive failures escalate Fast scaffolding -> Reasoning
        RoutingDecision twoFail = router.Select(new RoutingContext(
            "code_scaffolder", LlmTaskKind.Scaffolding, PreviousTurnHadFailure: true, ConsecutiveFailures: 2, PreferredTier: ModelTier.Fast));
        twoFail.Tier.Should().Be(ModelTier.Reasoning);
        twoFail.WasEscalated.Should().BeTrue();

        // Large schema + complex diagnostic keywords escalate Balanced analysis -> Reasoning
        RoutingDecision complexSchema = router.Select(new RoutingContext(
            "schema_analyst", LlmTaskKind.Analysis, ScopedModelCount: 25, PromptHint: "Investigate circular composite keys", PreferredTier: ModelTier.Balanced));
        complexSchema.Tier.Should().Be(ModelTier.Reasoning);
        complexSchema.WasEscalated.Should().BeTrue();
        complexSchema.Reason.Should().Contain("complex_keywords");

        // High context ratio escalates routine Execution -> Balanced
        RoutingDecision bigCtx = router.Select(new RoutingContext(
            "supervisor", LlmTaskKind.Execution, Turn: 4, HasActivePlan: true, EstimatedContextTokens: 18_000, MaxContextTokens: 24_000));
        bigCtx.Tier.Should().Be(ModelTier.Balanced);
        bigCtx.WasEscalated.Should().BeTrue();
    }

    [Fact]
    public void Router_DowngradesNearTokenBudget_ExceptForBuildRepair()
    {
        ComplexityModelRouter router = CreateTestRouter();

        RoutingDecision planNearCap = router.Select(new RoutingContext(
            "supervisor", LlmTaskKind.Planning, Turn: 1, HasActivePlan: false, TokensUsed: 105_000, MaxTokenBudget: 120_000));
        planNearCap.Tier.Should().Be(ModelTier.Balanced);
        planNearCap.WasDowngraded.Should().BeTrue();
        planNearCap.Reason.Should().Contain("downgrade");

        RoutingDecision analysisNearCap = router.Select(new RoutingContext(
            "schema_analyst", LlmTaskKind.Analysis, TokensUsed: 105_000, MaxTokenBudget: 120_000));
        analysisNearCap.Tier.Should().Be(ModelTier.Fast);
        analysisNearCap.WasDowngraded.Should().BeTrue();

        RoutingDecision repairNearCap = router.Select(new RoutingContext(
            "build_repair", LlmTaskKind.BuildRepair, TokensUsed: 105_000, MaxTokenBudget: 120_000));
        repairNearCap.Tier.Should().Be(ModelTier.Reasoning);
        repairNearCap.WasDowngraded.Should().BeFalse();
    }

    [Fact]
    public void LlmClientFactory_TryCreateRouter_ConfiguresTiersAndHonorsOverrides()
    {
        var opts = new AgentOptions();

        (IModelRouter? gem, string? errG) = LlmClientFactory.TryCreateRouter(opts, getEnv: k => k == "GEMINI_API_KEY" ? "key1" : null);
        errG.Should().BeNull();
        gem!.IsRoutingEnabled.Should().BeTrue();
        gem.IsPinnedOverride.Should().BeFalse();
        gem.GetClient(ModelTier.Fast).ModelName.Should().Be("gemini-2.5-flash-lite");
        gem.GetClient(ModelTier.Balanced).ModelName.Should().Be("gemini-2.5-flash");
        gem.GetClient(ModelTier.Reasoning).ModelName.Should().Be("gemini-2.5-pro");

        (IModelRouter? oai, string? errO) = LlmClientFactory.TryCreateRouter(opts, getEnv: k => k == "OPENAI_API_KEY" ? "key2" : null);
        errO.Should().BeNull();
        oai!.IsRoutingEnabled.Should().BeTrue();
        oai.GetClient(ModelTier.Fast).ModelName.Should().Be("gpt-4.1-nano");
        oai.GetClient(ModelTier.Balanced).ModelName.Should().Be("gpt-4o-mini");
        oai.GetClient(ModelTier.Reasoning).ModelName.Should().Be("gpt-4o");

        // Explicit --model pins all tiers
        (IModelRouter? pinned, _) = LlmClientFactory.TryCreateRouter(opts, modelOverride: "custom-model", getEnv: k => k == "GEMINI_API_KEY" ? "key1" : null);
        pinned!.IsRoutingEnabled.Should().BeFalse();
        pinned.IsPinnedOverride.Should().BeTrue();
        pinned.GetClient(ModelTier.Fast).ModelName.Should().Be("custom-model");
        pinned.GetClient(ModelTier.Reasoning).ModelName.Should().Be("custom-model");
        pinned.Select(new RoutingContext("build_repair", LlmTaskKind.BuildRepair)).Model.Should().Be("custom-model");

        // --no-model-routing uses balanced model across tiers without pinned flag
        (IModelRouter? disabled, _) = LlmClientFactory.TryCreateRouter(opts, disableModelRouting: true, getEnv: k => k == "GEMINI_API_KEY" ? "key1" : null);
        disabled!.IsRoutingEnabled.Should().BeFalse();
        disabled.IsPinnedOverride.Should().BeFalse();
        disabled.GetClient(ModelTier.Reasoning).ModelName.Should().Be("gemini-2.5-flash");

        // Explicit tier overrides keep routing enabled
        (IModelRouter? custom, _) = LlmClientFactory.TryCreateRouter(
            opts, modelOverride: "my-mid", fastModelOverride: "my-fast", reasoningModelOverride: "my-pro",
            getEnv: k => k == "GEMINI_API_KEY" ? "key1" : null);
        custom!.IsRoutingEnabled.Should().BeTrue();
        custom.GetClient(ModelTier.Fast).ModelName.Should().Be("my-fast");
        custom.GetClient(ModelTier.Balanced).ModelName.Should().Be("my-mid");
        custom.GetClient(ModelTier.Reasoning).ModelName.Should().Be("my-pro");
    }

    [Fact]
    public void Telemetry_EstimateCostUsd_MatchesMostSpecificModelNameFirst()
    {
        Telemetry.EstimateCostUsd("gemini-2.5-flash-lite", 1_000_000, 1_000_000).Should().BeApproximately(0.50, 0.0001);
        Telemetry.EstimateCostUsd("gemini-2.5-flash", 1_000_000, 1_000_000).Should().BeApproximately(0.75, 0.0001);
        Telemetry.EstimateCostUsd("gemini-2.5-pro", 1_000_000, 1_000_000).Should().BeApproximately(11.25, 0.0001);
        Telemetry.EstimateCostUsd("gpt-4.1-nano", 1_000_000, 1_000_000).Should().BeApproximately(0.50, 0.0001);
        Telemetry.EstimateCostUsd("gpt-4.1-mini", 1_000_000, 1_000_000).Should().BeApproximately(2.00, 0.0001);
        Telemetry.EstimateCostUsd("gpt-4.1", 1_000_000, 1_000_000).Should().BeApproximately(10.00, 0.0001);
    }

    [Fact]
    public void CliParser_ParsesModelRoutingFlags()
    {
        CliParseResult r = CliParser.Parse([
            "agent", "Server=.;Database=Shop;",
            "--model-fast", "gemini-2.5-flash-lite",
            "--model-reasoning", "gemini-2.5-pro",
            "--no-model-routing"
        ]);
        r.Command.Should().Be(CliCommandKind.Agent);
        r.FastModel.Should().Be("gemini-2.5-flash-lite");
        r.ReasoningModel.Should().Be("gemini-2.5-pro");
        r.DisableModelRouting.Should().BeTrue();
    }

    [Fact]
    public async Task MigrationAgent_RoutesAcrossAllThreeTiers_AndTracksPerModelCost()
    {
        string work = Path.Combine(_tempDir, "work");
        Directory.CreateDirectory(work);
        var memory = new JsonMemoryStore(Path.Combine(_tempDir, ".state"), _fs);
        var pipeline = new MigrationPipeline(new Mock<IProcessRunner>().Object, _fs, new ModelEnricher(_fs), new ModelAnalyzer(_fs), memory, NullLogger<MigrationPipeline>.Instance);

        var script = new Queue<(string Content, ToolCall[] Calls)>(
        [
            ("Planning.", [new ToolCall("1", "record_plan", """{"goal":"Migrate Shop","steps":[{"id":"s1","title":"Inspect","status":"in_progress"}]}""")]),
            ("Delegating analysis.", [new ToolCall("2", "delegate_to_specialist", """{"role":"schema_analyst","task":"List entity names in workspace."}""")]),
            ("Found Product entity.", []),
            ("Delegating repair check.", [new ToolCall("3", "delegate_to_specialist", """{"role":"build_repair","task":"Verify build compiles cleanly."}""")]),
            ("Build is healthy.", []),
            ("All done.", []),
            ("NONE", [])
        ]);

        var traceModels = new List<string>();
        LlmResponse Next(string model)
        {
            traceModels.Add(model);
            (string content, ToolCall[] calls) = script.Dequeue();
            return new LlmResponse(content, calls, new TokenUsage(1000, 200), calls.Length > 0 ? "tool_calls" : "stop", "gemini", model);
        }

        var router = new ComplexityModelRouter(
            new NamedStubLlm("gemini", "gemini-2.5-flash-lite", _ => Next("gemini-2.5-flash-lite")),
            new NamedStubLlm("gemini", "gemini-2.5-flash", _ => Next("gemini-2.5-flash")),
            new NamedStubLlm("gemini", "gemini-2.5-pro", _ => Next("gemini-2.5-pro")));

        var agent = new MigrationAgent(router, new ToolRegistry(MigrationTools.CreateAll()), pipeline, _fs, memory, new ContextManager(), new AgentOptions { EnableReflection = true }, NullLogger<MigrationAgent>.Instance);
        var req = MigrationRequest.CreateValidated("Server=.;Database=Shop;", "ShopApp", work, force: true);

        AgentRunResult res = await agent.RunAsync(req, customGoal: "Migrate Shop database.", approvalGate: new AutoApproveGate(), runId: "run-route");

        res.Report.Status.Should().Be("succeeded");
        res.Report.ModelRoutingEnabled.Should().BeTrue();
        res.Report.ModelFallbacks.Should().Be(0);
        traceModels.Should().Equal(
            "gemini-2.5-pro",        // supervisor planning (turn 1)
            "gemini-2.5-flash-lite", // supervisor execution (turn 2)
            "gemini-2.5-flash",      // schema_analyst
            "gemini-2.5-flash-lite", // supervisor execution (turn 3)
            "gemini-2.5-pro",        // build_repair
            "gemini-2.5-flash-lite", // supervisor final (turn 4)
            "gemini-2.5-flash-lite"  // reflector
        );

        res.Report.ModelUsage.Should().ContainKeys("gemini-2.5-pro", "gemini-2.5-flash", "gemini-2.5-flash-lite");
        res.Report.ModelUsage["gemini-2.5-pro"].Calls.Should().Be(2);
        res.Report.ModelUsage["gemini-2.5-flash"].Calls.Should().Be(1);
        res.Report.ModelUsage["gemini-2.5-flash-lite"].Calls.Should().Be(4);
        res.Report.RoutingDecisions.Should().HaveCount(7);
        res.Report.RoutingDecisions[0].Tier.Should().Be("reasoning");
        res.Report.RoutingDecisions[2].Tier.Should().Be("balanced");
        res.Report.RoutingDecisions[6].Role.Should().Be("reflector");
        res.Report.RoutingDecisions[6].Tier.Should().Be("fast");

        double expectedCost =
            Telemetry.EstimateCostUsd("gemini-2.5-pro", 2000, 400) +
            Telemetry.EstimateCostUsd("gemini-2.5-flash", 1000, 200) +
            Telemetry.EstimateCostUsd("gemini-2.5-flash-lite", 4000, 800);
        res.Report.EstimatedCostUsd.Should().BeApproximately(Math.Round(expectedCost, 6), 0.000002);
    }

    [Fact]
    public async Task MigrationAgent_FallsBackToBalancedModel_WhenRoutedModelThrowsHttpError()
    {
        string work = Path.Combine(_tempDir, "fb");
        Directory.CreateDirectory(work);
        var memory = new JsonMemoryStore(Path.Combine(_tempDir, ".state-fb"), _fs);
        var pipeline = new MigrationPipeline(new Mock<IProcessRunner>().Object, _fs, new ModelEnricher(_fs), new ModelAnalyzer(_fs), memory, NullLogger<MigrationPipeline>.Instance);

        var router = new ComplexityModelRouter(
            new NamedStubLlm("gemini", "gemini-2.5-flash-lite"),
            new NamedStubLlm("gemini", "gemini-2.5-flash", _ => new LlmResponse("Done via fallback.", [], new TokenUsage(100, 20), "stop", "gemini", "gemini-2.5-flash")),
            new NamedStubLlm("gemini", "gemini-2.5-pro", _ => throw new HttpRequestException("Gemini API error 429: quota exceeded")));

        var agent = new MigrationAgent(router, new ToolRegistry(MigrationTools.CreateAll()), pipeline, _fs, memory, new ContextManager(), new AgentOptions { EnableReflection = false }, NullLogger<MigrationAgent>.Instance);
        var req = MigrationRequest.CreateValidated("Server=.;Database=Shop;", "ShopApp", work, dryRun: true, force: true);

        AgentRunResult res = await agent.RunAsync(req, approvalGate: new AutoApproveGate(), runId: "run-fb");

        res.Report.Status.Should().Be("succeeded");
        res.Report.ModelFallbacks.Should().Be(1);
        res.Report.RoutingDecisions.Should().ContainSingle();
        res.Report.RoutingDecisions[0].FallbackUsed.Should().BeTrue();
        res.Report.RoutingDecisions[0].Model.Should().Be("gemini-2.5-flash");
        res.Report.RoutingDecisions[0].Reason.Should().Contain("fallback_from=gemini-2.5-pro");
        res.Report.ModelUsage.Should().ContainKey("gemini-2.5-flash");
        res.Report.ModelUsage.Should().NotContainKey("gemini-2.5-pro");
    }
}
