using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CodeGenNetta.Web;

public sealed record StartRunRequest(
    string? Mode,
    string? ConnectionString,
    string? SolutionName,
    int? CompatibilityLevel,
    string? Goal,
    bool? DryRun,
    bool? SkipApi,
    bool? SkipTests,
    bool? WriteDevConnectionString,
    bool? FallbackToDeterministic,
    List<string>? Tables,
    int? MaxTurns,
    string? Provider,
    string? Model,
    bool? UseSample = null,
    bool? UseDataAnnotations = null,
    bool? UseDatabaseNames = null,
    string? FastModel = null,
    string? ReasoningModel = null,
    bool? EnableModelRouting = null,
    bool? AuditSchema = null,
    bool? PreMigrate = null,
    string? PreMigrateTargetDatabase = null,
    bool? PreMigrateCopyData = null,
    bool? PreMigrationApproved = null,
    string? PreMigrationApprovalToken = null);

public sealed record AuditDatabaseRequest(
    string? ConnectionString = null,
    bool? UseSample = null,
    List<string>? Tables = null,
    string? TargetDatabase = null,
    bool? CopyData = null);

public sealed record AddMemoryRequest(
    string? Category,
    string? Content,
    string? Scope,
    List<string>? Tags);

public static class WebServer
{
    private const string SampleDryRunConnectionString =
        "Server=sample-sql.local,1433;Database=Northwind2014;User Id=demo;TrustServerCertificate=True;";

    private const string SourceRepoZipUrl =
        "https://github.com/sollicito/agenticgennetta/archive/refs/heads/main.zip";

