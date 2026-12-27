namespace CodeGenNetta.Configuration;

public enum CliCommandKind
{
    Help,
    Version,
    Agent,
    Migrate,
    Mcp,
    Doctor,
    History,
    Trace,
    Memory,
    Serve,
    Error
}

public sealed record CliParseResult
{
    public CliCommandKind Command { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ConnectionString { get; init; }
    public string OutputName { get; set; } = "GeneratedApp";
    public string OutputDirectory { get; set; } = ".";
    public string? Goal { get; set; }
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public string? FastModel { get; set; }
    public string? ReasoningModel { get; set; }
    public bool DisableModelRouting { get; set; }
    public string? BaseUrl { get; set; }
    public string? ResumeRunId { get; set; }
    public string? TargetRunId { get; set; }
    public string? MemoryAction { get; set; }
    public string? MemoryQuery { get; set; }
    public string? MemoryCategory { get; set; }
    public string? StateDirectory { get; set; }
    public List<string> Tables { get; init; } = [];
    public int? CompatibilityLevel { get; set; }
    public int? MaxTurns { get; set; }
    public int? MaxTokenBudget { get; set; }
    public int? MaxContextTokens { get; set; }
    public int? Parallel { get; set; }
    public int Limit { get; set; } = 10;
    public int? Port { get; set; }
    public bool DryRun { get; set; }
    public bool Force { get; set; }
    public bool AutoApprove { get; set; }
    public bool SkipTests { get; set; }
    public bool SkipApi { get; set; }
    public bool UseDataAnnotations { get; set; }
    public bool UseDatabaseNames { get; set; }
    public bool WriteDevConnectionString { get; set; }
    public bool AuditSchema { get; set; }
    public bool PreMigrate { get; set; }
    public string? PreMigrateTargetDatabase { get; set; }
    public bool PreMigrateNoData { get; set; }
    public bool ApprovePreMigration { get; set; }
    public bool FallbackToDeterministic { get; set; }
    public bool Verbose { get; set; }
    public bool JsonLogs { get; set; }
}

public static class CliParser
{
    private static readonly HashSet<string> KnownCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "agent", "migrate", "mcp", "serve", "doctor", "history", "trace", "memory", "help", "version"
    };

