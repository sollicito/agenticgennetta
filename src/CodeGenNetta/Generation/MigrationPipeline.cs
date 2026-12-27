using System.Diagnostics;
using System.Text;
using CodeGenNetta.Database;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using CodeGenNetta.Security;
using Microsoft.Extensions.Logging;

namespace CodeGenNetta.Generation;

public sealed record ToolCheckItem(string Name, bool Installed, string Detail);

public sealed record PrerequisiteReport(bool AllReady, IReadOnlyList<ToolCheckItem> Checks);

public sealed class MigrationPipeline
{
    public const string ConnectionPlaceholder = "Server=YOUR_SERVER,1433;Database=YOUR_DATABASE;User Id=YOUR_USER;Password=YOUR_PASSWORD;TrustServerCertificate=True;";

    private readonly IProcessRunner _processRunner;
    private readonly IFileSystem _fileSystem;
    private readonly IModelEnricher _modelEnricher;
    private readonly IModelAnalyzer _modelAnalyzer;
    private readonly IMemoryStore _memoryStore;
    private readonly ILogger<MigrationPipeline> _logger;
    private readonly int _maxRetries;
    private readonly ISqlDatabaseService _databaseService;

    public MigrationPipeline(
        IProcessRunner processRunner,
        IFileSystem fileSystem,
        IModelEnricher modelEnricher,
        IModelAnalyzer modelAnalyzer,
        IMemoryStore memoryStore,
        ILogger<MigrationPipeline> logger,
        int maxRetries = 2,
        ISqlDatabaseService? databaseService = null)
    {
        _processRunner = processRunner;
        _fileSystem = fileSystem;
        _modelEnricher = modelEnricher;
        _modelAnalyzer = modelAnalyzer;
        _memoryStore = memoryStore;
        _logger = logger;
        _maxRetries = Math.Max(0, maxRetries);
        _databaseService = databaseService ?? new SqlServerDatabaseService();
    }

    public async Task<(DatabaseSchemaSnapshot Snapshot, DatabaseAuditReport Audit)> AuditDatabaseAsync(
        MigrationRequest request,
        CancellationToken ct = default)
    {
        DatabaseSchemaSnapshot snapshot = await _databaseService.IntrospectSchemaAsync(request.ConnectionString, request.Tables, ct);
        DatabaseAuditReport audit = LegacySchemaAuditor.Audit(snapshot);
        return (snapshot, audit);
    }

    public DatabasePreMigrationPlan PlanPreMigration(
        DatabaseSchemaSnapshot snapshot,
        DatabaseAuditReport audit,
        string? targetDatabaseName = null,
        bool copyData = true) =>
        LegacySchemaAuditor.BuildPreMigrationPlan(snapshot, audit, targetDatabaseName, copyData);

    public async Task<string> WritePreMigrationArtifactsAsync(
        string outputDirectory,
        DatabaseAuditReport audit,
        DatabasePreMigrationPlan plan,
        CancellationToken ct = default)
    {
        string planDir = Path.Combine(outputDirectory, "PreMigrationPlan");
        _fileSystem.CreateDirectory(planDir);
        await _fileSystem.WriteAllTextAsync(Path.Combine(planDir, "01_create_schema.sql"), plan.DdlScript, ct);
        await _fileSystem.WriteAllTextAsync(Path.Combine(planDir, "02_copy_data.sql"), plan.DataCopyScript, ct);
        await _fileSystem.WriteAllTextAsync(Path.Combine(planDir, "03_verify_counts.sql"), plan.VerificationScript, ct);

        var md = new StringBuilder();
        md.AppendLine($"# Legacy Database Pre-Migration Plan: `{plan.SourceDatabase}` -> `{plan.TargetDatabase}`");
        md.AppendLine();
        md.AppendLine($"- **Source Database (untouched):** `{plan.SourceDatabase}` (Health: `{plan.SourceHealthScore}/100`)");
        md.AppendLine($"- **Target Staging Database (new):** `{plan.TargetDatabase}` (Projected Health: `{plan.ProjectedHealthScore}/100`)");
        md.AppendLine($"- **Copy Data:** `{plan.CopyData}`");
        md.AppendLine($"- **Tables Staged:** `{plan.Tables.Count}`");
        md.AppendLine();
        md.AppendLine("## Audit Summary");
        md.AppendLine(audit.Summary);
        md.AppendLine();
        if (audit.Issues.Count > 0)
        {
            md.AppendLine("| Severity | Kind | Object | Issue | Recommended Fix |");
            md.AppendLine("| --- | --- | --- | --- | --- |");
            foreach (SchemaIssue issue in audit.Issues)
            {
                string obj = string.IsNullOrEmpty(issue.Column) ? $"{issue.Schema}.{issue.Table}" : $"{issue.Schema}.{issue.Table}.{issue.Column}";
                md.AppendLine($"| {issue.Severity} | {issue.Kind} | `{obj}` | {issue.Description} | {issue.RecommendedFix} |");
            }
            md.AppendLine();
        }
        md.AppendLine("## Table Mappings");
        md.AppendLine("| Source | Target | Surrogate Key | Composite Key -> Unique |");
        md.AppendLine("| --- | --- | --- | --- |");
        foreach (TableMigrationMapping t in plan.Tables)
        {
            md.AppendLine($"| `{t.SourceSchema}.{t.SourceTable}` | `{t.TargetSchema}.{t.TargetTable}` | {(t.AddedSurrogateKey ? $"`{t.SurrogateKeyColumn}`" : "kept natural PK")} | {(t.ConvertedCompositeKeyToUnique ? "Yes" : "No")} |");
        }
        await _fileSystem.WriteAllTextAsync(Path.Combine(planDir, "migration-plan.md"), md.ToString(), ct);
        return planDir;
    }

