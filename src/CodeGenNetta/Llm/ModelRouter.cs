using System.Globalization;
using System.Text.RegularExpressions;

namespace CodeGenNetta.Llm;

public enum ModelTier
{
    Fast = 0,
    Balanced = 1,
    Reasoning = 2
}

public enum LlmTaskKind
{
    Compaction,
    Reflection,
    Scaffolding,
    Execution,
    Analysis,
    TestAudit,
    FinalSummary,
    Planning,
    BuildRepair
}

public sealed record RoutingContext(
    string RoleName,
    LlmTaskKind TaskKind,
    int Turn = 1,
    bool HasActivePlan = false,
    int EstimatedContextTokens = 0,
    int MaxContextTokens = 24_000,
    int ToolCount = 0,
    int ScopedModelCount = 0,
    int ConsecutiveFailures = 0,
    bool PreviousTurnHadFailure = false,
    int TokensUsed = 0,
    int MaxTokenBudget = 120_000,
    ModelTier? PreferredTier = null,
    string? PromptHint = null);

public sealed record RoutingDecision(
    ModelTier Tier,
    ILlmClient Client,
    int ComplexityScore,
    string Reason,
    bool WasEscalated,
    bool WasDowngraded,
    bool IsPinnedOverride)
{
    public string Provider => Client.ProviderName;
    public string Model => Client.ModelName;
}

public interface IModelRouter
{
    bool IsRoutingEnabled { get; }
    bool IsPinnedOverride { get; }
    ILlmClient DefaultClient { get; }
    ILlmClient GetClient(ModelTier tier);
    RoutingDecision Select(RoutingContext context);
}

/// <summary>
/// Dynamically routes each LLM turn to a Fast, Balanced, or Reasoning model tier based on
/// task kind, specialist role, planning state, failure streaks, context size, schema size,
/// diagnostic complexity keywords, and remaining token budget.
/// </summary>
public sealed partial class ComplexityModelRouter : IModelRouter
{
    private readonly ILlmClient _fast;
    private readonly ILlmClient _balanced;
    private readonly ILlmClient _reasoning;

    [GeneratedRegex(
        @"(?i)\b(CS\d{4}|MSB\d{4}|RZ\d{4}|EF\d{4}|circular|composite|conflict|exception|deadlock|rollback|refactor|stack\s*trace|ambiguous|keyless|trigger|cascade)\b",
        RegexOptions.Compiled)]
    private static partial Regex ComplexKeywordRegex();

    public ComplexityModelRouter(
        ILlmClient fastClient,
        ILlmClient balancedClient,
        ILlmClient reasoningClient,
        bool routingEnabled = true,
        bool isPinnedOverride = false)
    {
        _fast = fastClient ?? throw new ArgumentNullException(nameof(fastClient));
        _balanced = balancedClient ?? throw new ArgumentNullException(nameof(balancedClient));
        _reasoning = reasoningClient ?? throw new ArgumentNullException(nameof(reasoningClient));
        IsRoutingEnabled = routingEnabled;
        IsPinnedOverride = isPinnedOverride;
    }

    public static ComplexityModelRouter Single(ILlmClient client) =>
        new(client, client, client, routingEnabled: false, isPinnedOverride: true);

    public bool IsRoutingEnabled { get; }
    public bool IsPinnedOverride { get; }
    public ILlmClient DefaultClient => _balanced;

    public ILlmClient GetClient(ModelTier tier) => tier switch
    {
        ModelTier.Fast => _fast,
        ModelTier.Reasoning => _reasoning,
        _ => _balanced
    };

    public RoutingDecision Select(RoutingContext context)
    {
        (int score, _, ModelTier tier, bool escalated, bool downgraded, string reason) = EvaluateComplexity(context);

        if (!IsRoutingEnabled || IsPinnedOverride)
        {
            string mode = IsPinnedOverride ? "pinned override" : "routing disabled";
            return new RoutingDecision(
                ModelTier.Balanced,
                _balanced,
                score,
                $"{mode} ({_balanced.ModelName}); {reason}",
                WasEscalated: false,
                WasDowngraded: false,
                IsPinnedOverride: IsPinnedOverride);
        }

        return new RoutingDecision(
            tier,
            GetClient(tier),
            score,
            reason,
            escalated,
            downgraded,
            IsPinnedOverride: false);
    }