    public static CliParseResult Parse(string[] args)
    {
        if (args.Length == 0)
        {
            return new CliParseResult { Command = CliCommandKind.Help };
        }

        string first = args[0];
        if (first is "-h" or "--help" or "help")
        {
            return new CliParseResult { Command = CliCommandKind.Help };
        }

        if (first is "-v" or "--version" or "version")
        {
            return new CliParseResult { Command = CliCommandKind.Version };
        }

        CliCommandKind command;
        int startIndex = 1;

        if (KnownCommands.Contains(first))
        {
            command = first.ToLowerInvariant() switch
            {
                "agent" => CliCommandKind.Agent,
                "migrate" => CliCommandKind.Migrate,
                "mcp" => CliCommandKind.Mcp,
                "doctor" => CliCommandKind.Doctor,
                "history" => CliCommandKind.History,
                "trace" => CliCommandKind.Trace,
                "memory" => CliCommandKind.Memory,
                "serve" => CliCommandKind.Serve,
                _ => CliCommandKind.Help
            };
        }
        else if (!first.StartsWith('-'))
        {
            // Backward-compatible positional connection string invokes deterministic migrate
            command = CliCommandKind.Migrate;
            startIndex = 0;
        }
        else
        {
            return Fail($"Unknown option or command: '{first}'. Run 'codegennetta --help' for usage.");
        }

        var result = new CliParseResult { Command = command };
        var positionals = new List<string>();

        for (int i = startIndex; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg is "-h" or "--help")
            {
                return new CliParseResult { Command = CliCommandKind.Help };
            }

            if (!arg.StartsWith('-'))
            {
                positionals.Add(arg);
                continue;
            }

            string key = arg;
            string? inlineValue = null;
            int eqIdx = arg.IndexOf('=');
            if (eqIdx > 0)
            {
                key = arg[..eqIdx];
                inlineValue = arg[(eqIdx + 1)..];
            }

            bool TryReadValue(out string value)
            {
                if (inlineValue is not null)
                {
                    value = inlineValue;
                    return true;
                }

                if (i + 1 < args.Length)
                {
                    value = args[++i];
                    return true;
                }

                value = string.Empty;
                return false;
            }

            switch (key)
            {
                case "-o" or "--output":
                    if (!TryReadValue(out string output)) return Fail($"Missing value for {key}.");
                    result.OutputName = output;
                    break;
                case "-d" or "--dir":
                    if (!TryReadValue(out string dir)) return Fail($"Missing value for {key}.");
                    result.OutputDirectory = dir;
                    break;
                case "-g" or "--goal":
                    if (!TryReadValue(out string goal)) return Fail($"Missing value for {key}.");
                    result.Goal = goal;
                    break;
                case "--provider":
                    if (!TryReadValue(out string provider)) return Fail($"Missing value for {key}.");
                    result.Provider = provider;
                    break;
                case "--model":
                    if (!TryReadValue(out string model)) return Fail($"Missing value for {key}.");
                    result.Model = model;
                    break;
                case "--model-fast":
                    if (!TryReadValue(out string fastModel)) return Fail($"Missing value for {key}.");
                    result.FastModel = fastModel;
                    break;
                case "--model-reasoning":
                    if (!TryReadValue(out string reasoningModel)) return Fail($"Missing value for {key}.");
                    result.ReasoningModel = reasoningModel;
                    break;
                case "--no-model-routing":
                    result.DisableModelRouting = true;
                    break;
                case "--base-url":
                    if (!TryReadValue(out string baseUrl)) return Fail($"Missing value for {key}.");
                    result.BaseUrl = baseUrl;
                    break;
                case "--resume":
                    if (!TryReadValue(out string resumeId)) return Fail($"Missing value for {key}.");
                    result.ResumeRunId = resumeId;
                    break;
                case "--state-dir":
                    if (!TryReadValue(out string stateDir)) return Fail($"Missing value for {key}.");
                    result.StateDirectory = stateDir;
                    break;
                case "--table" or "--tables":
                    if (!TryReadValue(out string tablesRaw)) return Fail($"Missing value for {key}.");
                    foreach (string t in tablesRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        result.Tables.Add(t);
                    }
                    break;
                case "--category":
                    if (!TryReadValue(out string category)) return Fail($"Missing value for {key}.");
                    result.MemoryCategory = category;
                    break;
                case "--compat-level":
                    if (!TryReadValue(out string compatRaw) || !int.TryParse(compatRaw, out int compat) || compat < 100 || compat > 200)
                        return Fail($"Invalid value for {key}; expected integer between 100 and 200 (e.g. 120).");
                    result.CompatibilityLevel = compat;
                    break;
                case "--max-turns":
                    if (!TryReadValue(out string turnsRaw) || !int.TryParse(turnsRaw, out int turns) || turns < 1 || turns > 200)
                        return Fail($"Invalid value for {key}; expected integer between 1 and 200.");
                    result.MaxTurns = turns;
                    break;
                case "--max-tokens":
                    if (!TryReadValue(out string tokRaw) || !int.TryParse(tokRaw, out int tokens) || tokens < 1000)
                        return Fail($"Invalid value for {key}; expected integer >= 1000.");
                    result.MaxTokenBudget = tokens;
                    break;
                case "--max-context-tokens":
                    if (!TryReadValue(out string ctxRaw) || !int.TryParse(ctxRaw, out int ctx) || ctx < 1000)
                        return Fail($"Invalid value for {key}; expected integer >= 1000.");
                    result.MaxContextTokens = ctx;
                    break;
                case "--parallel":
                    if (!TryReadValue(out string parRaw) || !int.TryParse(parRaw, out int par) || par < 1 || par > 16)
                        return Fail($"Invalid value for {key}; expected integer between 1 and 16.");
                    result.Parallel = par;
                    break;
                case "--limit":
                    if (!TryReadValue(out string limRaw) || !int.TryParse(limRaw, out int lim) || lim < 1 || lim > 500)
                        return Fail($"Invalid value for {key}; expected integer between 1 and 500.");
                    result.Limit = lim;
                    break;
                case "-p" or "--port":
                    if (!TryReadValue(out string portRaw) || !int.TryParse(portRaw, out int port) || port < 1 || port > 65535)
                        return Fail($"Invalid value for {key}; expected integer between 1 and 65535.");
                    result.Port = port;
                    break;
                case "--dry-run":
                    result.DryRun = true;
                    break;
                case "--force":
                    result.Force = true;
                    break;
                case "--auto-approve" or "-y":
                    result.AutoApprove = true;
                    break;
                case "--skip-tests":
                    result.SkipTests = true;
                    break;
                case "--skip-api":
                    result.SkipApi = true;
                    break;
                case "--data-annotations":
                    result.UseDataAnnotations = true;
                    break;
                case "--use-database-names":
                    result.UseDatabaseNames = true;
                    break;
                case "--write-dev-connection-string":
                    result.WriteDevConnectionString = true;
                    break;
                case "--audit-schema":
                    result.AuditSchema = true;
                    break;
                case "--premigrate":
                    result.PreMigrate = true;
                    break;
                case "--premigrate-db":
                    if (!TryReadValue(out string pmDb)) return Fail($"Missing value for {key}.");
                    result.PreMigrateTargetDatabase = pmDb;
                    break;
                case "--premigrate-no-data":
                    result.PreMigrateNoData = true;
                    break;
                case "--approve-premigration":
                    result.ApprovePreMigration = true;
                    break;
                case "--fallback":
                    result.FallbackToDeterministic = true;
                    break;
                case "--verbose":
                    result.Verbose = true;
                    break;
                case "--json-logs":
                    result.JsonLogs = true;
                    break;
                default:
                    return Fail($"Unknown option: '{key}'. Run 'codegennetta --help' for usage.");
            }
        }

