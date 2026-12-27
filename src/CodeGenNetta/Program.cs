using CodeGenNetta.Agent;
using CodeGenNetta.Configuration;
using CodeGenNetta.Database;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Llm;
using CodeGenNetta.Mcp;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using CodeGenNetta.Security;
using CodeGenNetta.Tools;
using CodeGenNetta.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace CodeGenNetta;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        return await RunAsync(args, Console.Out, Console.Error, Console.In, ct: cts.Token);
    }

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        TextReader stdin,
        Func<string, string?>? getEnv = null,
        CancellationToken ct = default)
    {
        CliParseResult parsed = CliParser.Parse(args);
        if (parsed.Command == CliCommandKind.Help)
        {
            await stdout.WriteLineAsync(CliParser.GetHelpText());
            return 0;
        }
        if (parsed.Command == CliCommandKind.Version)
        {
            await stdout.WriteLineAsync($"{Telemetry.ServiceName} {Telemetry.ServiceVersion}");
            return 0;
        }
        if (parsed.Command == CliCommandKind.Error)
        {
            await stderr.WriteLineAsync($"Error: {parsed.ErrorMessage}");
            return 2;
        }

        AgentOptions options = LoadOptions(parsed);
        bool isMcp = parsed.Command == CliCommandKind.Mcp;
        bool jsonLogs = parsed.JsonLogs || options.JsonLogs;

        var services = new ServiceCollection();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(parsed.Verbose ? LogLevel.Debug : LogLevel.Information);
            if (isMcp)
            {
                // Keep stdout strictly reserved for MCP JSON-RPC frames
                builder.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
                builder.AddSimpleConsole(o => o.SingleLine = true);
            }
            else if (jsonLogs)
            {
                builder.AddJsonConsole(o => o.TimestampFormat = "O");
            }
            else
            {
                builder.AddSimpleConsole(o =>
                {
                    o.SingleLine = true;
                    o.TimestampFormat = "HH:mm:ss ";
                });
            }
        });

        services.AddSingleton(options);
        services.AddSingleton<IFileSystem, FileSystem>();
        services.AddSingleton<IProcessRunner>(_ => new ProcessRunner(TimeSpan.FromSeconds(Math.Max(10, options.CommandTimeoutSeconds))));
        services.AddSingleton<IModelEnricher, ModelEnricher>();
        services.AddSingleton<IModelAnalyzer, ModelAnalyzer>();
        services.AddSingleton<ISqlDatabaseService, SqlServerDatabaseService>();
        services.AddSingleton<IMemoryStore>(sp => new JsonMemoryStore(options.StateDirectory, sp.GetRequiredService<IFileSystem>()));
        services.AddSingleton(_ => new ContextManager(options.MaxContextTokens, options.MaxToolOutputChars));
        services.AddSingleton<MigrationPipeline>(sp => new MigrationPipeline(
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetRequiredService<IFileSystem>(),
            sp.GetRequiredService<IModelEnricher>(),
            sp.GetRequiredService<IModelAnalyzer>(),
            sp.GetRequiredService<IMemoryStore>(),
            sp.GetRequiredService<ILogger<MigrationPipeline>>(),
            options.MaxRetries,
            sp.GetRequiredService<ISqlDatabaseService>()));
        services.AddSingleton(_ => new ToolRegistry(MigrationTools.CreateAll()));

        await using ServiceProvider provider = services.BuildServiceProvider();
        using TracerProvider? tracerProvider = ConfigureOtelTracing(getEnv);
        using MeterProvider? meterProvider = ConfigureOtelMetrics(getEnv);

        try
        {
            return parsed.Command switch
            {
                CliCommandKind.Doctor => await RunDoctorAsync(provider, options, stdout, getEnv, ct),
                CliCommandKind.History => await RunHistoryAsync(provider, parsed.Limit, stdout, ct),
                CliCommandKind.Trace => await RunTraceAsync(provider, parsed.TargetRunId ?? "latest", stdout, stderr, ct),
                CliCommandKind.Memory => await RunMemoryAsync(provider, parsed, stdout, ct),
                CliCommandKind.Mcp => await RunMcpAsync(provider, parsed, stdin, stdout, ct),
                CliCommandKind.Serve => await WebServer.RunAsync(provider, options, parsed, getEnv, ct),
                CliCommandKind.Migrate => await RunMigrateAsync(provider, options, parsed, stdin, stdout, stderr, ct),
                CliCommandKind.Agent => await RunAgentAsync(provider, options, parsed, stdin, stdout, stderr, getEnv, ct),
                _ => 2
            };
        }
        catch (OperationCanceledException)
        {
            await stderr.WriteLineAsync("Operation canceled.");
            return 130;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            await stderr.WriteLineAsync($"Error: {SecretRedactor.Redact(ex.Message)}");
            return 1;
        }
    }

    private static AgentOptions LoadOptions(CliParseResult parsed)
    {
        IConfigurationRoot config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile(Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json"), optional: true)
            .AddEnvironmentVariables("CODEGENNETTA_")
            .Build();

        var options = new AgentOptions();
        config.GetSection(AgentOptions.SectionName).Bind(options);

        if (parsed.StateDirectory is not null) options.StateDirectory = parsed.StateDirectory;
        if (parsed.MaxTurns is int mt) options.MaxTurns = mt;
        if (parsed.MaxTokenBudget is int mb) options.MaxTokenBudget = mb;
        if (parsed.MaxContextTokens is int mc) options.MaxContextTokens = mc;
        if (parsed.Parallel is int par) options.MaxParallelScaffolds = par;
        return options;
    }

    private static async Task<int> RunDoctorAsync(ServiceProvider provider, AgentOptions options, TextWriter stdout, Func<string, string?>? getEnv, CancellationToken ct)
    {
        Func<string, string?> env = getEnv ?? Environment.GetEnvironmentVariable;
        MigrationPipeline pipeline = provider.GetRequiredService<MigrationPipeline>();
        PrerequisiteReport report = await pipeline.CheckPrerequisitesAsync(Directory.GetCurrentDirectory(), ct);

        await stdout.WriteLineAsync($"CodeGenNetta {Telemetry.ServiceVersion} Diagnostics");
        await stdout.WriteLineAsync(new string('-', 44));
        foreach (ToolCheckItem check in report.Checks)
        {
            await stdout.WriteLineAsync($"[{(check.Installed ? "OK  " : "MISS")}] {check.Name}: {check.Detail}");
        }

        bool hasGemini = !string.IsNullOrWhiteSpace(env("GEMINI_API_KEY"));
        bool hasAnthropic = !string.IsNullOrWhiteSpace(env("ANTHROPIC_API_KEY"));
        bool hasOpenAi = !string.IsNullOrWhiteSpace(env("OPENAI_API_KEY"));
        bool hasOtlp = !string.IsNullOrWhiteSpace(env("OTEL_EXPORTER_OTLP_ENDPOINT"));
        await stdout.WriteLineAsync($"[{(hasGemini ? "OK  " : "INFO")}] GEMINI_API_KEY: {(hasGemini ? "configured" : "not set")}");
        await stdout.WriteLineAsync($"[{(hasAnthropic ? "OK  " : "INFO")}] ANTHROPIC_API_KEY: {(hasAnthropic ? "configured" : "not set")}");
        await stdout.WriteLineAsync($"[{(hasOpenAi ? "OK  " : "INFO")}] OPENAI_API_KEY: {(hasOpenAi ? "configured" : "not set")}");
        await stdout.WriteLineAsync($"[{(hasOtlp ? "OK  " : "INFO")}] OTEL_EXPORTER_OTLP_ENDPOINT: {(hasOtlp ? "configured" : "not set (using local JSONL traces)")}");
        string tiers = hasGemini
            ? $"fast={options.GeminiFastModel}, balanced={options.GeminiModel}, reasoning={options.GeminiReasoningModel}"
            : hasAnthropic
                ? $"fast={options.AnthropicFastModel}, balanced={options.AnthropicModel}, reasoning={options.AnthropicReasoningModel}"
                : hasOpenAi
                    ? $"fast={options.OpenAiFastModel}, balanced={options.OpenAiModel}, reasoning={options.OpenAiReasoningModel}"
                    : "none (deterministic only)";
        await stdout.WriteLineAsync($"[INFO] Model routing: {(options.EnableModelRouting ? "enabled" : "disabled")} ({tiers})");

        return report.AllReady ? 0 : 1;
    }

    private static async Task<int> RunHistoryAsync(ServiceProvider provider, int limit, TextWriter stdout, CancellationToken ct)
    {
        IMemoryStore memory = provider.GetRequiredService<IMemoryStore>();
        IReadOnlyList<RunReport> reports = await memory.ListReportsAsync(limit, ct);
        if (reports.Count == 0)
        {
            await stdout.WriteLineAsync("No runs recorded yet.");
            return 0;
        }

        foreach (RunReport r in reports)
        {
            await stdout.WriteLineAsync($"{r.RunId}  {r.Mode,-7}  {r.Status,-23}  {r.OutputName} ({r.Database})  {r.DurationMs:F0}ms  tokens={r.TotalTokens}  cost=${r.EstimatedCostUsd:F4}");
        }
        return 0;
    }

    private static async Task<int> RunTraceAsync(ServiceProvider provider, string runId, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        IMemoryStore memory = provider.GetRequiredService<IMemoryStore>();
        string resolvedId = runId;
        if (string.Equals(runId, "latest", StringComparison.OrdinalIgnoreCase))
        {
            RunReport? latest = await memory.LoadReportAsync("latest", ct);
            if (latest is null)
            {
                await stderr.WriteLineAsync("No runs recorded yet.");
                return 1;
            }
            resolvedId = latest.RunId;
        }

        string path = memory.GetTracePath(resolvedId);
        List<SpanRecord> spans = await JsonlTraceExporter.ReadTraceAsync(path, ct);
        if (spans.Count == 0)
        {
            await stderr.WriteLineAsync($"No trace spans found for run '{resolvedId}' ({path}).");
            return 1;
        }

        await stdout.WriteLineAsync($"Trace for {resolvedId} ({spans.Count} span(s)):");
        await stdout.WriteLineAsync(JsonlTraceExporter.FormatTraceTree(spans));
        return 0;
    }

    private static async Task<int> RunMemoryAsync(ServiceProvider provider, CliParseResult parsed, TextWriter stdout, CancellationToken ct)
    {
        IMemoryStore memory = provider.GetRequiredService<IMemoryStore>();
        switch (parsed.MemoryAction)
        {
            case "seed":
                int seeded = await memory.SeedDefaultsIfEmptyAsync(ct);
                await stdout.WriteLineAsync(seeded > 0 ? $"Seeded {seeded} default migration rule(s)." : "Memory store already contains entries.");
                return 0;
            case "clear":
                await memory.ClearMemoriesAsync(ct);
                await stdout.WriteLineAsync("Cleared all long-term memories.");
                return 0;
            case "add":
                MemoryEntry added = await memory.SaveMemoryAsync(parsed.MemoryCategory ?? "lesson", parsed.MemoryQuery!, ct: ct);
                await stdout.WriteLineAsync($"Saved memory {added.Id} [{added.Category}]: {added.Content}");
                return 0;
            case "search":
                IReadOnlyList<MemorySearchResult> found = await memory.SearchMemoriesAsync(parsed.MemoryQuery!, category: parsed.MemoryCategory, topK: parsed.Limit, ct: ct);
                if (found.Count == 0) { await stdout.WriteLineAsync("No matching memories."); return 0; }
                foreach (MemorySearchResult r in found)
                {
                    await stdout.WriteLineAsync($"[{r.Score:F2}] {r.Entry.Id} ({r.Entry.Category}/{r.Entry.Scope}) {r.Entry.Content}");
                }
                return 0;
            default:
                IReadOnlyList<MemoryEntry> all = await memory.ListMemoriesAsync(parsed.MemoryCategory, ct);
                if (all.Count == 0) { await stdout.WriteLineAsync("Memory store is empty. Run 'codegennetta memory seed' to add default rules."); return 0; }
                foreach (MemoryEntry e in all.Take(parsed.Limit))
                {
                    await stdout.WriteLineAsync($"{e.Id} ({e.Category}/{e.Scope}, hits={e.HitCount}) {e.Content}");
                }
                return 0;
        }
    }

    private static async Task<int> RunMcpAsync(ServiceProvider provider, CliParseResult parsed, TextReader stdin, TextWriter stdout, CancellationToken ct)
    {
        IMemoryStore memory = provider.GetRequiredService<IMemoryStore>();
        await memory.SeedDefaultsIfEmptyAsync(ct);

        string conn = Environment.GetEnvironmentVariable("CODEGENNETTA_CONNECTION_STRING") ?? MigrationPipeline.ConnectionPlaceholder;
        MigrationRequest request = MigrationRequest.CreateValidated(
            conn, parsed.OutputName, parsed.OutputDirectory, dryRun: parsed.DryRun, force: parsed.Force);

        var ctx = new ToolExecutionContext
        {
            RunId = $"mcp-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}",
            Request = request,
            PathGuard = new PathGuard(request.OutputDirectory),
            FileSystem = provider.GetRequiredService<IFileSystem>(),
            Pipeline = provider.GetRequiredService<MigrationPipeline>(),
            MemoryStore = memory
        };

        // MCP clients manage user approval on their side; gate defaults to auto-approve when explicitly invoked via --auto-approve, else read-only unless client opts in
        IApprovalGate gate = parsed.AutoApprove ? new AutoApproveGate() : new PolicyApprovalGate(new DenyMutatingGate());
        var server = new McpServer(provider.GetRequiredService<ToolRegistry>(), ctx, gate, memory);
        await server.RunAsync(stdin, stdout, ct);
        return 0;
    }

    private static async Task<int> RunMigrateAsync(ServiceProvider provider, AgentOptions options, CliParseResult parsed, TextReader stdin, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        MigrationRequest request = BuildRequest(parsed, options);
        MigrationPipeline pipeline = provider.GetRequiredService<MigrationPipeline>();

        if (request.PreMigrate && !request.DryRun && !request.PreMigrationApproved)
        {
            (DatabaseSchemaSnapshot snapshot, DatabaseAuditReport audit) = await pipeline.AuditDatabaseAsync(request, ct);
            DatabasePreMigrationPlan plan = pipeline.PlanPreMigration(snapshot, audit, request.PreMigrateTargetDatabase, request.PreMigrateCopyData);
            await stderr.WriteLineAsync($"\n[APPROVAL REQUIRED] Legacy Database Pre-Migration");
            await stderr.WriteLineAsync($"  Source (untouched): {plan.SourceDatabase} (health {plan.SourceHealthScore}/100, {audit.BlockingCount} blocking, {audit.WarningCount} warning)");
            await stderr.WriteLineAsync($"  New target DB:      {plan.TargetDatabase} (projected health {plan.ProjectedHealthScore}/100, {plan.Tables.Count} table(s), copyData={plan.CopyData})");
            await stderr.WriteAsync("  Approve creating this new modernized database before code generation? [y]es / [n]o: ");
            await stderr.FlushAsync(ct);
            string? answer = await stdin.ReadLineAsync(ct);
            if (!string.Equals(answer?.Trim(), "y", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase))
            {
                await stderr.WriteLineAsync("Pre-migration declined by user. No database was created.");
                return 1;
            }
            request = request with { PreMigrationApproved = true };
        }

        string runId = parsed.ResumeRunId ?? $"mig-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..28];
        IMemoryStore memory = provider.GetRequiredService<IMemoryStore>();
        string tracePath = memory.GetTracePath(runId);

        using var exporter = new JsonlTraceExporter(tracePath, runId);
        RunReport report = await pipeline.ExecuteAsync(request, runId, tracePath, ct);

        await PrintReportAsync(report, stdout, stderr);
        return report.Status == "failed" ? 1 : 0;
    }

    private static async Task<int> RunAgentAsync(
        ServiceProvider provider,
        AgentOptions options,
        CliParseResult parsed,
        TextReader stdin,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?>? getEnv,
        CancellationToken ct)
    {
        (IModelRouter? router, string? error) = LlmClientFactory.TryCreateRouter(
            options,
            parsed.Provider,
            parsed.Model,
            parsed.FastModel,
            parsed.ReasoningModel,
            parsed.DisableModelRouting,
            parsed.BaseUrl,
            getEnv);
        if (router is null)
        {
            if (parsed.FallbackToDeterministic)
            {
                await stderr.WriteLineAsync($"Warning: {error} Falling back to deterministic 'migrate' pipeline.");
                return await RunMigrateAsync(provider, options, parsed, stdin, stdout, stderr, ct);
            }
            await stderr.WriteLineAsync($"Error: {error}");
            return 1;
        }

        MigrationRequest request = BuildRequest(parsed, options);
        string runId = parsed.ResumeRunId ?? $"run-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..28];
        IMemoryStore memory = provider.GetRequiredService<IMemoryStore>();
        string tracePath = memory.GetTracePath(runId);

        using var exporter = new JsonlTraceExporter(tracePath, runId);
        var agent = new MigrationAgent(
            router,
            provider.GetRequiredService<ToolRegistry>(),
            provider.GetRequiredService<MigrationPipeline>(),
            provider.GetRequiredService<IFileSystem>(),
            memory,
            provider.GetRequiredService<ContextManager>(),
            options,
            provider.GetRequiredService<ILogger<MigrationAgent>>());

        IApprovalGate gate = parsed.AutoApprove ? new AutoApproveGate() : new ConsoleApprovalGate(stdin, stderr);
        AgentRunResult result = await agent.RunAsync(request, parsed.Goal, gate, runId, tracePath, ct);

        await stdout.WriteLineAsync();
        await stdout.WriteLineAsync(result.FinalMessage);
        await stdout.WriteLineAsync();
        await PrintReportAsync(result.Report, stdout, stderr);
        return result.Report.Status is "failed" ? 1 : 0;
    }

    private static MigrationRequest BuildRequest(CliParseResult parsed, AgentOptions options) =>
        MigrationRequest.CreateValidated(
            parsed.ConnectionString!,
            parsed.OutputName,
            parsed.OutputDirectory,
            parsed.CompatibilityLevel ?? options.DefaultCompatibilityLevel,
            parsed.Tables,
            parsed.SkipApi,
            parsed.SkipTests,
            parsed.WriteDevConnectionString,
            parsed.DryRun,
            parsed.Force,
            parsed.ResumeRunId,
            parsed.Parallel ?? options.MaxParallelScaffolds,
            parsed.UseDataAnnotations,
            parsed.UseDatabaseNames,
            parsed.AuditSchema,
            parsed.PreMigrate,
            parsed.PreMigrateTargetDatabase,
            !parsed.PreMigrateNoData,
            parsed.ApprovePreMigration);

    private static async Task PrintReportAsync(RunReport report, TextWriter stdout, TextWriter stderr)
    {
        await stdout.WriteLineAsync($"Run ID:    {report.RunId}");
        await stdout.WriteLineAsync($"Status:    {report.Status} ({report.StopReason})");
        await stdout.WriteLineAsync($"Duration:  {report.DurationMs:F0} ms");
        if (report.Mode == "agent")
        {
            await stdout.WriteLineAsync($"Model:     {report.Provider}/{report.Model} (routing={(report.ModelRoutingEnabled ? "on" : "off")})");
            if (report.ModelUsage.Count > 0)
            {
                string breakdown = string.Join(", ", report.ModelUsage.Values.Select(u => $"{u.Tier}:{u.Model}={u.Calls}x/{u.InputTokens + u.OutputTokens}tok"));
                await stdout.WriteLineAsync($"Routing:   {breakdown} (escalations={report.ModelEscalations}, downgrades={report.ModelDowngrades}, fallbacks={report.ModelFallbacks})");
            }
            await stdout.WriteLineAsync($"Turns:     {report.Turns} (delegations={report.Delegations}, compactions={report.Compactions})");
            await stdout.WriteLineAsync($"Tools:     {report.ToolCalls} (failures={report.ToolFailures}, guardrailBlocks={report.GuardrailBlocks})");
            await stdout.WriteLineAsync($"Tokens:    in={report.InputTokens}, out={report.OutputTokens}, total={report.TotalTokens} (~${report.EstimatedCostUsd:F4})");
        }
        if (report.TraceFile is not null)
        {
            await stdout.WriteLineAsync($"Trace:     {report.TraceFile}");
        }
        foreach (string w in report.Warnings)
        {
            await stderr.WriteLineAsync($"Warning:   {w}");
        }
        foreach (string e in report.Errors)
        {
            await stderr.WriteLineAsync($"Error:     {e}");
        }
    }

    private static TracerProvider? ConfigureOtelTracing(Func<string, string?>? getEnv)
    {
        Func<string, string?> env = getEnv ?? Environment.GetEnvironmentVariable;
        if (string.IsNullOrWhiteSpace(env("OTEL_EXPORTER_OTLP_ENDPOINT")))
        {
            return null;
        }
        return Sdk.CreateTracerProviderBuilder()
            .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(Telemetry.ServiceName, serviceVersion: Telemetry.ServiceVersion))
            .AddSource(Telemetry.ServiceName)
            .AddOtlpExporter()
            .Build();
    }

    private static MeterProvider? ConfigureOtelMetrics(Func<string, string?>? getEnv)
    {
        Func<string, string?> env = getEnv ?? Environment.GetEnvironmentVariable;
        if (string.IsNullOrWhiteSpace(env("OTEL_EXPORTER_OTLP_ENDPOINT")))
        {
            return null;
        }
        return Sdk.CreateMeterProviderBuilder()
            .SetResourceBuilder(ResourceBuilder.CreateDefault().AddService(Telemetry.ServiceName, serviceVersion: Telemetry.ServiceVersion))
            .AddMeter(Telemetry.ServiceName)
            .AddOtlpExporter()
            .Build();
    }
}
