using System.Diagnostics;
using System.Text.Json;
using CodeGenNetta.Llm;
using CodeGenNetta.Observability;
using CodeGenNetta.Security;

namespace CodeGenNetta.Tools;

public sealed class ToolRegistry
{
    private readonly Dictionary<string, ITool> _tools = new(StringComparer.OrdinalIgnoreCase);

    public ToolRegistry(IEnumerable<ITool> tools)
    {
        foreach (ITool tool in tools)
        {
            _tools[tool.Name] = tool;
        }
    }

    public bool TryGetTool(string name, out ITool tool) => _tools.TryGetValue(name, out tool!);

    public IReadOnlyList<ITool> AllTools => _tools.Values.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();

    public IReadOnlyList<ToolDefinition> GetDefinitions(IReadOnlySet<string>? allowedNames = null)
    {
        IEnumerable<ITool> query = AllTools;
        if (allowedNames is not null)
        {
            query = query.Where(t => allowedNames.Contains(t.Name));
        }

        return query.Select(t => new ToolDefinition(t.Name, t.Description, t.InputSchema)).ToList();
    }

    public async Task<ToolResult> ExecuteAsync(
        string toolName,
        string argumentsJson,
        ToolExecutionContext context,
        IApprovalGate approvalGate,
        IReadOnlySet<string>? allowedNames = null,
        CancellationToken ct = default)
    {
        using Activity? span = Telemetry.ActivitySource.StartActivity("tool.execute");
        span?.SetTag("agent.run_id", context.RunId);
        span?.SetTag("gen_ai.tool.name", toolName);
        var sw = Stopwatch.StartNew();

        try
        {
            if (!_tools.TryGetValue(toolName, out ITool? tool))
            {
                Telemetry.GuardrailBlocks.Add(1, new KeyValuePair<string, object?>("reason", "unknown_tool"));
                span?.SetStatus(ActivityStatusCode.Error, "unknown_tool");
                return ToolResult.Fail("UNKNOWN_TOOL", $"Tool '{toolName}' does not exist. Available tools: {string.Join(", ", AllTools.Select(t => t.Name))}.");
            }

            if (allowedNames is not null && !allowedNames.Contains(tool.Name))
            {
                Telemetry.GuardrailBlocks.Add(1, new KeyValuePair<string, object?>("reason", "tool_not_allowed"));
                span?.SetStatus(ActivityStatusCode.Error, "tool_not_allowed");
                return ToolResult.Fail("TOOL_NOT_ALLOWED", $"Tool '{tool.Name}' is not permitted for the current agent role.");
            }

            span?.SetTag("tool.risk_level", tool.RiskLevel.ToString().ToLowerInvariant());
            span?.SetTag("tool.idempotent", tool.IsIdempotent);

            JsonElement args;
            try
            {
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson);
                args = doc.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                Telemetry.GuardrailBlocks.Add(1, new KeyValuePair<string, object?>("reason", "invalid_json"));
                span?.SetStatus(ActivityStatusCode.Error, "invalid_json");
                return ToolResult.Fail("INVALID_JSON", $"Arguments for '{tool.Name}' are not valid JSON: {ex.Message}", isRetryable: true);
            }

            List<string> validationErrors = ToolArgumentValidator.Validate(tool.InputSchema, args);
            if (validationErrors.Count > 0)
            {
                Telemetry.GuardrailBlocks.Add(1, new KeyValuePair<string, object?>("reason", "schema_validation"));
                span?.SetStatus(ActivityStatusCode.Error, "schema_validation");
                return ToolResult.Fail(
                    "INVALID_ARGUMENTS",
                    $"Schema validation failed for '{tool.Name}': {string.Join("; ", validationErrors)}",
                    isRetryable: true);
            }

            string redactedArgs = SecretRedactor.Redact(args.GetRawText());
            span?.SetTag("tool.arguments", redactedArgs.Length > 500 ? redactedArgs[..500] + "..." : redactedArgs);

            if (!context.DryRun && tool.RiskLevel != ToolRiskLevel.ReadOnly)
            {
                ApprovalDecision decision = await approvalGate.RequestApprovalAsync(tool, redactedArgs, ct);
                if (decision == ApprovalDecision.Denied)
                {
                    Telemetry.GuardrailBlocks.Add(1, new KeyValuePair<string, object?>("reason", "approval_denied"));
                    span?.SetStatus(ActivityStatusCode.Error, "approval_denied");
                    return ToolResult.Fail("APPROVAL_DENIED", $"User or policy denied execution of '{tool.Name}'. Adjust your plan or ask the user for guidance.");
                }
            }

            ToolResult result = await tool.ExecuteAsync(args, context, ct);
            sw.Stop();
            Telemetry.ToolCalls.Add(1,
                new KeyValuePair<string, object?>("tool", tool.Name),
                new KeyValuePair<string, object?>("success", result.Success));
            Telemetry.ToolLatencyMs.Record(sw.Elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("tool", tool.Name));
            span?.SetTag("tool.success", result.Success);
            if (!result.Success)
            {
                span?.SetStatus(ActivityStatusCode.Error, result.ErrorCode ?? "tool_failed");
            }
            return result;
        }
        catch (UnauthorizedAccessException ex)
        {
            sw.Stop();
            Telemetry.GuardrailBlocks.Add(1, new KeyValuePair<string, object?>("reason", "unauthorized_path"));
            span?.SetStatus(ActivityStatusCode.Error, "unauthorized");
            return ToolResult.Fail("PATH_FORBIDDEN", ex.Message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            Telemetry.ToolCalls.Add(1,
                new KeyValuePair<string, object?>("tool", toolName),
                new KeyValuePair<string, object?>("success", false));
            string msg = SecretRedactor.Redact(ex.Message);
            span?.SetStatus(ActivityStatusCode.Error, msg);
            return ToolResult.Fail("EXECUTION_ERROR", $"Tool '{toolName}' failed: {msg}", isRetryable: false);
        }
    }
}