        switch (command)
        {
            case CliCommandKind.Agent:
            case CliCommandKind.Migrate:
                if (positionals.Count > 1)
                {
                    return Fail($"Too many positional arguments for '{command.ToString().ToLowerInvariant()}'.");
                }
                string? conn = positionals.Count == 1
                    ? positionals[0]
                    : Environment.GetEnvironmentVariable("CODEGENNETTA_CONNECTION_STRING");
                if (string.IsNullOrWhiteSpace(conn))
                {
                    return Fail($"Missing required connection string. Pass it as an argument or set CODEGENNETTA_CONNECTION_STRING.");
                }
                result = result with { ConnectionString = conn };
                break;

            case CliCommandKind.Trace:
                result.TargetRunId = positionals.Count > 0 ? positionals[0] : "latest";
                break;

            case CliCommandKind.Memory:
                result.MemoryAction = positionals.Count > 0 ? positionals[0].ToLowerInvariant() : "list";
                result.MemoryQuery = positionals.Count > 1 ? string.Join(' ', positionals.Skip(1)) : null;
                if (result.MemoryAction is not ("list" or "search" or "clear" or "seed" or "add"))
                {
                    return Fail($"Unknown memory action '{result.MemoryAction}'. Expected: list, search, add, seed, clear.");
                }
                if (result.MemoryAction is "search" or "add" && string.IsNullOrWhiteSpace(result.MemoryQuery))
                {
                    return Fail($"Memory action '{result.MemoryAction}' requires a text argument.");
                }
                break;

            case CliCommandKind.Mcp:
            case CliCommandKind.Serve:
            case CliCommandKind.Doctor:
            case CliCommandKind.History:
                if (positionals.Count > 0)
                {
                    return Fail($"Unexpected positional argument '{positionals[0]}' for '{command.ToString().ToLowerInvariant()}'.");
                }
                break;
        }

