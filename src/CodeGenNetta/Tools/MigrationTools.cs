using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodeGenNetta.Database;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Memory;

namespace CodeGenNetta.Tools;

internal sealed class DelegateTool : ITool
{
    private readonly Func<JsonElement, ToolExecutionContext, CancellationToken, Task<ToolResult>> _handler;

    public DelegateTool(
        string name,
        string description,
        ToolRiskLevel riskLevel,
        bool isIdempotent,
        string schemaJson,
        Func<JsonElement, ToolExecutionContext, CancellationToken, Task<ToolResult>> handler)
    {
        Name = name;
        Description = description;
        RiskLevel = riskLevel;
        IsIdempotent = isIdempotent;
        InputSchema = ToolArgumentValidator.ParseSchema(schemaJson);
        _handler = handler;
    }

    public string Name { get; }
    public string Description { get; }
    public ToolRiskLevel RiskLevel { get; }
    public bool IsIdempotent { get; }
    public JsonElement InputSchema { get; }

    public Task<ToolResult> ExecuteAsync(JsonElement arguments, ToolExecutionContext context, CancellationToken ct = default) =>
        _handler(arguments, context, ct);
}

public static class MigrationTools
{
    private const string EmptyObjectSchema = """{"type":"object","properties":{},"additionalProperties":false}""";

    public static IReadOnlyList<ITool> CreateAll() =>
    [
        new DelegateTool(
            "check_prerequisites",
            "Verify that dotnet SDK, dotnet-ef, and dotnet-aspnet-codegenerator are installed and accessible.",
            ToolRiskLevel.ReadOnly,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) =>
            {
                PrerequisiteReport report = await ctx.Pipeline.CheckPrerequisitesAsync(ctx.Request.OutputDirectory, ct);
                string summary = string.Join("; ", report.Checks.Select(c => $"{c.Name}={(c.Installed ? "OK (" + c.Detail + ")" : "MISSING")}"));
                return report.AllReady
                    ? ToolResult.Ok(summary, report)
                    : ToolResult.Fail("MISSING_PREREQUISITES", summary, isRetryable: false, data: report);
            }),