    public Task<(DatabasePreMigrationResult Result, string EffectiveConnectionString)> ExecutePreMigrationAsync(
        MigrationRequest request,
        DatabasePreMigrationPlan plan,
        CancellationToken ct = default) =>
        _databaseService.ExecutePreMigrationAsync(request.ConnectionString, plan, request.DryRun, ct);

    public async Task<PrerequisiteReport> CheckPrerequisitesAsync(string workingDirectory, CancellationToken ct = default)
    {
        string dir = _fileSystem.DirectoryExists(workingDirectory) ? workingDirectory : Directory.GetCurrentDirectory();
        var checks = new List<ToolCheckItem>();

        ProcessResult sdk = await _processRunner.RunAsync("dotnet", ["--version"], dir, TimeSpan.FromSeconds(15), ct);
        checks.Add(new ToolCheckItem("dotnet", sdk.Success, sdk.Success ? sdk.StandardOutput.Trim() : sdk.StandardError));

        string? efVersion = await FindDotnetToolVersionAsync("dotnet-ef", dir, ct);
        if (efVersion is not null)
        {
            checks.Add(new ToolCheckItem("dotnet-ef", true, efVersion));
        }
        else
        {
            ProcessResult ef = await _processRunner.RunAsync("dotnet", ["ef", "--version"], dir, TimeSpan.FromSeconds(15), ct);
            checks.Add(new ToolCheckItem("dotnet-ef", ef.Success, ef.Success ? FirstNonEmptyLine(ef.StandardOutput) : "Not installed. Run 'dotnet tool restore' or 'dotnet tool install -g dotnet-ef --version 8.0.11'."));
        }

        // dotnet-aspnet-codegenerator does not support --version; inspect local/global tool lists first, then -h.
        string? codegenVersion = await FindDotnetToolVersionAsync("dotnet-aspnet-codegenerator", dir, ct);
        if (codegenVersion is not null)
        {
            checks.Add(new ToolCheckItem("dotnet-aspnet-codegenerator", true, codegenVersion));
        }
        else
        {
            ProcessResult codegen = await _processRunner.RunAsync("dotnet", ["aspnet-codegenerator", "-h"], dir, TimeSpan.FromSeconds(15), ct);
            checks.Add(new ToolCheckItem("dotnet-aspnet-codegenerator", codegen.Success, codegen.Success ? "installed" : "Not installed. Run 'dotnet tool restore' or 'dotnet tool install -g dotnet-aspnet-codegenerator --version 8.0.7'."));
        }

        return new PrerequisiteReport(checks.All(c => c.Installed), checks);
    }

    private async Task<string?> FindDotnetToolVersionAsync(string packageId, string workingDirectory, CancellationToken ct)
    {
        (string[] Args, string Scope)[] scopes =
        [
            (["tool", "list"], "local"),
            (["tool", "list", "-g"], "global")
        ];

        foreach ((string[] args, string scope) in scopes)
        {
            ProcessResult res = await _processRunner.RunAsync("dotnet", args, workingDirectory, TimeSpan.FromSeconds(15), ct);
            if (!res.Success) continue;

            foreach (string line in res.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && parts[0].Equals(packageId, StringComparison.OrdinalIgnoreCase))
                {
                    return $"{parts[1]} ({scope})";
                }
            }
        }