        return result;
    }

    private static CliParseResult Fail(string message) =>
        new() { Command = CliCommandKind.Error, ErrorMessage = message };

    public static string GetHelpText() => """
        CodeGenNetta v1.0.0 - Autonomous .NET 8 SQL Server Migration Agent & MCP Server

        USAGE:
          codegennetta <command> [arguments] [options]
          codegennetta "<connectionString>" [options]   (shorthand for 'migrate')

        COMMANDS:
          agent <connectionString>    Run the autonomous multi-agent migration supervisor
                                      (plan, introspect, scaffold, verify, repair, reflect).
          migrate <connectionString>  Run the deterministic, resumable 10-step pipeline.
          mcp                         Start the MCP JSON-RPC 2.0 server over stdio.
          serve [--port 8080]         Start the HTTP web dashboard, REST API, and MCP endpoint.
          doctor                      Check .NET SDK, EF tools, and provider env vars.
          history                     List recent migration runs and metrics.
          trace [runId|latest]        Display the OpenTelemetry span tree for a run.
          memory <action> [text]      Inspect long-term memory (list|search|add|seed|clear).
          version                     Print version information.
          help                        Show this help text.

        COMMON OPTIONS:
          -o, --output <name>         Output solution/project name (default: GeneratedApp)
          -d, --dir <path>            Output directory (default: .)
          --compat-level <int>        SQL Server compatibility level (default: 120 for SQL 2014)
          --tables <a,b,c>            Comma-separated subset of tables to scaffold
          --skip-api                  Skip REST API controllers and Swagger wiring
          --skip-tests                Skip generating the xUnit test project
          --data-annotations          Pass --data-annotations to EF Core scaffold
          --use-database-names        Pass --use-database-names to EF Core scaffold
          --write-dev-connection-string
                                      Write connection string into appsettings.Development.json
                                      (default stores a placeholder in appsettings.json)
          --audit-schema              Audit source SQL Server schema for legacy design issues
          --premigrate                Stage messy legacy DB into a new modernized DB before codegen
                                      (requires interactive approval or --approve-premigration)
          --premigrate-db <name>      Target name for the new modernized database
          --premigrate-no-data        Create modernized schema only without copying table rows
          --approve-premigration      Explicitly approve creating the pre-migration database
          --dry-run                   Simulate mutating operations without modifying disk/DB
          --force                     Allow overwriting an existing non-empty directory
          --resume <runId>            Resume a checkpointed run
          --state-dir <path>          Directory for memory, traces, checkpoints, reports
          --verbose                   Enable debug logging
          --json-logs                 Emit structured JSON logs

        AGENT OPTIONS:
          -g, --goal <text>           Custom migration goal for the supervisor agent
          --provider <name>           auto | gemini | anthropic | openai
          --model <name>              Override balanced model (pins all tiers if fast/reasoning omitted)
          --model-fast <name>         Override Fast-tier model (scaffolding, compaction, reflection)
          --model-reasoning <name>    Override Reasoning-tier model (planning, build repair, escalation)
          --no-model-routing          Disable dynamic complexity-based model routing
          --base-url <url>            Override OpenAI-compatible endpoint base URL
          --max-turns <int>           Max supervisor turns (default: 30)
          --max-tokens <int>          Max total token budget (default: 120000)
          --max-context-tokens <int>  Context window budget before compaction (default: 24000)
          -y, --auto-approve          Auto-approve mutating/destructive tool calls
          --fallback                  Fall back to deterministic 'migrate' if no API key is set

        ENVIRONMENT VARIABLES:
          GEMINI_API_KEY              API key for Google Gemini (generativelanguage.googleapis.com)
          ANTHROPIC_API_KEY           API key for Anthropic Claude (api.anthropic.com)
          OPENAI_API_KEY              API key for OpenAI or OpenAI-compatible endpoint
          CODEGENNETTA_CONNECTION_STRING
                                      Optional fallback when connectionString arg is omitted
          OTEL_EXPORTER_OTLP_ENDPOINT Optional OTLP gRPC/HTTP endpoint for OpenTelemetry export
        """;
}