    private const string DocxContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private static readonly TimeSpan PreMigrationApprovalTtl = TimeSpan.FromMinutes(15);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static async Task<int> RunAsync(
        IServiceProvider rootServices,
        AgentOptions options,
        CliParseResult parsed,
        Func<string, string?>? getEnv = null,
        CancellationToken ct = default)
    {
        Func<string, string?> env = getEnv ?? Environment.GetEnvironmentVariable;
        int port = ResolvePort(parsed.Port, env);
        string? apiToken = env("CODEGENNETTA_API_TOKEN");
        bool mcpAllowMutations = string.Equals(env("CODEGENNETTA_MCP_ALLOW_MUTATIONS"), "true", StringComparison.OrdinalIgnoreCase);

        IMemoryStore memory = rootServices.GetRequiredService<IMemoryStore>();
        MigrationPipeline pipeline = rootServices.GetRequiredService<MigrationPipeline>();
        ToolRegistry tools = rootServices.GetRequiredService<ToolRegistry>();
        IFileSystem fs = rootServices.GetRequiredService<IFileSystem>();
        ContextManager contextManager = rootServices.GetRequiredService<ContextManager>();
        ILogger<MigrationAgent> agentLogger = rootServices.GetRequiredService<ILogger<MigrationAgent>>();

        await memory.SeedDefaultsIfEmptyAsync(ct);

        string runsRoot = Path.GetFullPath(Path.Combine(memory.StateDirectory, "runs"));
        fs.CreateDirectory(runsRoot);
        var runsGuard = new PathGuard(runsRoot);
        int maxConcurrentRuns = int.TryParse(env("CODEGENNETTA_MAX_CONCURRENT_RUNS"), out int parsedConc) && parsedConc is >= 1 and <= 4
            ? parsedConc
            : 1;
        using var concurrencyGate = new SemaphoreSlim(maxConcurrentRuns, maxConcurrentRuns);
        var preMigrationApprovals = new ConcurrentDictionary<string, PreMigrationApprovalEntry>(StringComparer.Ordinal);

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(parsed.Verbose ? LogLevel.Debug : LogLevel.Information);
        builder.Logging.AddSimpleConsole(o =>
        {
            o.SingleLine = true;
            o.TimestampFormat = "HH:mm:ss ";
        });
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        });

        await using WebApplication app = builder.Build();

        // Security headers
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com; img-src 'self' data:;";

            if (!string.IsNullOrWhiteSpace(apiToken) &&
                (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/mcp")))
            {
                if (!IsAuthorized(ctx.Request, apiToken))
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await ctx.Response.WriteAsJsonAsync(new { error = "Unauthorized. Provide Authorization: Bearer <token> or X-Api-Key." });
                    return;
                }
            }

            await next();
        });

        app.MapGet("/healthz", () => Results.Ok(new
        {
            status = "ok",
            service = Telemetry.ServiceName,
            version = Telemetry.ServiceVersion,
            utc = DateTimeOffset.UtcNow
        }));

        app.MapGet("/", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Content(DashboardHtml.Content, "text/html; charset=utf-8");
        });

        app.MapGet("/docs", (HttpContext ctx) =>
        {
            ctx.Response.Headers["Cache-Control"] = "no-store";
            return Results.Content(DocsHtml.Content, "text/html; charset=utf-8");
        });

        app.MapGet("/api/spec/md", () => ServeSpecFile("CodeGenNetta-Agentic-Specification.md", "text/markdown; charset=utf-8"));
        app.MapGet("/api/spec/pdf", () => ServeSpecFile("CodeGenNetta-Agentic-Specification.pdf", "application/pdf"));
        app.MapGet("/api/spec/docx", () => ServeSpecFile("CodeGenNetta-Agentic-Specification.docx", DocxContentType));
        app.MapGet("/api/spec/doc", () => ServeSpecFile("CodeGenNetta-Agentic-Specification.docx", DocxContentType));

        app.MapGet("/api/spec/generated/md", () => ServeSpecFile("CodeGenNetta-Generated-App-Specification.md", "text/markdown; charset=utf-8"));
        app.MapGet("/api/spec/generated/pdf", () => ServeSpecFile("CodeGenNetta-Generated-App-Specification.pdf", "application/pdf"));
        app.MapGet("/api/spec/generated/docx", () => ServeSpecFile("CodeGenNetta-Generated-App-Specification.docx", DocxContentType));
        app.MapGet("/api/spec/generated/doc", () => ServeSpecFile("CodeGenNetta-Generated-App-Specification.docx", DocxContentType));

        app.MapGet("/api/source/zip", () => Results.Redirect(SourceRepoZipUrl, permanent: false));

        app.MapPost("/api/database/audit", async (HttpRequest httpReq, CancellationToken token) =>
        {
            AuditDatabaseRequest? payload;
            try
            {
                payload = await JsonSerializer.DeserializeAsync<AuditDatabaseRequest>(httpReq.Body, JsonOptions, token);
            }
            catch (JsonException ex)
            {
                return Results.BadRequest(new { error = $"Invalid JSON payload: {ex.Message}" });
            }

            payload ??= new AuditDatabaseRequest();
            bool useSample = payload.UseSample ?? false;
            bool copyData = payload.CopyData ?? true;
            string? envConn = env("CODEGENNETTA_CONNECTION_STRING");

            DatabaseSchemaSnapshot snapshot;
            DatabaseAuditReport audit;
            string sourceServer;
            string sourceDatabase;
            bool samplePreview = false;

            if (useSample)
            {
                samplePreview = true;
                snapshot = BuildSampleLegacySnapshot();
                audit = LegacySchemaAuditor.Audit(snapshot);
                sourceServer = "sample-legacy-sql.local,1433";
                sourceDatabase = snapshot.DatabaseName;
            }
            else
            {
                string? conn = !string.IsNullOrWhiteSpace(payload.ConnectionString) ? payload.ConnectionString : envConn;
                if (string.IsNullOrWhiteSpace(conn))
                {
                    return Results.BadRequest(new
                    {
                        error = "A SQL Server connection string is required to audit a live database (or pass useSample: true for a sample messy-database preview)."
                    });
                }

                MigrationRequest probeReq;
                try
                {
                    probeReq = MigrationRequest.CreateValidated(
                        conn,
                        "AuditProbeApp",
                        runsGuard.ResolveSafePath("audit-probe"),
                        tables: payload.Tables,
                        dryRun: true,
                        force: true,
                        preMigrateTargetDatabase: payload.TargetDatabase);
                }
                catch (ArgumentException ex)
                {
                    return Results.BadRequest(new { error = SecretRedactor.Redact(ex.Message) });
                }

                try
                {
                    (snapshot, audit) = await pipeline.AuditDatabaseAsync(probeReq, token);
                }
                catch (Exception ex)
                {
                    return Results.BadRequest(new { error = $"Database schema audit failed: {SecretRedactor.Redact(ex.Message)}" });
                }

                sourceServer = InputValidator.ExtractServerName(probeReq.ConnectionString);
                sourceDatabase = probeReq.DatabaseName;
            }

            DatabasePreMigrationPlan plan;
            try
            {
                plan = pipeline.PlanPreMigration(snapshot, audit, payload.TargetDatabase, copyData);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = SecretRedactor.Redact(ex.Message) });
            }

            PruneExpiredApprovals(preMigrationApprovals);
            string? approvalToken = null;
            DateTimeOffset? expiresAtUtc = null;
            if (!samplePreview)
            {
                approvalToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
                expiresAtUtc = DateTimeOffset.UtcNow.Add(PreMigrationApprovalTtl);
                preMigrationApprovals[approvalToken] = new PreMigrationApprovalEntry(
                    sourceServer,
                    sourceDatabase,
                    plan.TargetDatabase,
                    plan.CopyData,
                    expiresAtUtc.Value);
            }

            return Results.Ok(new
            {
                samplePreview,
                sourceServer,
                sourceDatabase,
                targetDatabase = plan.TargetDatabase,
                copyData = plan.CopyData,
                approvalToken,
                approvalExpiresAtUtc = expiresAtUtc,
                audit,
                plan
            });
        });

        app.MapGet("/api/status", async (CancellationToken token) =>
        {
            bool hasGemini = !string.IsNullOrWhiteSpace(env("GEMINI_API_KEY"));
            bool hasAnthropic = !string.IsNullOrWhiteSpace(env("ANTHROPIC_API_KEY"));
            bool hasOpenAi = !string.IsNullOrWhiteSpace(env("OPENAI_API_KEY"));
            bool hasOtlp = !string.IsNullOrWhiteSpace(env("OTEL_EXPORTER_OTLP_ENDPOINT"));
            string activeProvider = hasGemini ? "gemini" : hasAnthropic ? "anthropic" : hasOpenAi ? "openai" : "none (deterministic only)";
            string activeModel = hasGemini ? options.GeminiModel : hasAnthropic ? options.AnthropicModel : hasOpenAi ? options.OpenAiModel : "n/a";

            string? defaultConn = env("CODEGENNETTA_CONNECTION_STRING");
            bool hasDefaultConn = !string.IsNullOrWhiteSpace(defaultConn);

            IReadOnlyList<RunReport> runs = await memory.ListReportsAsync(100, token);
            IReadOnlyList<MemoryEntry> memories = await memory.ListMemoriesAsync(ct: token);

            return Results.Ok(new
            {
                service = Telemetry.ServiceName,
                version = Telemetry.ServiceVersion,
                provider = activeProvider,
                model = activeModel,
                modelRoutingEnabled = options.EnableModelRouting,
                modelTiers = hasGemini
                    ? new { fast = options.GeminiFastModel, balanced = options.GeminiModel, reasoning = options.GeminiReasoningModel }
                    : hasAnthropic
                        ? new { fast = options.AnthropicFastModel, balanced = options.AnthropicModel, reasoning = options.AnthropicReasoningModel }
                        : hasOpenAi
                            ? new { fast = options.OpenAiFastModel, balanced = options.OpenAiModel, reasoning = options.OpenAiReasoningModel }
                            : (object?)null,
                geminiConfigured = hasGemini,
                anthropicConfigured = hasAnthropic,
                openAiConfigured = hasOpenAi,
                otlpConfigured = hasOtlp,
                defaultConnectionConfigured = hasDefaultConn,
                defaultConnectionServer = hasDefaultConn ? InputValidator.ExtractServerName(defaultConn!) : null,
                defaultConnectionDatabase = hasDefaultConn ? InputValidator.ExtractDatabaseName(defaultConn!) : null,
                apiTokenRequired = !string.IsNullOrWhiteSpace(apiToken),
                mcpMutationsAllowed = mcpAllowMutations,
                toolCount = tools.AllTools.Count,
                runCount = runs.Count,
                memoryCount = memories.Count,
                specialists = new[]
                {
                    new { SpecialistRoles.SchemaAnalyst.Name, SpecialistRoles.SchemaAnalyst.Description, toolCount = SpecialistRoles.SchemaAnalyst.AllowedTools!.Count, defaultTier = SpecialistRoles.SchemaAnalyst.DefaultTier.ToString().ToLowerInvariant() },
                    new { SpecialistRoles.CodeScaffolder.Name, SpecialistRoles.CodeScaffolder.Description, toolCount = SpecialistRoles.CodeScaffolder.AllowedTools!.Count, defaultTier = SpecialistRoles.CodeScaffolder.DefaultTier.ToString().ToLowerInvariant() },
                    new { SpecialistRoles.BuildRepair.Name, SpecialistRoles.BuildRepair.Description, toolCount = SpecialistRoles.BuildRepair.AllowedTools!.Count, defaultTier = SpecialistRoles.BuildRepair.DefaultTier.ToString().ToLowerInvariant() },
                    new { SpecialistRoles.TestAuditor.Name, SpecialistRoles.TestAuditor.Description, toolCount = SpecialistRoles.TestAuditor.AllowedTools!.Count, defaultTier = SpecialistRoles.TestAuditor.DefaultTier.ToString().ToLowerInvariant() }
                }
            });
        });

        app.MapGet("/api/doctor", async (CancellationToken token) =>
            Results.Ok(await pipeline.CheckPrerequisitesAsync(runsRoot, token)));

        app.MapGet("/api/tools", () => Results.Ok(new
        {
            count = tools.AllTools.Count,
            tools = tools.AllTools.Select(t => new
            {
                t.Name,
                t.Description,
                riskLevel = t.RiskLevel.ToString(),
                t.IsIdempotent,
                inputSchema = t.InputSchema
            })
        }));

        app.MapGet("/api/memory", async (string? q, string? category, int? limit, CancellationToken token) =>
        {
            int take = Math.Clamp(limit ?? 50, 1, 200);
            if (!string.IsNullOrWhiteSpace(q))
            {
                IReadOnlyList<MemorySearchResult> matches = await memory.SearchMemoriesAsync(q, category: category, topK: take, ct: token);
                return Results.Ok(new
                {
                    mode = "search",
                    items = matches.Select(m => new { m.Score, entry = m.Entry })
                });
            }

            IReadOnlyList<MemoryEntry> all = await memory.ListMemoriesAsync(category, token);
            return Results.Ok(new
            {
                mode = "list",
                items = all.Take(take).Select(e => new { score = (double?)null, entry = e })
            });
        });

        app.MapPost("/api/memory/seed", async (CancellationToken token) =>
        {
            int added = await memory.SeedDefaultsIfEmptyAsync(token);
            return Results.Ok(new { seeded = added });
        });

        app.MapPost("/api/memory", async (AddMemoryRequest body, CancellationToken token) =>
        {
            if (string.IsNullOrWhiteSpace(body.Content) || body.Content.Trim().Length < 5)
            {
                return Results.BadRequest(new { error = "Memory content must be at least 5 characters." });
            }

            MemoryEntry saved = await memory.SaveMemoryAsync(
                body.Category ?? "lesson",
                body.Content,
                body.Scope ?? "global",
                body.Tags,
                0.9,
                token);
            return Results.Ok(saved);
        });

        app.MapGet("/api/runs", async (int? limit, CancellationToken token) =>
        {
            int take = Math.Clamp(limit ?? 30, 1, 200);
            IReadOnlyList<RunReport> reports = await memory.ListReportsAsync(take, token);
            return Results.Ok(reports.Select(r => new
            {
                report = r,
                downloadable = CanDownloadRun(runsGuard, fs, r.RunId)
            }));
        });

        app.MapGet("/api/runs/{runId}", async (string runId, CancellationToken token) =>
        {
            RunReport? report = await memory.LoadReportAsync(runId, token);
            if (report is null) return Results.NotFound(new { error = $"Run '{runId}' not found." });
            return Results.Ok(new { report, downloadable = CanDownloadRun(runsGuard, fs, report.RunId) });
        });

        app.MapGet("/api/runs/{runId}/trace", async (string runId, CancellationToken token) =>
        {
            string resolvedId = runId;
            if (string.Equals(runId, "latest", StringComparison.OrdinalIgnoreCase))
            {
                RunReport? latest = await memory.LoadReportAsync("latest", token);
                if (latest is null) return Results.NotFound(new { error = "No runs recorded yet." });
                resolvedId = latest.RunId;
            }

            List<SpanRecord> spans = await JsonlTraceExporter.ReadTraceAsync(memory.GetTracePath(resolvedId), token);
            return Results.Ok(new
            {
                runId = resolvedId,
                spanCount = spans.Count,
                tree = JsonlTraceExporter.FormatTraceTree(spans),
                spans
            });
        });

        async Task<(PreparedRun? Prepared, IResult? ErrorResult)> TryPrepareRunAsync(HttpRequest httpReq, CancellationToken token)
        {
            StartRunRequest? payload;
            try
            {
                payload = await JsonSerializer.DeserializeAsync<StartRunRequest>(httpReq.Body, JsonOptions, token);
            }
            catch (JsonException ex)
            {
                return (null, Results.BadRequest(new { error = $"Invalid JSON payload: {ex.Message}" }));
            }

            if (payload is null)
            {
                return (null, Results.BadRequest(new { error = "Request body is required." }));
            }

            string mode = (payload.Mode ?? "migrate").Trim().ToLowerInvariant();
            if (mode is not ("agent" or "migrate"))
            {
                return (null, Results.BadRequest(new { error = "Mode must be 'agent' or 'migrate'." }));
            }

            bool dryRun = payload.DryRun ?? true;
            bool useSample = payload.UseSample ?? false;
            string? envConn = env("CODEGENNETTA_CONNECTION_STRING");
            string conn;
            string connectionSource;

            if (!string.IsNullOrWhiteSpace(payload.ConnectionString))
            {
                conn = payload.ConnectionString;
                connectionSource = "request";
            }
            else if (useSample)
            {
                if (!dryRun)
                {
                    return (null, Results.BadRequest(new { error = "The built-in sample connection string can only be used with Dry Run enabled." }));
                }

                conn = SampleDryRunConnectionString;
                connectionSource = "sample";
            }
            else if (!string.IsNullOrWhiteSpace(envConn))
            {
                conn = envConn;
                connectionSource = "env";
            }
            else
            {
                return (null, Results.BadRequest(new
                {
                    error = "A SQL Server connection string is required. Enter one in the box above, or click 'Run Sample Dry-Run'."
                }));
            }

            string solutionName = string.IsNullOrWhiteSpace(payload.SolutionName)
                ? InputValidator.SuggestSolutionName(InputValidator.ExtractDatabaseName(conn))
                : payload.SolutionName.Trim();
            string runId = $"{(mode == "agent" ? "run" : "mig")}-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"[..28];
            string runOutputDir = runsGuard.ResolveSafePath(runId);

            bool preMigrate = payload.PreMigrate ?? false;
            bool preMigrateCopyData = payload.PreMigrateCopyData ?? true;
            bool preMigrationApproved = payload.PreMigrationApproved ?? false;
            string? targetDb = string.IsNullOrWhiteSpace(payload.PreMigrateTargetDatabase)
                ? null
                : payload.PreMigrateTargetDatabase.Trim();

            if (preMigrate && !dryRun)
            {
                if (!preMigrationApproved || string.IsNullOrWhiteSpace(payload.PreMigrationApprovalToken))
                {
                    return (null, Results.BadRequest(new
                    {
                        error = "Pre-migration requires explicit human approval. Run 'Audit & Pre-Migrate Legacy DB', review the generated SQL plan, and approve before executing.",
                        errorCode = "APPROVAL_REQUIRED"
                    }));
                }

                PruneExpiredApprovals(preMigrationApprovals);
                if (!preMigrationApprovals.TryRemove(payload.PreMigrationApprovalToken.Trim(), out PreMigrationApprovalEntry? entry) ||
                    entry.ExpiresAtUtc < DateTimeOffset.UtcNow)
                {
                    return (null, Results.BadRequest(new
                    {
                        error = "Pre-migration approval token is missing, already used, or expired. Re-run the schema audit to obtain a fresh approval token.",
                        errorCode = "APPROVAL_REQUIRED"
                    }));
                }

                string reqServer = InputValidator.ExtractServerName(conn);
                string reqDb = InputValidator.ExtractDatabaseName(conn);
                string resolvedTarget = targetDb ?? entry.TargetDatabase;
                if (!string.Equals(entry.Server, reqServer, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(entry.SourceDatabase, reqDb, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(entry.TargetDatabase, resolvedTarget, StringComparison.OrdinalIgnoreCase) ||
                    entry.CopyData != preMigrateCopyData)
                {
                    return (null, Results.BadRequest(new
                    {
                        error = "Pre-migration approval token does not match the requested source server, source database, target database, or copy-data setting. Re-run the schema audit and re-approve.",
                        errorCode = "APPROVAL_REQUIRED"
                    }));
                }

                targetDb = entry.TargetDatabase;
            }

            MigrationRequest request;
            try
            {
                request = MigrationRequest.CreateValidated(
                    conn,
                    solutionName,
                    runOutputDir,
                    payload.CompatibilityLevel ?? options.DefaultCompatibilityLevel,
                    payload.Tables,
                    payload.SkipApi ?? false,
                    payload.SkipTests ?? false,
                    payload.WriteDevConnectionString ?? !dryRun,
                    dryRun,
                    force: true,
                    useDataAnnotations: payload.UseDataAnnotations ?? false,
                    useDatabaseNames: payload.UseDatabaseNames ?? false,
                    auditSchema: (payload.AuditSchema ?? false) || preMigrate,
                    preMigrate: preMigrate,
                    preMigrateTargetDatabase: targetDb,
                    preMigrateCopyData: preMigrateCopyData,
                    preMigrationApproved: preMigrationApproved);
            }
            catch (Exception ex) when (ex is ArgumentException)
            {
                return (null, Results.BadRequest(new { error = SecretRedactor.Redact(ex.Message) }));
            }

            IModelRouter? router = null;
            AgentOptions? effectiveOptions = null;
            if (mode == "agent")
            {
                effectiveOptions = new AgentOptions
                {
                    Provider = options.Provider,
                    EnableModelRouting = payload.EnableModelRouting ?? options.EnableModelRouting,
                    GeminiFastModel = options.GeminiFastModel,
                    GeminiModel = options.GeminiModel,
                    GeminiReasoningModel = options.GeminiReasoningModel,
                    AnthropicFastModel = options.AnthropicFastModel,
                    AnthropicModel = options.AnthropicModel,
                    AnthropicReasoningModel = options.AnthropicReasoningModel,
                    AnthropicBaseUrl = options.AnthropicBaseUrl,
                    OpenAiFastModel = options.OpenAiFastModel,
                    OpenAiModel = options.OpenAiModel,
                    OpenAiReasoningModel = options.OpenAiReasoningModel,
                    OpenAiBaseUrl = options.OpenAiBaseUrl,
                    MaxTurns = Math.Clamp(payload.MaxTurns ?? options.MaxTurns, 1, 100),
                    MaxSpecialistTurns = options.MaxSpecialistTurns,
                    MaxTokenBudget = options.MaxTokenBudget,
                    MaxContextTokens = options.MaxContextTokens,
                    MaxToolOutputChars = options.MaxToolOutputChars,
                    MaxIdenticalFailures = options.MaxIdenticalFailures,
                    MaxDelegationDepth = options.MaxDelegationDepth,
                    CommandTimeoutSeconds = options.CommandTimeoutSeconds,
                    LlmTimeoutSeconds = options.LlmTimeoutSeconds,
                    MaxRetries = options.MaxRetries,
                    StateDirectory = options.StateDirectory,
                    EnableReflection = options.EnableReflection
                };

                (router, string? llmError) = LlmClientFactory.TryCreateRouter(
                    effectiveOptions,
                    payload.Provider,
                    payload.Model,
                    payload.FastModel,
                    payload.ReasoningModel,
                    disableModelRouting: !effectiveOptions.EnableModelRouting,
                    getEnv: env);
                if (router is null && !(payload.FallbackToDeterministic ?? false))
                {
                    return (null, Results.BadRequest(new
                    {
                        error = llmError ?? "No LLM API key configured.",
                        hint = "Configure GEMINI_API_KEY, ANTHROPIC_API_KEY, or OPENAI_API_KEY on the Cloud Run service, or enable 'Fallback to deterministic'."
                    }));
                }
            }

            var connectionTarget = new
            {
                source = connectionSource,
                server = InputValidator.ExtractServerName(request.ConnectionString),
                database = request.DatabaseName
            };

            return (new PreparedRun(mode, payload, request, runId, runOutputDir, dryRun, connectionTarget, router, effectiveOptions), null);
        }

        async Task<object> ExecutePreparedRunAsync(PreparedRun prep, Action<string, string, string>? onProgress, CancellationToken token)
        {
            string tracePath = memory.GetTracePath(prep.RunId);
            using var exporter = new JsonlTraceExporter(tracePath, prep.RunId);

            try
            {
                if (prep.Router is not null && prep.EffectiveOptions is not null)
                {
                    onProgress?.Invoke("agent", "running", "Autonomous multi-agent supervisor is planning and executing...");
                    var agent = new MigrationAgent(prep.Router, tools, pipeline, fs, memory, contextManager, prep.EffectiveOptions, agentLogger);
                    IApprovalGate runGate = new WebRunApprovalGate(prep.Request.PreMigrationApproved || prep.DryRun);
                    AgentRunResult agentRes = await agent.RunAsync(prep.Request, prep.Payload.Goal, runGate, prep.RunId, tracePath, token);
                    return new
                    {
                        report = agentRes.Report,
                        dryRun = prep.DryRun,
                        writeDevConnectionString = prep.Request.WriteDevConnectionString,
                        connectionTarget = prep.ConnectionTarget,
                        finalMessage = agentRes.FinalMessage,
                        plan = agentRes.Plan,
                        downloadUrl = CanDownloadRun(runsGuard, fs, prep.RunId) ? $"/api/runs/{prep.RunId}/download" : null
                    };
                }

                RunReport report = await pipeline.ExecuteAsync(prep.Request, prep.RunId, tracePath, token, onProgress);
                return new
                {
                    report,
                    dryRun = prep.DryRun,
                    writeDevConnectionString = prep.Request.WriteDevConnectionString,
                    connectionTarget = prep.ConnectionTarget,
                    finalMessage = report.Summary,
                    plan = (MigrationPlan?)null,
                    downloadUrl = CanDownloadRun(runsGuard, fs, prep.RunId) ? $"/api/runs/{prep.RunId}/download" : null
                };
            }
            finally
            {
                TryCleanupBuildArtifactsAndOldRuns(runsRoot, prep.RunOutputDir, keepCount: 3);
            }
        }

        app.MapPost("/api/runs", async (HttpRequest httpReq, CancellationToken token) =>
        {
            (PreparedRun? prep, IResult? errorResult) = await TryPrepareRunAsync(httpReq, token);
            if (errorResult is not null || prep is null) return errorResult!;

            if (!await concurrencyGate.WaitAsync(TimeSpan.FromSeconds(5), token))
            {
                return Results.Json(
                    new { error = "Another migration run is already in progress on this instance. Please wait for it to finish." },
                    statusCode: StatusCodes.Status429TooManyRequests);
            }

            try
            {
                object responsePayload = await ExecutePreparedRunAsync(prep, null, token);
                return Results.Ok(responsePayload);
            }
            finally
            {
                concurrencyGate.Release();
            }
        });

        app.MapPost("/api/runs/stream", async (HttpContext httpCtx, CancellationToken token) =>
        {
            (PreparedRun? prep, IResult? errorResult) = await TryPrepareRunAsync(httpCtx.Request, token);
            if (errorResult is not null || prep is null)
            {
                await errorResult!.ExecuteAsync(httpCtx);
                return;
            }

            if (!await concurrencyGate.WaitAsync(TimeSpan.FromSeconds(5), token))
            {
                await Results.Json(
                    new { error = "Another migration run is already in progress on this instance. Please wait for it to finish." },
                    statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(httpCtx);
                return;
            }

            httpCtx.Response.Headers["Content-Type"] = "text/event-stream; charset=utf-8";
            httpCtx.Response.Headers["Cache-Control"] = "no-cache, no-store";
            httpCtx.Response.Headers["X-Accel-Buffering"] = "no";

            var channel = Channel.CreateUnbounded<string>();
            void SendEvent(object evt)
            {
                string json = JsonSerializer.Serialize(evt, JsonOptions);
                channel.Writer.TryWrite($"data: {json}\n\n");
            }

            Task pump = Task.Run(async () =>
            {
                try
                {
                    ChannelReader<string> reader = channel.Reader;
                    Task<bool>? pendingRead = null;
                    while (!token.IsCancellationRequested)
                    {
                        pendingRead ??= reader.WaitToReadAsync(token).AsTask();
                        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                        Task delay = Task.Delay(TimeSpan.FromSeconds(15), delayCts.Token);
                        Task finished = await Task.WhenAny(pendingRead, delay);
                        delayCts.Cancel();
                        if (finished == pendingRead)
                        {
                            bool hasData = await pendingRead;
                            pendingRead = null;
                            if (!hasData) break;
                            while (reader.TryRead(out string? line))
                            {
                                await httpCtx.Response.WriteAsync(line, token);
                            }
                            await httpCtx.Response.Body.FlushAsync(token);
                        }
                        else
                        {
                            await httpCtx.Response.WriteAsync(": keepalive\n\n", token);
                            await httpCtx.Response.Body.FlushAsync(token);
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (IOException) { }
            }, CancellationToken.None);

            try
            {
                SendEvent(new
                {
                    type = "started",
                    runId = prep.RunId,
                    mode = prep.Router is not null ? "agent" : "migrate",
                    database = prep.Request.DatabaseName,
                    solutionName = prep.Request.SolutionName,
                    dryRun = prep.DryRun
                });

                void OnProgress(string step, string state, string detail)
                {
                    string safe = SecretRedactor.Redact(detail);
                    if (safe.Length > 500) safe = safe[..500] + "...";
                    SendEvent(new { type = "progress", runId = prep.RunId, step, state, detail = safe });
                }

                object responsePayload = await ExecutePreparedRunAsync(prep, OnProgress, token);
                SendEvent(new { type = "result", payload = responsePayload });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                SendEvent(new { type = "error", error = SecretRedactor.Redact(ex.Message) });
            }
            finally
            {
                channel.Writer.TryComplete();
                await pump;
                concurrencyGate.Release();
            }
        });

        app.MapGet("/api/runs/{runId}/download", (string runId) =>
        {
            string runDir;
            try
            {
                runDir = runsGuard.ResolveSafePath(runId);
            }
            catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException)
            {
                return Results.BadRequest(new { error = "Invalid runId." });
            }

            if (!fs.DirectoryExists(runDir) || fs.IsDirectoryEmpty(runDir))
            {
                return Results.NotFound(new { error = "No downloadable files exist for this run (dry-run or expired)." });
            }

            var ms = new MemoryStream();
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (string file in fs.GetFiles(runDir, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(runDir, file).Replace('\\', '/');
                    if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                        rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    archive.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
                }
            }
            ms.Position = 0;
            return Results.File(ms, "application/zip", $"{runId}.zip");
        });

        app.MapPost("/mcp", async (HttpRequest httpReq, CancellationToken token) =>
        {
            using var reader = new StreamReader(httpReq.Body, Encoding.UTF8);
            string body = await reader.ReadToEndAsync(token);

            string mcpWork = runsGuard.ResolveSafePath("mcp-sandbox");
            fs.CreateDirectory(mcpWork);
            string conn = env("CODEGENNETTA_CONNECTION_STRING") ?? MigrationPipeline.ConnectionPlaceholder;
            MigrationRequest req = MigrationRequest.CreateValidated(conn, "GeneratedApp", mcpWork, dryRun: !mcpAllowMutations, force: true);

            var ctx = new ToolExecutionContext
            {
                RunId = $"mcp-http-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}",
                Request = req,
                PathGuard = new PathGuard(mcpWork),
                FileSystem = fs,
                Pipeline = pipeline,
                MemoryStore = memory
            };

            IApprovalGate gate = mcpAllowMutations ? new AutoApproveGate() : new PolicyApprovalGate(new DenyMutatingGate());
            var server = new McpServer(tools, ctx, gate, memory);
            string? response = await server.HandleMessageAsync(body, token);
            return response is null
                ? Results.NoContent()
                : Results.Content(response, "application/json; charset=utf-8");
        });

        await Microsoft.Extensions.Hosting.HostingAbstractionsHostExtensions.RunAsync(app, ct);
        return 0;
    }

    private sealed record PreMigrationApprovalEntry(
        string Server,
        string SourceDatabase,
        string TargetDatabase,
        bool CopyData,
        DateTimeOffset ExpiresAtUtc);

    private sealed class WebRunApprovalGate(bool allowPreMigration) : IApprovalGate
    {
        public Task<ApprovalDecision> RequestApprovalAsync(ITool tool, string redactedArguments, CancellationToken ct = default)
        {
            if (tool.RiskLevel == ToolRiskLevel.ReadOnly)
            {
                return Task.FromResult(ApprovalDecision.Approved);
            }

            if (string.Equals(tool.Name, "execute_database_premigration", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(allowPreMigration ? ApprovalDecision.Approved : ApprovalDecision.Denied);
            }

            return Task.FromResult(tool.RiskLevel == ToolRiskLevel.Destructive
                ? ApprovalDecision.Denied
                : ApprovalDecision.Approved);
        }
    }

    private static void PruneExpiredApprovals(ConcurrentDictionary<string, PreMigrationApprovalEntry> store)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        foreach (KeyValuePair<string, PreMigrationApprovalEntry> kv in store)
        {
            if (kv.Value.ExpiresAtUtc < now)
            {
                store.TryRemove(kv.Key, out _);
            }
        }
    }

    private static DatabaseSchemaSnapshot BuildSampleLegacySnapshot() =>
        new(
            "LegacyOrders2014",
            110,
            [
                new TableSchema(
                    "dbo",
                    "Order Details",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("Order ID", "int", IsNullable: false),
                        new ColumnSchema("Product Code", "varchar", MaxLength: 40, IsNullable: false),
                        new ColumnSchema("Unit Price", "money", Precision: 19, Scale: 4, IsNullable: false),
                        new ColumnSchema("Notes", "ntext", IsNullable: true),
                        new ColumnSchema("RawPayload", "sql_variant", IsNullable: true),
                        new ColumnSchema("class", "nvarchar", MaxLength: 60, IsNullable: true),
                        new ColumnSchema("Created Date", "datetime", IsNullable: false)
                    ],
                    PrimaryKeyColumns: ["Order ID", "Product Code"],
                    ForeignKeys: [],
                    ApproximateRowCount: 4820),
                new TableSchema(
                    "dbo",
                    "AuditLog",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("EventTime", "smalldatetime", IsNullable: false),
                        new ColumnSchema("Message", "text", IsNullable: true),
                        new ColumnSchema("Snapshot", "image", IsNullable: true),
                        new ColumnSchema("RowVer", "timestamp", IsNullable: false)
                    ],
                    PrimaryKeyColumns: [],
                    ForeignKeys: [],
                    ApproximateRowCount: 19500),
                new TableSchema(
                    "dbo",
                    "Users",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("UserId", "int", IsNullable: false, IsIdentity: true),
                        new ColumnSchema("Email", "nvarchar", MaxLength: 200, IsNullable: false)
                    ],
                    PrimaryKeyColumns: ["UserId"],
                    ForeignKeys: [],
                    ApproximateRowCount: 420),
                new TableSchema(
                    "sales",
                    "Users",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("UserId", "int", IsNullable: false, IsIdentity: true),
                        new ColumnSchema("Territory", "nvarchar", MaxLength: 80, IsNullable: true),
                        new ColumnSchema("ManagerId", "int", IsNullable: true)
                    ],
                    PrimaryKeyColumns: ["UserId"],
                    ForeignKeys:
                    [
                        new ForeignKeySchema("FK_SalesUsers_Users", "ManagerId", "dbo", "Users", "UserId", "CASCADE")
                    ],
                    ApproximateRowCount: 85)
            ]);

    private sealed record PreparedRun(
        string Mode,
        StartRunRequest Payload,
        MigrationRequest Request,
        string RunId,
        string RunOutputDir,
        bool DryRun,
        object ConnectionTarget,
        IModelRouter? Router,
        AgentOptions? EffectiveOptions);

    private static void TryCleanupBuildArtifactsAndOldRuns(string runsRoot, string currentRunDir, int keepCount)
    {
        try
        {
            if (Directory.Exists(currentRunDir))
            {
                foreach (string sub in Directory.EnumerateDirectories(currentRunDir, "*", SearchOption.AllDirectories).ToList())
                {
                    string name = Path.GetFileName(sub);
                    if ((name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                         name.Equals("obj", StringComparison.OrdinalIgnoreCase)) &&
                        Directory.Exists(sub))
                    {
                        try { Directory.Delete(sub, recursive: true); } catch { }
                    }
                }
            }

            if (Directory.Exists(runsRoot))
            {
                string currentFull = Path.GetFullPath(currentRunDir);
                List<DirectoryInfo> runDirs = Directory.EnumerateDirectories(runsRoot)
                    .Select(d => new DirectoryInfo(d))
                    .Where(d => !d.Name.Equals("mcp-sandbox", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(d => d.LastWriteTimeUtc)
                    .ToList();

                foreach (DirectoryInfo oldDir in runDirs.Skip(Math.Max(1, keepCount)))
                {
                    if (string.Equals(oldDir.FullName, currentFull, StringComparison.OrdinalIgnoreCase)) continue;
                    try { oldDir.Delete(recursive: true); } catch { }
                }
            }
        }
        catch
        {
            // Best-effort cleanup of ephemeral in-memory tmpfs files
        }
    }

    private static IResult ServeSpecFile(string fileName, string contentType)
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "docs", fileName),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "docs", fileName))
        ];

        foreach (string path in candidates)
        {
            if (File.Exists(path))
            {
                return Results.File(path, contentType, fileDownloadName: fileName);
            }
        }

        return Results.NotFound(new { error = $"Specification file '{fileName}' is not bundled in this deployment." });
    }

    private static int ResolvePort(int? portArg, Func<string, string?> env)
    {
        if (portArg is int p) return p;
        string? raw = env("PORT");
        if (int.TryParse(raw, out int envPort) && envPort is >= 1 and <= 65535) return envPort;
        return 8080;
    }

    private static bool CanDownloadRun(PathGuard runsGuard, IFileSystem fs, string runId)
    {
        try
        {
            string dir = runsGuard.ResolveSafePath(runId);
            return fs.DirectoryExists(dir) && !fs.IsDirectoryEmpty(dir);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsAuthorized(HttpRequest req, string expectedToken)
    {
        string? supplied = null;
        if (req.Headers.TryGetValue("Authorization", out var authValues))
        {
            string header = authValues.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                supplied = header["Bearer ".Length..].Trim();
            }
        }
        else if (req.Headers.TryGetValue("X-Api-Key", out var keyValues))
        {
            supplied = keyValues.ToString().Trim();
        }

        if (string.IsNullOrEmpty(supplied)) return false;
        byte[] a = Encoding.UTF8.GetBytes(supplied);
        byte[] b = Encoding.UTF8.GetBytes(expectedToken);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