        return null;
    }

    public async Task<string> CreateSolutionAndProjectsAsync(MigrationRequest request, CancellationToken ct = default)
    {
        EnsureDirectoryReady(request);
        if (request.DryRun)
        {
            return $"[dry-run] Would create solution '{request.SolutionName}.sln', MVC project '{request.SolutionName}' (net8.0)" +
                   (request.SkipTests ? "." : $", and xUnit project '{request.TestProjectName}'.");
        }

        _fileSystem.CreateDirectory(request.OutputDirectory);

        await RunRequiredAsync("dotnet", ["new", "sln", "-n", request.SolutionName, "--force"], request.OutputDirectory, ct);
        await RunRequiredAsync("dotnet", ["new", "mvc", "-n", request.SolutionName, "-f", "net8.0", "--force"], request.OutputDirectory, ct);

        string slnFile = $"{request.SolutionName}.sln";
        await RunRequiredAsync("dotnet", ["sln", slnFile, "add", request.SolutionName], request.OutputDirectory, ct);

        if (!request.SkipTests)
        {
            await RunRequiredAsync("dotnet", ["new", "xunit", "-n", request.TestProjectName, "-f", "net8.0", "--force"], request.OutputDirectory, ct);
            await RunRequiredAsync("dotnet", ["sln", slnFile, "add", request.TestProjectName], request.OutputDirectory, ct);
            string relativeMainProj = Path.Combine("..", request.SolutionName, $"{request.SolutionName}.csproj");
            await RunRequiredAsync("dotnet", ["add", $"{request.TestProjectName}.csproj", "reference", relativeMainProj], request.TestProjectPath, ct);
        }

        return $"Created solution '{slnFile}' and projects under '{request.OutputDirectory}'.";
    }

    public async Task<string> AddPackagesAsync(MigrationRequest request, CancellationToken ct = default)
    {
        var mainPackages = new List<(string Name, string Version)>
        {
            ("Microsoft.EntityFrameworkCore.SqlServer", "8.0.11"),
            ("Microsoft.EntityFrameworkCore.Tools", "8.0.11"),
            ("Microsoft.EntityFrameworkCore.Design", "8.0.11"),
            ("Microsoft.VisualStudio.Web.CodeGeneration.Design", "8.0.7")
        };
        if (!request.SkipApi)
        {
            mainPackages.Add(("Swashbuckle.AspNetCore", "6.9.0"));
        }

        var testPackages = new List<(string Name, string Version)>
        {
            ("Microsoft.EntityFrameworkCore.InMemory", "8.0.11"),
            ("Moq", "4.20.72"),
            ("FluentAssertions", "6.12.2"),
            ("Microsoft.AspNetCore.Mvc.Testing", "8.0.11")
        };

        if (request.DryRun)
        {
            return $"[dry-run] Would add {mainPackages.Count} packages to {request.SolutionName}" +
                   (request.SkipTests ? "." : $" and {testPackages.Count} packages to {request.TestProjectName} (including EF Core InMemory).");
        }

        foreach ((string pkg, string ver) in mainPackages)
        {
            await RunRequiredAsync("dotnet", ["add", "package", pkg, "--version", ver, "--no-restore"], request.ProjectPath, ct);
        }
        await RunRequiredWithRetryAsync("dotnet", ["restore", "--nologo"], request.ProjectPath, ct);

        if (!request.SkipTests)
        {
            foreach ((string pkg, string ver) in testPackages)
            {
                await RunRequiredAsync("dotnet", ["add", "package", pkg, "--version", ver, "--no-restore"], request.TestProjectPath, ct);
            }
            await RunRequiredWithRetryAsync("dotnet", ["restore", "--nologo"], request.TestProjectPath, ct);
        }

        return $"Added {mainPackages.Count} main packages" + (request.SkipTests ? "." : $" and {testPackages.Count} test packages.");
    }

    public async Task<string> ScaffoldDbContextAsync(MigrationRequest request, CancellationToken ct = default)
    {
        var args = new List<string>
        {
            "ef", "dbcontext", "scaffold",
            request.ConnectionString,
            "Microsoft.EntityFrameworkCore.SqlServer",
            "--output-dir", "Models",
            "--context", request.ContextName,
            "--force",
            "--no-onconfiguring"
        };

        if (request.UseDataAnnotations)
        {
            args.Add("--data-annotations");
        }

        if (request.UseDatabaseNames)
        {
            args.Add("--use-database-names");
        }

        foreach (string table in request.Tables)
        {
            args.Add("--table");
            args.Add(table);
        }

        if (request.DryRun)
        {
            return $"[dry-run] Would execute: {SecretRedactor.RedactArguments("dotnet", args)}";
        }

        await RunRequiredWithRetryAsync("dotnet", args, request.ProjectPath, ct);
        return $"Scaffolded DbContext '{request.ContextName}' into '{request.ModelsPath}'.";
    }

    public async Task<EnrichmentReport> EnrichModelsAsync(MigrationRequest request, CancellationToken ct = default)
    {
        if (request.DryRun)
        {
            return new EnrichmentReport(0, 0, 0);
        }
        return await _modelEnricher.EnrichModelsAsync(request.ModelsPath, request.ContextName, ct);
    }

    public Task<SchemaAnalysisReport> AnalyzeModelsAsync(MigrationRequest request, CancellationToken ct = default) =>
        _modelAnalyzer.AnalyzeAsync(request.ModelsPath, request.ContextName, ct);

    public async Task<string> ConfigureProgramAndSettingsAsync(MigrationRequest request, CancellationToken ct = default)
    {
        if (request.DryRun)
        {
            return $"[dry-run] Would configure Program.cs with UseCompatibilityLevel({request.CompatibilityLevel}), appsettings.json placeholder, and Swagger={!request.SkipApi}.";
        }

        string programPath = Path.Combine(request.ProjectPath, "Program.cs");
        if (_fileSystem.FileExists(programPath))
        {
            string existing = await _fileSystem.ReadAllTextAsync(programPath, ct);
            string patched = Templates.PatchProgramCs(existing, request.SolutionName, request.ContextName, request.CompatibilityLevel, !request.SkipApi);
            await _fileSystem.WriteAllTextAsync(programPath, patched, ct);
        }

        // Always keep appsettings.json free of real credentials
        string appSettingsPath = Path.Combine(request.ProjectPath, "appsettings.json");
        string? existingSettings = _fileSystem.FileExists(appSettingsPath) ? await _fileSystem.ReadAllTextAsync(appSettingsPath, ct) : null;
        string updatedSettings = Templates.MergeConnectionStringIntoJson(existingSettings, ConnectionPlaceholder);
        await _fileSystem.WriteAllTextAsync(appSettingsPath, updatedSettings, ct);

        if (request.WriteDevConnectionString)
        {
            string devSettingsPath = Path.Combine(request.ProjectPath, "appsettings.Development.json");
            string? existingDev = _fileSystem.FileExists(devSettingsPath) ? await _fileSystem.ReadAllTextAsync(devSettingsPath, ct) : null;
            string updatedDev = Templates.MergeConnectionStringIntoJson(existingDev, request.ConnectionString);
            await _fileSystem.WriteAllTextAsync(devSettingsPath, updatedDev, ct);
        }

        string gitIgnorePath = Path.Combine(request.OutputDirectory, ".gitignore");
        if (!_fileSystem.FileExists(gitIgnorePath))
        {
            await _fileSystem.WriteAllTextAsync(gitIgnorePath, Templates.BuildGeneratedGitIgnore(), ct);
        }

        string readmePath = Path.Combine(request.OutputDirectory, "README.md");
        if (!_fileSystem.FileExists(readmePath))
        {
            string readme = Templates.BuildGeneratedReadme(
                request.SolutionName,
                request.ContextName,
                request.CompatibilityLevel,
                !request.SkipApi,
                !request.SkipTests,
                request.UseDataAnnotations,
                request.UseDatabaseNames,
                request.Tables,
                ConnectionPlaceholder,
                request.WriteDevConnectionString);
            await _fileSystem.WriteAllTextAsync(readmePath, readme, ct);
        }

        return request.WriteDevConnectionString
            ? "Updated Program.cs, wrote placeholder to appsettings.json, wrote active connection string to appsettings.Development.json, and added .gitignore."
            : "Updated Program.cs, wrote placeholder to appsettings.json, and added .gitignore (set ConnectionStrings__DefaultConnection or user-secrets before running).";
    }

    public async Task<ProcessResult> ScaffoldMvcControllerAsync(MigrationRequest request, string modelName, CancellationToken ct = default, bool noBuild = false)
    {
        InputValidator.ValidateModelName(modelName);
        var args = new List<string> { "aspnet-codegenerator" };
        if (noBuild) args.Add("--no-build");
        args.AddRange([
            "controller",
            "-name", $"{modelName}Controller",
            "-m", modelName,
            "-dc", request.ContextName,
            "--relativeFolderPath", "Controllers",
            "--useDefaultLayout",
            "--referenceScriptLibraries",
            "-f"
        ]);

        if (request.DryRun)
        {
            return new ProcessResult(0, $"[dry-run] Would scaffold MVC controller for {modelName}", string.Empty, TimeSpan.Zero, false, SecretRedactor.RedactArguments("dotnet", args));
        }

        return await _processRunner.RunAsync("dotnet", args, request.ProjectPath, ct: ct);
    }

    public async Task<ProcessResult> ScaffoldApiControllerAsync(MigrationRequest request, string modelName, CancellationToken ct = default, bool noBuild = false)
    {
        InputValidator.ValidateModelName(modelName);
        var args = new List<string> { "aspnet-codegenerator" };
        if (noBuild) args.Add("--no-build");
        args.AddRange([
            "controller",
            "-name", $"{modelName}ApiController",
            "-api", "-async",
            "-m", modelName,
            "-dc", request.ContextName,
            "--relativeFolderPath", "Controllers/Api",
            "-f"
        ]);

        if (request.DryRun)
        {
            return new ProcessResult(0, $"[dry-run] Would scaffold API controller for {modelName}", string.Empty, TimeSpan.Zero, false, SecretRedactor.RedactArguments("dotnet", args));
        }

        return await _processRunner.RunAsync("dotnet", args, request.ProjectPath, ct: ct);
    }

    public async Task<string> UpdateLayoutAsync(MigrationRequest request, IReadOnlyList<string> models, CancellationToken ct = default)
    {
        if (request.DryRun)
        {
            return $"[dry-run] Would update _Layout.cshtml with {models.Count} entity navigation links.";
        }

        string layoutPath = Path.Combine(request.ProjectPath, "Views", "Shared", "_Layout.cshtml");
        string html = Templates.BuildLayoutHtml(request.SolutionName, models, DateTime.UtcNow.Year, !request.SkipApi);
        await _fileSystem.WriteAllTextAsync(layoutPath, html, ct);
        return $"Updated '{layoutPath}' with {models.Count} entity links.";
    }

    public async Task<string> GenerateControllerTestsAsync(MigrationRequest request, IReadOnlyList<string> models, CancellationToken ct = default)
    {
        if (request.SkipTests)
        {
            return "Skipped controller test generation (--skip-tests).";
        }
        if (request.DryRun)
        {
            return $"[dry-run] Would generate {models.Count} InMemory controller test files in {request.TestProjectName}.";
        }

        string defaultUnitTest = Path.Combine(request.TestProjectPath, "UnitTest1.cs");
        _fileSystem.DeleteFile(defaultUnitTest);

        foreach (string model in models)
        {
            InputValidator.ValidateModelName(model);
            string code = Templates.BuildControllerTest(request.SolutionName, request.ContextName, model);
            await _fileSystem.WriteAllTextAsync(Path.Combine(request.TestProjectPath, $"{model}ControllerTests.cs"), code, ct);
        }

        return $"Generated {models.Count} controller test file(s) using EF Core InMemory.";
    }

    public async Task<ProcessResult> RunBuildAsync(MigrationRequest request, CancellationToken ct = default)
    {
        string[] args = ["build", $"{request.SolutionName}.sln", "--nologo", "--disable-build-servers", "-p:UseSharedCompilation=false"];
        if (request.DryRun)
        {
            return new ProcessResult(0, "[dry-run] Would run dotnet build", string.Empty, TimeSpan.Zero, false, "dotnet build");
        }
        return await _processRunner.RunAsync("dotnet", args, request.OutputDirectory, ct: ct);
    }

    public Task<ProcessResult> RunProjectBuildAsync(MigrationRequest request, CancellationToken ct = default) =>
        _processRunner.RunAsync(
            "dotnet",
            ["build", $"{request.SolutionName}.csproj", "--nologo", "--disable-build-servers", "-p:UseSharedCompilation=false"],
            request.ProjectPath,
            ct: ct);

    public async Task<ProcessResult> RunTestsAsync(MigrationRequest request, CancellationToken ct = default)
    {
        string[] args = ["test", $"{request.SolutionName}.sln", "--no-build", "--nologo"];
        if (request.DryRun)
        {
            return new ProcessResult(0, "[dry-run] Would run dotnet test", string.Empty, TimeSpan.Zero, false, "dotnet test");
        }
        return await _processRunner.RunAsync("dotnet", args, request.OutputDirectory, ct: ct);
    }

    public async Task<RunReport> ExecuteAsync(
        MigrationRequest request,
        string runId,
        string? traceFile = null,
        CancellationToken ct = default,
        Action<string, string, string>? onProgress = null)
    {
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        var steps = new List<StepOutcome>();
        var warnings = new List<string>();
        var errors = new List<string>();

        using Activity? rootSpan = Telemetry.ActivitySource.StartActivity("pipeline.migrate");
        rootSpan?.SetTag("agent.run_id", runId);
        rootSpan?.SetBaggage("agent.run_id", runId);
        rootSpan?.SetTag("migration.solution", request.SolutionName);
        rootSpan?.SetTag("migration.database", request.DatabaseName);
        rootSpan?.SetTag("migration.dry_run", request.DryRun);

        RunCheckpoint checkpoint = (request.ResumeRunId is not null
            ? await _memoryStore.LoadCheckpointAsync(request.ResumeRunId, ct)
            : null) ?? new RunCheckpoint
            {
                RunId = runId,
                Mode = "migrate",
                SolutionName = request.SolutionName,
                OutputDirectory = request.OutputDirectory,
                Database = request.DatabaseName
            };

        _logger.LogInformation(
            "Starting deterministic migration {RunId} for database {Database} -> {SolutionName} (dryRun={DryRun})",
            runId, request.DatabaseName, request.SolutionName, request.DryRun);

        async Task RunStepAsync(string name, Func<Task<string>> action)
        {
            if (checkpoint.CompletedSteps.Contains(name))
            {
                _logger.LogInformation("Skipping already-completed step {Step} (resumed)", name);
                steps.Add(new StepOutcome(name, "skipped", 0, "Resumed from checkpoint"));
                onProgress?.Invoke(name, "skipped", "Resumed from checkpoint");
                return;
            }

            onProgress?.Invoke(name, "running", $"Starting {name}...");
            using Activity? span = Telemetry.ActivitySource.StartActivity($"pipeline.step.{name}");
            span?.SetTag("agent.run_id", runId);
            var sw = Stopwatch.StartNew();
            try
            {
                string detail = await action();
                sw.Stop();
                steps.Add(new StepOutcome(name, "ok", Math.Round(sw.Elapsed.TotalMilliseconds, 2), detail));
                if (!request.DryRun)
                {
                    checkpoint.CompletedSteps.Add(name);
                    await _memoryStore.SaveCheckpointAsync(checkpoint, ct);
                }
                onProgress?.Invoke(name, "ok", $"{detail} ({sw.Elapsed.TotalMilliseconds:F0} ms)");
                _logger.LogInformation("Completed step {Step} in {DurationMs:F1}ms: {Detail}", name, sw.Elapsed.TotalMilliseconds, detail);
            }
            catch (Exception ex)
            {
                sw.Stop();
                string msg = SecretRedactor.Redact(ex.Message);
                span?.SetStatus(ActivityStatusCode.Error, msg);
                steps.Add(new StepOutcome(name, "failed", Math.Round(sw.Elapsed.TotalMilliseconds, 2), msg));
                errors.Add($"{name}: {msg}");
                onProgress?.Invoke(name, "failed", msg);
                throw;
            }
        }

        IReadOnlyList<string> scaffoldableModels = [];
        MigrationRequest effectiveRequest = request;
        DatabaseAuditReport? databaseAudit = null;
        DatabasePreMigrationResult? preMigrationResult = null;
        string status = "succeeded";
        try
        {
            if (request.PreMigrate)
            {
                if (!request.DryRun && !request.PreMigrationApproved)
                {
                    await RunStepAsync("premigrate_approval", () =>
                        Task.FromException<string>(new InvalidOperationException(
                            "Database pre-migration requires explicit human approval before creating a new staging database. Review the schema audit and SQL plan, then pass --approve-premigration (CLI) or click Approve in the web dashboard.")));
                }

                DatabaseSchemaSnapshot? snapshot = null;
                DatabasePreMigrationPlan? prePlan = null;

                await RunStepAsync("audit_database_schema", async () =>
                {
                    if (request.DryRun)
                    {
                        return "[dry-run] Would introspect source database schema for legacy design issues before pre-migration.";
                    }
                    (snapshot, databaseAudit) = await AuditDatabaseAsync(request, ct);
                    return databaseAudit.Summary;
                });

                await RunStepAsync("premigrate_database", async () =>
                {
                    if (request.DryRun)
                    {
                        string dryTarget = request.PreMigrateTargetDatabase ?? LegacySchemaAuditor.SuggestModernizedDatabaseName(request.DatabaseName);
                        return $"[dry-run] Would create modernized staging database '{dryTarget}' (copyData={request.PreMigrateCopyData}) after human approval and scaffold from it.";
                    }
                    prePlan = PlanPreMigration(snapshot!, databaseAudit!, request.PreMigrateTargetDatabase, request.PreMigrateCopyData);
                    await WritePreMigrationArtifactsAsync(request.OutputDirectory, databaseAudit!, prePlan, ct);
                    (preMigrationResult, string newConn) = await ExecutePreMigrationAsync(request, prePlan, ct);
                    effectiveRequest = request with { ConnectionString = newConn };
                    warnings.AddRange(preMigrationResult.Warnings);
                    return preMigrationResult.Summary;
                });
            }
            else if (request.AuditSchema)
            {
                await RunStepAsync("audit_database_schema", async () =>
                {
                    if (request.DryRun)
                    {
                        return "[dry-run] Would audit source database schema for legacy design issues.";
                    }
                    (_, databaseAudit) = await AuditDatabaseAsync(request, ct);
                    if (databaseAudit.PreMigrationRecommended)
                    {
                        warnings.Add($"Schema audit scored {databaseAudit.HealthScore}/100 ({databaseAudit.BlockingCount} blocking issue(s)); pre-migrating to a new modernized database is recommended.");
                    }
                    return databaseAudit.Summary;
                });
            }

            await RunStepAsync("create_solution", () => CreateSolutionAndProjectsAsync(effectiveRequest, ct));
            await RunStepAsync("add_packages", () => AddPackagesAsync(effectiveRequest, ct));
            await RunStepAsync("scaffold_dbcontext", () => ScaffoldDbContextAsync(effectiveRequest, ct));

            await RunStepAsync("analyze_models", async () =>
            {
                if (effectiveRequest.DryRun)
                {
                    return "[dry-run] Skipped schema analysis (no database was queried or scaffolded).";
                }

                SchemaAnalysisReport analysis = await AnalyzeModelsAsync(effectiveRequest, ct);
                scaffoldableModels = analysis.Entities.Select(e => e.Name).ToList();
                warnings.AddRange(analysis.Warnings);
                if (analysis.SchemaRisks is { Count: > 0 })
                {
                    warnings.AddRange(analysis.SchemaRisks);
                }
                return $"Found {analysis.Entities.Count} keyed entity model(s) and {analysis.KeylessEntities.Count} keyless/unkeyed entity model(s).";
            });

            if (scaffoldableModels.Count == 0 && !effectiveRequest.DryRun && checkpoint.CompletedSteps.Contains("analyze_models"))
            {
                SchemaAnalysisReport reloaded = await AnalyzeModelsAsync(effectiveRequest, ct);
                scaffoldableModels = reloaded.Entities.Select(e => e.Name).ToList();
            }

            await RunStepAsync("enrich_models", async () =>
            {
                EnrichmentReport enrich = await EnrichModelsAsync(effectiveRequest, ct);
                return $"Scanned {enrich.FilesScanned} model(s), modified {enrich.FilesModified}, added {enrich.AttributesAdded} [Display] attribute(s).";
            });

            await RunStepAsync("configure_program", () => ConfigureProgramAndSettingsAsync(effectiveRequest, ct));

            bool useNoBuildScaffold = !effectiveRequest.DryRun && scaffoldableModels.Count > 0;
            if (scaffoldableModels.Count > 0)
            {
                await RunStepAsync("build_before_scaffold", async () =>
                {
                    if (effectiveRequest.DryRun)
                    {
                        return "[dry-run] Would build project once before controller scaffolding (--no-build).";
                    }

                    ProcessResult preBuild = await RunProjectBuildAsync(effectiveRequest, ct);
                    if (!preBuild.Success)
                    {
                        throw new InvalidOperationException($"Project failed to build before scaffolding (exit {preBuild.ExitCode}): {preBuild.CombinedOutput}");
                    }
                    return "Built project once (scaffolding controllers with --no-build).";
                });
            }

            await RunStepAsync("scaffold_mvc_controllers", async () =>
                await ScaffoldControllersBatchAsync(effectiveRequest, scaffoldableModels, isApi: false, useNoBuildScaffold, warnings, onProgress, ct));

            if (!effectiveRequest.SkipApi)
            {
                await RunStepAsync("scaffold_api_controllers", async () =>
                    await ScaffoldControllersBatchAsync(effectiveRequest, scaffoldableModels, isApi: true, useNoBuildScaffold, warnings, onProgress, ct));
            }

            await RunStepAsync("update_layout", () => UpdateLayoutAsync(effectiveRequest, scaffoldableModels, ct));

            if (!effectiveRequest.SkipTests)
            {
                await RunStepAsync("generate_tests", () => GenerateControllerTestsAsync(effectiveRequest, scaffoldableModels, ct));
            }

            await RunStepAsync("verify_build", async () =>
            {
                ProcessResult build = await RunBuildAsync(effectiveRequest, ct);
                if (!build.Success)
                {
                    throw new InvalidOperationException($"Generated solution failed to build (exit {build.ExitCode}): {build.CombinedOutput}");
                }
                return "Generated solution built cleanly.";
            });

            if (!effectiveRequest.SkipTests)
            {
                await RunStepAsync("verify_tests", async () =>
                {
                    ProcessResult test = await RunTestsAsync(effectiveRequest, ct);
                    if (!test.Success)
                    {
                        warnings.Add($"Generated tests reported failures (exit {test.ExitCode}). Inspect output and run 'agent' mode to repair.");
                        return $"Tests exited with code {test.ExitCode}.";
                    }
                    return "Generated tests passed.";
                });
            }
        }
        catch (Exception ex)
        {
            status = "failed";
            if (errors.Count == 0)
            {
                errors.Add(SecretRedactor.Redact(ex.Message));
            }
            rootSpan?.SetStatus(ActivityStatusCode.Error, errors.LastOrDefault());
        }

        if (status == "succeeded" && warnings.Count > 0)
        {
            status = "succeeded_with_warnings";
        }

        var report = new RunReport
        {
            RunId = runId,
            Mode = "migrate",
            Database = effectiveRequest.DatabaseName,
            OutputName = effectiveRequest.SolutionName,
            OutputDirectory = effectiveRequest.OutputDirectory,
            Status = status,
            StopReason = status == "failed" ? "step_failed" : "completed",
            Summary = status == "failed"
                ? $"Migration failed with {errors.Count} error(s)."
                : $"Migration finished ({scaffoldableModels.Count} entity model(s), {warnings.Count} warning(s)).",
            StartedAtUtc = startedAt,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            TraceFile = traceFile,
            DatabaseAudit = databaseAudit,
            PreMigration = preMigrationResult,
            Steps = steps,
            Warnings = warnings,
            Errors = errors
        };

        await _memoryStore.SaveReportAsync(report, ct);
        return report;
    }

    private async Task<string> ScaffoldControllersBatchAsync(
        MigrationRequest request,
        IReadOnlyList<string> models,
        bool isApi,
        bool noBuild,
        List<string> warnings,
        Action<string, string, string>? onProgress,
        CancellationToken ct)
    {
        if (models.Count == 0)
        {
            return "No keyed entities to scaffold.";
        }

        string stepName = isApi ? "scaffold_api_controllers" : "scaffold_mvc_controllers";
        int succeeded = 0;
        int failed = 0;
        using var sem = new SemaphoreSlim(request.MaxParallelScaffolds);
        var sync = new object();

        IEnumerable<Task> tasks = models.Select(async model =>
        {
            await sem.WaitAsync(ct);
            try
            {
                ProcessResult res = isApi
                    ? await ScaffoldApiControllerAsync(request, model, ct, noBuild)
                    : await ScaffoldMvcControllerAsync(request, model, ct, noBuild);
                int done;
                string? warnMsg = null;
                lock (sync)
                {
                    if (res.Success) succeeded++;
                    else
                    {
                        failed++;
                        warnMsg = $"Failed to scaffold {(isApi ? "API" : "MVC")} controller for '{model}': {FirstNonEmptyLine(res.CombinedOutput)}";
                        warnings.Add(warnMsg);
                    }
                    done = succeeded + failed;
                }
                onProgress?.Invoke(
                    stepName,
                    res.Success ? "progress" : "warning",
                    res.Success
                        ? $"{done}/{models.Count} — {model} ({res.Duration.TotalSeconds:F1}s)"
                        : $"{done}/{models.Count} — {model} skipped ({FirstNonEmptyLine(res.CombinedOutput)})");
            }
            finally
            {
                sem.Release();
            }
        });

        await Task.WhenAll(tasks);
        return $"Scaffolded {succeeded}/{models.Count} {(isApi ? "API" : "MVC")} controller(s)" + (failed > 0 ? $" ({failed} warning(s))." : ".");
    }

    private void EnsureDirectoryReady(MigrationRequest request)
    {
        if (_fileSystem.DirectoryExists(request.OutputDirectory) &&
            !_fileSystem.IsDirectoryEmpty(request.OutputDirectory) &&
            !request.Force &&
            string.IsNullOrEmpty(request.ResumeRunId))
        {
            throw new InvalidOperationException(
                $"Output directory '{request.OutputDirectory}' is not empty. Pass --force to overwrite or --resume <runId> to continue.");
        }
    }

    private async Task RunRequiredAsync(string command, IReadOnlyList<string> args, string workingDir, CancellationToken ct)
    {
        ProcessResult result = await _processRunner.RunAsync(command, args, workingDir, ct: ct);
        if (!result.Success)
        {
            throw new InvalidOperationException($"Command failed ({result.ExitCode}): {result.RedactedCommand}\n{result.CombinedOutput}");
        }
    }

    private async Task RunRequiredWithRetryAsync(string command, IReadOnlyList<string> args, string workingDir, CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 0; attempt <= _maxRetries; attempt++)
        {
            try
            {
                await RunRequiredAsync(command, args, workingDir, ct);
                return;
            }
            catch (Exception ex) when (attempt < _maxRetries && !ct.IsCancellationRequested && IsTransient(ex.Message))
            {
                last = ex;
                TimeSpan delay = TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt));
                _logger.LogWarning("Transient failure on attempt {Attempt}/{Max}; retrying in {DelayMs}ms: {Error}",
                    attempt + 1, _maxRetries + 1, delay.TotalMilliseconds, FirstNonEmptyLine(ex.Message));
                await Task.Delay(delay, ct);
            }
        }
        throw last!;
    }

    private static bool IsTransient(string message) =>
        message.Contains("NU1301", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("Unable to load the service index", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("429", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("503", StringComparison.OrdinalIgnoreCase) ||
        message.Contains("temporarily unavailable", StringComparison.OrdinalIgnoreCase);

    private static string FirstNonEmptyLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? text;
}