        new DelegateTool(
            "inspect_workspace",
            "List files and directories inside the output workspace root (skips bin/obj).",
            ToolRiskLevel.ReadOnly,
            true,
            """{"type":"object","properties":{"subpath":{"type":"string","description":"Optional relative directory inside output root."},"max_entries":{"type":"integer","minimum":1,"maximum":500}},"additionalProperties":false}""",
            (args, ctx, _) =>
            {
                string sub = GetOptionalString(args, "subpath") ?? ".";
                int max = GetOptionalInt(args, "max_entries") ?? 150;
                string target = ctx.PathGuard.ResolveSafePath(sub);
                if (!ctx.FileSystem.DirectoryExists(target))
                {
                    return Task.FromResult(ToolResult.Ok($"Directory '{sub}' does not exist yet (will be created on create_solution).", new { exists = false, entries = Array.Empty<string>() }));
                }

                List<string> entries = ctx.FileSystem.GetFiles(target, "*", SearchOption.AllDirectories)
                    .Select(f => ctx.PathGuard.GetRelativePath(f).Replace('\\', '/'))
                    .Where(rel => !rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase) &&
                                  !rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase) &&
                                  !rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) &&
                                  !rel.StartsWith("obj/", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                    .Take(max)
                    .ToList();

                return Task.FromResult(ToolResult.Ok(
                    entries.Count == 0 ? "Workspace directory exists and is empty." : $"Found {entries.Count} file(s):\n" + string.Join('\n', entries),
                    new { exists = true, count = entries.Count, entries }));
            }),

        new DelegateTool(
            "record_plan",
            "Create or replace the pinned structured migration plan so progress is preserved across turns and context compaction.",
            ToolRiskLevel.ReadOnly,
            true,
            """
            {
              "type": "object",
              "properties": {
                "goal": { "type": "string", "minLength": 1, "maxLength": 500 },
                "steps": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": {
                      "id": { "type": "string", "minLength": 1, "maxLength": 40 },
                      "title": { "type": "string", "minLength": 1, "maxLength": 200 },
                      "status": { "type": "string", "enum": ["pending", "in_progress", "done", "failed", "skipped"] },
                      "owner": { "type": "string", "maxLength": 60 },
                      "notes": { "type": "string", "maxLength": 400 }
                    },
                    "required": ["id", "title"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["goal", "steps"],
              "additionalProperties": false
            }
            """,
            (args, ctx, _) =>
            {
                string goal = args.GetProperty("goal").GetString()!;
                var steps = new List<PlanStep>();
                foreach (JsonElement s in args.GetProperty("steps").EnumerateArray())
                {
                    steps.Add(new PlanStep
                    {
                        Id = s.GetProperty("id").GetString()!,
                        Title = s.GetProperty("title").GetString()!,
                        Status = GetOptionalString(s, "status") ?? "pending",
                        Owner = GetOptionalString(s, "owner"),
                        Notes = GetOptionalString(s, "notes")
                    });
                }

                ctx.ActivePlan = new MigrationPlan { Goal = goal, Steps = steps };
                return Task.FromResult(ToolResult.Ok("Plan recorded.\n" + ctx.ActivePlan.FormatMarkdown(), ctx.ActivePlan));
            }),

        new DelegateTool(
            "update_plan_step",
            "Update the status and optional notes of an existing step in the pinned migration plan.",
            ToolRiskLevel.ReadOnly,
            true,
            """
            {
              "type": "object",
              "properties": {
                "step_id": { "type": "string", "minLength": 1 },
                "status": { "type": "string", "enum": ["pending", "in_progress", "done", "failed", "skipped"] },
                "notes": { "type": "string", "maxLength": 500 }
              },
              "required": ["step_id", "status"],
              "additionalProperties": false
            }
            """,
            (args, ctx, _) =>
            {
                if (ctx.ActivePlan is null)
                {
                    return Task.FromResult(ToolResult.Fail("NO_PLAN", "No active plan exists yet. Call record_plan first.", isRetryable: true));
                }
                string id = args.GetProperty("step_id").GetString()!;
                PlanStep? step = ctx.ActivePlan.Steps.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
                if (step is null)
                {
                    return Task.FromResult(ToolResult.Fail("STEP_NOT_FOUND", $"Plan step '{id}' not found.", isRetryable: true));
                }
                step.Status = args.GetProperty("status").GetString()!;
                string? notes = GetOptionalString(args, "notes");
                if (notes is not null) step.Notes = notes;
                ctx.ActivePlan.UpdatedAtUtc = DateTimeOffset.UtcNow;
                return Task.FromResult(ToolResult.Ok($"Updated step '{id}' -> {step.Status}."));
            }),

        new DelegateTool(
            "create_solution",
            "Create the .NET 8 solution, MVC web project, and (unless skip_tests) xUnit test project with project reference.",
            ToolRiskLevel.Mutating,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) => ToolResult.Ok(await ctx.Pipeline.CreateSolutionAndProjectsAsync(ctx.Request, ct))),

        new DelegateTool(
            "add_packages",
            "Add pinned EF Core 8, design/code-generation, Swashbuckle (unless skip_api), and InMemory/xUnit/Moq/FluentAssertions packages.",
            ToolRiskLevel.Mutating,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) => ToolResult.Ok(await ctx.Pipeline.AddPackagesAsync(ctx.Request, ct))),

        new DelegateTool(
            "scaffold_dbcontext",
            "Reverse-engineer the SQL Server database into Models/ and the DbContext using dotnet ef dbcontext scaffold (--no-onconfiguring).",
            ToolRiskLevel.Mutating,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) => ToolResult.Ok(await ctx.Pipeline.ScaffoldDbContextAsync(ctx.Request, ct))),

        new DelegateTool(
            "analyze_models",
            "Parse scaffolded Models/*.cs and the DbContext to identify keyed CRUD-ready entities, keyless entities (HasNoKey/[Keyless]), scalar properties, and navigation properties.",
            ToolRiskLevel.ReadOnly,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) =>
            {
                SchemaAnalysisReport report = await ctx.Pipeline.AnalyzeModelsAsync(ctx.Request, ct);
                ctx.ScopedModels = report.Entities.Select(e => e.Name).ToList();
                var summary = new
                {
                    report.TotalFiles,
                    keyedEntities = report.Entities.Select(e => new { e.Name, scalars = e.ScalarProperties.Count, navs = e.NavigationProperties.Count }),
                    keylessEntities = report.KeylessEntities.Select(e => e.Name),
                    report.Warnings
                };
                return ToolResult.Ok(
                    $"Analyzed {report.TotalFiles} file(s): {report.Entities.Count} keyed entity(ies), {report.KeylessEntities.Count} keyless/unkeyed.",
                    summary);
            }),

        new DelegateTool(
            "enrich_models",
            "Idempotently add [Display(Name = \"...\")] DataAnnotations to PascalCase scalar properties (emits *.Display.partial.cs for partial models so --force re-scaffolding preserves them).",
            ToolRiskLevel.Mutating,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) =>
            {
                EnrichmentReport report = await ctx.Pipeline.EnrichModelsAsync(ctx.Request, ct);
                return ToolResult.Ok($"Scanned {report.FilesScanned}, modified {report.FilesModified}, added {report.AttributesAdded} [Display] attribute(s).", report);
            }),

        new DelegateTool(
            "configure_program",
            "Idempotently configure Program.cs (AddDbContext with UseCompatibilityLevel and configuration-bound DefaultConnection, plus Swagger if enabled) and appsettings.json placeholder.",
            ToolRiskLevel.Mutating,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) => ToolResult.Ok(await ctx.Pipeline.ConfigureProgramAndSettingsAsync(ctx.Request, ct))),

        new DelegateTool(
            "scaffold_mvc_controller",
            "Scaffold an ASP.NET Core MVC controller and Razor CRUD views for a single keyed model.",
            ToolRiskLevel.Mutating,
            true,
            """{"type":"object","properties":{"model":{"type":"string","minLength":1,"maxLength":128,"pattern":"^[A-Za-z_][A-Za-z0-9_]*$"},"no_build":{"type":"boolean"}},"required":["model"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string model = args.GetProperty("model").GetString()!;
                bool noBuild = GetOptionalBool(args, "no_build") ?? false;
                ProcessResult res = await ctx.Pipeline.ScaffoldMvcControllerAsync(ctx.Request, model, ct, noBuild);
                return res.Success
                    ? ToolResult.Ok($"Scaffolded MVC controller and views for '{model}'.")
                    : ToolResult.Fail("SCAFFOLD_FAILED", $"MVC scaffold failed for '{model}' (exit {res.ExitCode}): {res.CombinedOutput}", isRetryable: false);
            }),

        new DelegateTool(
            "scaffold_api_controller",
            "Scaffold an ASP.NET Core REST API controller for a single keyed model under Controllers/Api.",
            ToolRiskLevel.Mutating,
            true,
            """{"type":"object","properties":{"model":{"type":"string","minLength":1,"maxLength":128,"pattern":"^[A-Za-z_][A-Za-z0-9_]*$"},"no_build":{"type":"boolean"}},"required":["model"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string model = args.GetProperty("model").GetString()!;
                bool noBuild = GetOptionalBool(args, "no_build") ?? false;
                ProcessResult res = await ctx.Pipeline.ScaffoldApiControllerAsync(ctx.Request, model, ct, noBuild);
                return res.Success
                    ? ToolResult.Ok($"Scaffolded API controller for '{model}'.")
                    : ToolResult.Fail("SCAFFOLD_FAILED", $"API scaffold failed for '{model}' (exit {res.ExitCode}): {res.CombinedOutput}", isRetryable: false);
            }),

        new DelegateTool(
            "scaffold_all_controllers",
            "Batch-scaffold MVC (and optionally API) controllers for the specified models or all keyed entities from analyze_models. Reports per-model failures instead of aborting on the first failure.",
            ToolRiskLevel.Mutating,
            true,
            """{"type":"object","properties":{"models":{"type":"array","items":{"type":"string","pattern":"^[A-Za-z_][A-Za-z0-9_]*$"}},"include_api":{"type":"boolean"}},"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                List<string> models = GetOptionalStringList(args, "models")
                    ?? (ctx.ScopedModels.Count > 0 ? [.. ctx.ScopedModels] : (await ctx.Pipeline.AnalyzeModelsAsync(ctx.Request, ct)).Entities.Select(e => e.Name).ToList());
                bool includeApi = GetOptionalBool(args, "include_api") ?? !ctx.Request.SkipApi;

                bool useNoBuild = false;
                if (!ctx.Request.DryRun && models.Count > 1)
                {
                    ProcessResult preBuild = await ctx.Pipeline.RunProjectBuildAsync(ctx.Request, ct);
                    if (!preBuild.Success)
                    {
                        return ToolResult.Fail("BUILD_FAILED", $"Pre-scaffold build failed (exit {preBuild.ExitCode}):\n{preBuild.CombinedOutput}", isRetryable: true);
                    }
                    useNoBuild = true;
                }

                var mvcOk = new List<string>();
                var apiOk = new List<string>();
                var failures = new List<object>();

                foreach (string model in models)
                {
                    ProcessResult mvc = await ctx.Pipeline.ScaffoldMvcControllerAsync(ctx.Request, model, ct, useNoBuild);
                    if (mvc.Success) mvcOk.Add(model);
                    else failures.Add(new { model, kind = "mvc", error = FirstLine(mvc.CombinedOutput) });

                    if (includeApi)
                    {
                        ProcessResult api = await ctx.Pipeline.ScaffoldApiControllerAsync(ctx.Request, model, ct, useNoBuild);
                        if (api.Success) apiOk.Add(model);
                        else failures.Add(new { model, kind = "api", error = FirstLine(api.CombinedOutput) });
                    }
                }

                return ToolResult.Ok(
                    $"Scaffolded MVC={mvcOk.Count}/{models.Count}" + (includeApi ? $", API={apiOk.Count}/{models.Count}" : string.Empty) + $", failures={failures.Count}.",
                    new { mvcSucceeded = mvcOk, apiSucceeded = apiOk, failures });
            }),

        new DelegateTool(
            "update_layout",
            "Update Views/Shared/_Layout.cshtml with responsive sidebar + mobile navigation links for the given models (or all keyed models).",
            ToolRiskLevel.Mutating,
            true,
            """{"type":"object","properties":{"models":{"type":"array","items":{"type":"string"}}},"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                IReadOnlyList<string> models = GetOptionalStringList(args, "models") ?? ctx.ScopedModels;
                return ToolResult.Ok(await ctx.Pipeline.UpdateLayoutAsync(ctx.Request, models, ct));
            }),

        new DelegateTool(
            "generate_controller_tests",
            "Generate compilable xUnit controller tests backed by EF Core InMemory (unique DB per test) for the given models.",
            ToolRiskLevel.Mutating,
            true,
            """{"type":"object","properties":{"models":{"type":"array","items":{"type":"string"}}},"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                IReadOnlyList<string> models = GetOptionalStringList(args, "models") ?? ctx.ScopedModels;
                return ToolResult.Ok(await ctx.Pipeline.GenerateControllerTestsAsync(ctx.Request, models, ct));
            }),

        new DelegateTool(
            "run_dotnet_build",
            "Compile the generated solution using 'dotnet build' and return full compiler diagnostics if it fails.",
            ToolRiskLevel.ReadOnly,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) =>
            {
                ProcessResult res = await ctx.Pipeline.RunBuildAsync(ctx.Request, ct);
                return res.Success
                    ? ToolResult.Ok($"Build succeeded in {res.Duration.TotalSeconds:F1}s.", new { exitCode = 0, durationMs = res.Duration.TotalMilliseconds })
                    : ToolResult.Fail("BUILD_FAILED", $"Build failed (exit {res.ExitCode}):\n{res.CombinedOutput}", isRetryable: true);
            }),

        new DelegateTool(
            "run_dotnet_test",
            "Run the generated solution's xUnit tests using 'dotnet test --no-build'.",
            ToolRiskLevel.ReadOnly,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) =>
            {
                ProcessResult res = await ctx.Pipeline.RunTestsAsync(ctx.Request, ct);
                return res.Success
                    ? ToolResult.Ok($"Tests passed in {res.Duration.TotalSeconds:F1}s.\n{res.StandardOutput}")
                    : ToolResult.Fail("TESTS_FAILED", $"Tests failed (exit {res.ExitCode}):\n{res.CombinedOutput}", isRetryable: true);
            }),

        new DelegateTool(
            "read_file",
            "Read a text file inside the output workspace (with optional 1-based start_line and end_line).",
            ToolRiskLevel.ReadOnly,
            true,
            """{"type":"object","properties":{"path":{"type":"string","minLength":1},"start_line":{"type":"integer","minimum":1},"end_line":{"type":"integer","minimum":1}},"required":["path"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string path = ctx.PathGuard.ResolveSafePath(args.GetProperty("path").GetString()!);
                if (!ctx.FileSystem.FileExists(path))
                {
                    return ToolResult.Fail("FILE_NOT_FOUND", $"File not found: '{args.GetProperty("path").GetString()}'.");
                }
                string[] lines = await ctx.FileSystem.ReadAllLinesAsync(path, ct);
                int start = Math.Clamp(GetOptionalInt(args, "start_line") ?? 1, 1, Math.Max(1, lines.Length));
                int end = Math.Clamp(GetOptionalInt(args, "end_line") ?? Math.Min(lines.Length, start + 249), start, Math.Max(start, lines.Length));
                var sb = new StringBuilder();
                for (int i = start - 1; i < end && i < lines.Length; i++)
                {
                    sb.AppendLine($"{i + 1}: {lines[i]}");
                }
                return ToolResult.Ok(sb.Length == 0 ? "(empty file)" : sb.ToString().TrimEnd(), new { totalLines = lines.Length, start, end });
            }),

        new DelegateTool(
            "search_files",
            "Search for a text or regex pattern across files inside the output workspace (skips bin/obj).",
            ToolRiskLevel.ReadOnly,
            true,
            """{"type":"object","properties":{"pattern":{"type":"string","minLength":1},"glob":{"type":"string"},"max_matches":{"type":"integer","minimum":1,"maximum":200}},"required":["pattern"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string pattern = args.GetProperty("pattern").GetString()!;
                string glob = GetOptionalString(args, "glob") ?? "*.cs";
                int maxMatches = GetOptionalInt(args, "max_matches") ?? 50;
                Regex regex = new(pattern, RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                if (!ctx.FileSystem.DirectoryExists(ctx.PathGuard.RootPath))
                {
                    return ToolResult.Ok("Workspace directory does not exist yet.");
                }

                var matches = new List<string>();
                foreach (string file in ctx.FileSystem.GetFiles(ctx.PathGuard.RootPath, glob, SearchOption.AllDirectories))
                {
                    string rel = ctx.PathGuard.GetRelativePath(file).Replace('\\', '/');
                    if (rel.Contains("/bin/", StringComparison.OrdinalIgnoreCase) || rel.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string[] lines = await ctx.FileSystem.ReadAllLinesAsync(file, ct);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (regex.IsMatch(lines[i]))
                        {
                            matches.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                            if (matches.Count >= maxMatches) break;
                        }
                    }
                    if (matches.Count >= maxMatches) break;
                }

                return ToolResult.Ok(matches.Count == 0 ? "No matches found." : string.Join('\n', matches));
            }),

        new DelegateTool(
            "patch_file",
            "Replace an exact unique substring inside a file within the output workspace.",
            ToolRiskLevel.Mutating,
            false,
            """{"type":"object","properties":{"path":{"type":"string","minLength":1},"target":{"type":"string","minLength":1},"replacement":{"type":"string"}},"required":["path","target","replacement"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string rawPath = args.GetProperty("path").GetString()!;
                string path = ctx.PathGuard.ResolveSafePath(rawPath);
                if (!ctx.FileSystem.FileExists(path))
                {
                    return ToolResult.Fail("FILE_NOT_FOUND", $"File not found: '{rawPath}'.");
                }
                string target = args.GetProperty("target").GetString()!;
                string replacement = args.GetProperty("replacement").GetString()!;
                string content = await ctx.FileSystem.ReadAllTextAsync(path, ct);
                int idx = content.IndexOf(target, StringComparison.Ordinal);
                if (idx < 0)
                {
                    return ToolResult.Fail("TARGET_NOT_FOUND", $"Exact target snippet was not found in '{rawPath}'. Read the file first to verify whitespace.", isRetryable: true);
                }
                if (content.IndexOf(target, idx + target.Length, StringComparison.Ordinal) >= 0)
                {
                    return ToolResult.Fail("TARGET_AMBIGUOUS", $"Target snippet appears multiple times in '{rawPath}'. Include more surrounding lines.", isRetryable: true);
                }
                if (ctx.DryRun)
                {
                    return ToolResult.Ok($"[dry-run] Would patch '{rawPath}'.");
                }
                string updated = content[..idx] + replacement + content[(idx + target.Length)..];
                await ctx.FileSystem.WriteAllTextAsync(path, updated, ct);
                return ToolResult.Ok($"Patched '{rawPath}' successfully.");
            }),

        new DelegateTool(
            "write_file",
            "Create or overwrite a text file strictly inside the output workspace.",
            ToolRiskLevel.Mutating,
            true,
            """{"type":"object","properties":{"path":{"type":"string","minLength":1},"content":{"type":"string"}},"required":["path","content"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string rawPath = args.GetProperty("path").GetString()!;
                string path = ctx.PathGuard.ResolveSafePath(rawPath);
                string content = args.GetProperty("content").GetString()!;
                if (ctx.DryRun)
                {
                    return ToolResult.Ok($"[dry-run] Would write {content.Length} chars to '{rawPath}'.");
                }
                await ctx.FileSystem.WriteAllTextAsync(path, content, ct);
                return ToolResult.Ok($"Wrote {content.Length} chars to '{rawPath}'.");
            }),

        new DelegateTool(
            "delete_file",
            "Delete a file strictly inside the output workspace.",
            ToolRiskLevel.Destructive,
            true,
            """{"type":"object","properties":{"path":{"type":"string","minLength":1}},"required":["path"],"additionalProperties":false}""",
            (args, ctx, _) =>
            {
                string rawPath = args.GetProperty("path").GetString()!;
                string path = ctx.PathGuard.ResolveSafePath(rawPath);
                if (ctx.DryRun)
                {
                    return Task.FromResult(ToolResult.Ok($"[dry-run] Would delete '{rawPath}'."));
                }
                ctx.FileSystem.DeleteFile(path);
                return Task.FromResult(ToolResult.Ok($"Deleted '{rawPath}'."));
            }),

        new DelegateTool(
            "search_memory",
            "Search long-term semantic memory for prior migration lessons, error fixes, and rules.",
            ToolRiskLevel.ReadOnly,
            true,
            """{"type":"object","properties":{"query":{"type":"string","minLength":1},"category":{"type":"string"},"top_k":{"type":"integer","minimum":1,"maximum":20}},"required":["query"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string query = args.GetProperty("query").GetString()!;
                string? cat = GetOptionalString(args, "category");
                int topK = GetOptionalInt(args, "top_k") ?? 5;
                IReadOnlyList<MemorySearchResult> results = await ctx.MemoryStore.SearchMemoriesAsync(query, ctx.Request.DatabaseName, cat, topK, ct);
                if (results.Count == 0)
                {
                    return ToolResult.Ok("No matching memories found.", Array.Empty<object>());
                }
                string formatted = string.Join('\n', results.Select(r => $"- ({r.Score:F2}) [{r.Entry.Category}/{r.Entry.Scope}] {r.Entry.Content}"));
                return ToolResult.Ok(formatted, results);
            }),

        new DelegateTool(
            "save_memory",
            "Persist a durable migration lesson, entity quirk, or compiler-error fix to long-term memory for future runs.",
            ToolRiskLevel.Mutating,
            true,
            """{"type":"object","properties":{"category":{"type":"string","enum":["lesson","rule","error_fix","entity_note"]},"content":{"type":"string","minLength":5,"maxLength":1000},"scope":{"type":"string","maxLength":100},"tags":{"type":"array","items":{"type":"string"}}},"required":["category","content"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string category = args.GetProperty("category").GetString()!;
                string content = args.GetProperty("content").GetString()!;
                string scope = GetOptionalString(args, "scope") ?? ctx.Request.DatabaseName;
                List<string>? tags = GetOptionalStringList(args, "tags");
                if (ctx.DryRun)
                {
                    return ToolResult.Ok($"[dry-run] Would save memory [{category}/{scope}]: {content}");
                }
                MemoryEntry entry = await ctx.MemoryStore.SaveMemoryAsync(category, content, scope, tags, 0.9, ct);
                return ToolResult.Ok($"Saved memory '{entry.Id}' [{entry.Category}/{entry.Scope}].", entry);
            }),

        new DelegateTool(
            "audit_database_schema",
            "Inspect the source SQL Server database (read-only) for poorly designed or legacy schema issues (keyless heap tables, composite keys, deprecated text/ntext/image/sql_variant types, spaces/reserved keywords in identifiers, cross-schema collisions, cascade delete cycles) and compute a 0-100 health score.",
            ToolRiskLevel.ReadOnly,
            true,
            EmptyObjectSchema,
            async (_, ctx, ct) =>
            {
                if (ctx.DryRun)
                {
                    return ToolResult.Ok(
                        $"[dry-run] Would introspect database '{ctx.Request.DatabaseName}' (read-only) and audit for legacy schema hazards.",
                        new { dryRun = true, database = ctx.Request.DatabaseName });
                }

                (DatabaseSchemaSnapshot snapshot, DatabaseAuditReport audit) = await ctx.Pipeline.AuditDatabaseAsync(ctx.Request, ct);
                ctx.LastSchemaSnapshot = snapshot;
                ctx.LastAuditReport = audit;
                return ToolResult.Ok(audit.Summary, audit);
            }),

        new DelegateTool(
            "plan_database_premigration",
            "Generate a non-destructive T-SQL pre-migration plan (DDL, safe data copy, and row-count verification scripts) to copy a poorly designed legacy database into a brand-new modernized database without altering the original. Writes reviewable scripts to PreMigrationPlan/ before asking for human approval.",
            ToolRiskLevel.ReadOnly,
            true,
            """{"type":"object","properties":{"target_database":{"type":"string","minLength":1,"maxLength":120,"pattern":"^[A-Za-z_][A-Za-z0-9_]*$","description":"Name of the brand-new staging database to create (must differ from source)."},"copy_data":{"type":"boolean","description":"Whether to generate safe INSERT...SELECT data-copy statements (default true)."}},"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                string? targetDb = GetOptionalString(args, "target_database");
                bool copyData = GetOptionalBool(args, "copy_data") ?? true;

                if (ctx.DryRun)
                {
                    string suggested = targetDb ?? LegacySchemaAuditor.SuggestModernizedDatabaseName(ctx.Request.DatabaseName);
                    return ToolResult.Ok(
                        $"[dry-run] Would build non-destructive pre-migration plan '{ctx.Request.DatabaseName}' -> '{suggested}' (copyData={copyData}).",
                        new { dryRun = true, sourceDatabase = ctx.Request.DatabaseName, targetDatabase = suggested, copyData });
                }

                DatabaseSchemaSnapshot snapshot;
                DatabaseAuditReport audit;
                if (ctx.LastSchemaSnapshot is not null && ctx.LastAuditReport is not null)
                {
                    snapshot = ctx.LastSchemaSnapshot;
                    audit = ctx.LastAuditReport;
                }
                else
                {
                    (snapshot, audit) = await ctx.Pipeline.AuditDatabaseAsync(ctx.Request, ct);
                    ctx.LastSchemaSnapshot = snapshot;
                    ctx.LastAuditReport = audit;
                }

                DatabasePreMigrationPlan plan = ctx.Pipeline.PlanPreMigration(snapshot, audit, targetDb, copyData);
                ctx.LastPreMigrationPlan = plan;
                string planDir = await ctx.Pipeline.WritePreMigrationArtifactsAsync(ctx.Request.OutputDirectory, audit, plan, ct);
                return ToolResult.Ok(
                    $"Prepared pre-migration plan '{plan.SourceDatabase}' -> '{plan.TargetDatabase}' ({plan.Tables.Count} table(s), health {plan.SourceHealthScore} -> {plan.ProjectedHealthScore}/100, copyData={plan.CopyData}). Reviewable SQL scripts written to '{planDir}'. Call execute_database_premigration to request human approval before executing.",
                    new
                    {
                        plan.SourceDatabase,
                        plan.TargetDatabase,
                        plan.CopyData,
                        plan.SourceHealthScore,
                        plan.ProjectedHealthScore,
                        tableCount = plan.Tables.Count,
                        plan.Warnings,
                        planDirectory = planDir
                    });
            }),

        new DelegateTool(
            "execute_database_premigration",
            "DESTRUCTIVE / APPROVAL-REQUIRED: Create the brand-new modernized staging database, apply modernized DDL, optionally copy data from the untouched legacy database, and switch code generation to target the new database. Always requires explicit human-in-the-loop approval.",
            ToolRiskLevel.Destructive,
            false,
            """{"type":"object","properties":{"approval_confirmed":{"type":"boolean","description":"Must be true to confirm the plan has been prepared for human approval."},"target_database":{"type":"string","minLength":1,"maxLength":120,"pattern":"^[A-Za-z_][A-Za-z0-9_]*$"},"copy_data":{"type":"boolean"}},"required":["approval_confirmed"],"additionalProperties":false}""",
            async (args, ctx, ct) =>
            {
                if (!args.GetProperty("approval_confirmed").GetBoolean())
                {
                    return ToolResult.Fail(
                        "APPROVAL_REQUIRED",
                        "execute_database_premigration requires approval_confirmed=true after generating a reviewable plan with plan_database_premigration.",
                        isRetryable: false);
                }

                string? targetDb = GetOptionalString(args, "target_database");
                bool copyData = GetOptionalBool(args, "copy_data") ?? ctx.LastPreMigrationPlan?.CopyData ?? true;

                if (ctx.DryRun)
                {
                    string suggested = targetDb ?? ctx.LastPreMigrationPlan?.TargetDatabase ?? LegacySchemaAuditor.SuggestModernizedDatabaseName(ctx.Request.DatabaseName);
                    return ToolResult.Ok(
                        $"[dry-run] Would execute approved pre-migration '{ctx.Request.DatabaseName}' -> '{suggested}' (copyData={copyData}) without modifying the source database.");
                }

                DatabasePreMigrationPlan plan;
                if (ctx.LastPreMigrationPlan is not null &&
                    (targetDb is null || ctx.LastPreMigrationPlan.TargetDatabase.Equals(targetDb, StringComparison.OrdinalIgnoreCase)) &&
                    ctx.LastPreMigrationPlan.CopyData == copyData)
                {
                    plan = ctx.LastPreMigrationPlan;
                }
                else
                {
                    (DatabaseSchemaSnapshot snapshot, DatabaseAuditReport audit) = ctx.LastSchemaSnapshot is not null && ctx.LastAuditReport is not null
                        ? (ctx.LastSchemaSnapshot, ctx.LastAuditReport)
                        : await ctx.Pipeline.AuditDatabaseAsync(ctx.Request, ct);
                    ctx.LastSchemaSnapshot = snapshot;
                    ctx.LastAuditReport = audit;
                    plan = ctx.Pipeline.PlanPreMigration(snapshot, audit, targetDb, copyData);
                    ctx.LastPreMigrationPlan = plan;
                    await ctx.Pipeline.WritePreMigrationArtifactsAsync(ctx.Request.OutputDirectory, audit, plan, ct);
                }

                (DatabasePreMigrationResult result, string effectiveConn) = await ctx.Pipeline.ExecutePreMigrationAsync(ctx.Request, plan, ct);
                ctx.LastPreMigrationResult = result;
                if (result.Executed)
                {
                    ctx.Request = ctx.Request with { ConnectionString = effectiveConn };
                }

                return ToolResult.Ok(result.Summary, result);
            }),

        new DelegateTool(
            "delegate_to_specialist",
            "Delegate a focused sub-task to a scoped specialist sub-agent (schema_analyst, code_scaffolder, build_repair, or test_auditor) with its own isolated context and child trace span.",
            ToolRiskLevel.ReadOnly,
            false,
            """
            {
              "type": "object",
              "properties": {
                "role": { "type": "string", "enum": ["schema_analyst", "code_scaffolder", "build_repair", "test_auditor"] },
                "task": { "type": "string", "minLength": 5, "maxLength": 2000 }
              },
              "required": ["role", "task"],
              "additionalProperties": false
            }
            """,
            async (args, ctx, ct) =>
            {
                if (ctx.DelegateAsync is null)
                {
                    return ToolResult.Fail("DELEGATION_UNAVAILABLE", "Delegation is not available in this execution context (e.g. standalone MCP tool call).");
                }
                if (ctx.DelegationDepth >= ctx.MaxDelegationDepth)
                {
                    return ToolResult.Fail("MAX_DELEGATION_DEPTH", $"Maximum delegation depth ({ctx.MaxDelegationDepth}) reached; complete the task directly.");
                }
                string role = args.GetProperty("role").GetString()!;
                string task = args.GetProperty("task").GetString()!;
                return await ctx.DelegateAsync(role, task, ct);
            })
    ];

    private static string? GetOptionalString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out JsonElement el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static int? GetOptionalInt(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out JsonElement el) && el.TryGetInt32(out int v) ? v : null;

    private static bool? GetOptionalBool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out JsonElement el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;

    private static List<string>? GetOptionalStringList(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out JsonElement el) || el.ValueKind != JsonValueKind.Array) return null;
        return el.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList();
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? text;
}
