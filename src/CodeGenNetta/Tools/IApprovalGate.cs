namespace CodeGenNetta.Tools;

public enum ApprovalDecision
{
    Approved,
    Denied,
    ApprovedForSession
}

public interface IApprovalGate
{
    Task<ApprovalDecision> RequestApprovalAsync(ITool tool, string redactedArguments, CancellationToken ct = default);
}

public sealed class AutoApproveGate : IApprovalGate
{
    public Task<ApprovalDecision> RequestApprovalAsync(ITool tool, string redactedArguments, CancellationToken ct = default) =>
        Task.FromResult(ApprovalDecision.Approved);
}

public sealed class DenyMutatingGate : IApprovalGate
{
    public Task<ApprovalDecision> RequestApprovalAsync(ITool tool, string redactedArguments, CancellationToken ct = default) =>
        Task.FromResult(tool.RiskLevel == ToolRiskLevel.ReadOnly ? ApprovalDecision.Approved : ApprovalDecision.Denied);
}

public sealed class ConsoleApprovalGate : IApprovalGate
{
    private readonly TextReader _input;
    private readonly TextWriter _output;

    public ConsoleApprovalGate(TextReader input, TextWriter output)
    {
        _input = input;
        _output = output;
    }

    public async Task<ApprovalDecision> RequestApprovalAsync(ITool tool, string redactedArguments, CancellationToken ct = default)
    {
        await _output.WriteLineAsync($"\n[APPROVAL REQUIRED] Tool '{tool.Name}' (risk: {tool.RiskLevel})");
        await _output.WriteLineAsync($"  Args: {(redactedArguments.Length > 300 ? redactedArguments[..300] + "..." : redactedArguments)}");
        await _output.WriteAsync("  Approve? [y]es / [n]o / [a]lways for this session: ");
        await _output.FlushAsync(ct);

        string? line = await _input.ReadLineAsync(ct);
        return (line?.Trim().ToLowerInvariant()) switch
        {
            "y" or "yes" => ApprovalDecision.Approved,
            "a" or "all" or "always" => ApprovalDecision.ApprovedForSession,
            _ => ApprovalDecision.Denied
        };
    }
}

public sealed class PolicyApprovalGate : IApprovalGate
{
    private readonly IApprovalGate _inner;
    private bool _sessionApproved;

    public PolicyApprovalGate(IApprovalGate inner)
    {
        _inner = inner;
    }

    public async Task<ApprovalDecision> RequestApprovalAsync(ITool tool, string redactedArguments, CancellationToken ct = default)
    {
        if (tool.RiskLevel == ToolRiskLevel.ReadOnly)
        {
            return ApprovalDecision.Approved;
        }

        // Session-wide approval applies only to Mutating tools; Destructive tools
        // (such as deleting files or creating a pre-migration database) always require explicit approval.
        if (tool.RiskLevel == ToolRiskLevel.Mutating && _sessionApproved)
        {
            return ApprovalDecision.Approved;
        }

        ApprovalDecision decision = await _inner.RequestApprovalAsync(tool, redactedArguments, ct);
        if (decision == ApprovalDecision.ApprovedForSession)
        {
            if (tool.RiskLevel == ToolRiskLevel.Mutating)
            {
                _sessionApproved = true;
            }
            return ApprovalDecision.Approved;
        }

        return decision;
    }
}