    public static (int Score, ModelTier BaseTier, ModelTier Tier, bool Escalated, bool Downgraded, string Reason) EvaluateComplexity(RoutingContext ctx)
    {
        int baseScore = ctx.TaskKind switch
        {
            LlmTaskKind.Compaction => 15,
            LlmTaskKind.Scaffolding => 20,
            LlmTaskKind.Reflection => 25,
            LlmTaskKind.Execution => 30,
            LlmTaskKind.FinalSummary => 40,
            LlmTaskKind.Analysis => 50,
            LlmTaskKind.TestAudit => 55,
            LlmTaskKind.Planning => 75,
            LlmTaskKind.BuildRepair => 80,
            _ => 45
        };

        ModelTier baseTier = ScoreToTier(baseScore);
        if (ctx.PreferredTier is ModelTier preferred && preferred > baseTier)
        {
            baseTier = preferred;
            baseScore = Math.Max(baseScore, TierMinScore(preferred));
        }

        // Bounded summarization and reflection stay on the Fast tier unless recovering from failures
        if (ctx.TaskKind is LlmTaskKind.Compaction or LlmTaskKind.Reflection && ctx.ConsecutiveFailures == 0)
        {
            return (baseScore, ModelTier.Fast, ModelTier.Fast, false, false, $"task={ctx.TaskKind}({baseScore}), bounded_summary");
        }

        int score = baseScore;
        var factors = new List<string> { $"task={ctx.TaskKind}({baseScore})" };

        if (!ctx.HasActivePlan && ctx.RoleName.Equals("supervisor", StringComparison.OrdinalIgnoreCase))
        {
            score += 15;
            factors.Add("no_plan(+15)");
        }

        if (ctx.PreviousTurnHadFailure)
        {
            score += 10;
            factors.Add("prev_failure(+10)");
        }

        if (ctx.ConsecutiveFailures > 0)
        {
            int streakBonus = Math.Min(50, ctx.ConsecutiveFailures * 20);
            score += streakBonus;
            factors.Add($"streak_failures={ctx.ConsecutiveFailures}(+{streakBonus})");
        }

        if (ctx.MaxContextTokens > 0)
        {
            double ctxRatio = ctx.EstimatedContextTokens / (double)ctx.MaxContextTokens;
            int pct = (int)Math.Round(ctxRatio * 100);
            if (ctxRatio >= 0.70)
            {
                score += 20;
                factors.Add(string.Create(CultureInfo.InvariantCulture, $"context={pct}%(+20)"));
            }
            else if (ctxRatio >= 0.45)
            {
                score += 10;
                factors.Add(string.Create(CultureInfo.InvariantCulture, $"context={pct}%(+10)"));
            }
        }

        if (ctx.ScopedModelCount >= 20)
        {
            score += 15;
            factors.Add($"models={ctx.ScopedModelCount}(+15)");
        }
        else if (ctx.ScopedModelCount >= 10)
        {
            score += 8;
            factors.Add($"models={ctx.ScopedModelCount}(+8)");
        }

        if (ctx.ToolCount >= 15)
        {
            score += 5;
            factors.Add($"tools={ctx.ToolCount}(+5)");
        }

        if (!string.IsNullOrWhiteSpace(ctx.PromptHint) && ComplexKeywordRegex().IsMatch(ctx.PromptHint))
        {
            score += 15;
            factors.Add("complex_keywords(+15)");
        }

        score = Math.Clamp(score, 0, 100);
        ModelTier tier = ScoreToTier(score);
        bool downgraded = false;

        // Budget-aware downgrade near exhaustion for healthy non-repair turns
        if (ctx.MaxTokenBudget > 0 &&
            ctx.TokensUsed >= (int)(ctx.MaxTokenBudget * 0.85) &&
            ctx.ConsecutiveFailures == 0 &&
            !ctx.PreviousTurnHadFailure &&
            ctx.TaskKind != LlmTaskKind.BuildRepair &&
            tier > ModelTier.Fast)
        {
            tier = (ModelTier)((int)tier - 1);
            downgraded = true;
            factors.Add("budget>=85%(downgrade)");
        }

        bool escalated = tier > baseTier;
        return (score, baseTier, tier, escalated, downgraded, string.Join(", ", factors));
    }

    private static ModelTier ScoreToTier(int score) => score switch
    {
        < 40 => ModelTier.Fast,
        < 70 => ModelTier.Balanced,
        _ => ModelTier.Reasoning
    };

    private static int TierMinScore(ModelTier tier) => tier switch
    {
        ModelTier.Reasoning => 70,
        ModelTier.Balanced => 40,
        _ => 0
    };
}
