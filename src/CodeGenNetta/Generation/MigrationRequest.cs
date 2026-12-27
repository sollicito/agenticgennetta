using CodeGenNetta.Security;

namespace CodeGenNetta.Generation;

public sealed record MigrationRequest
{
    public required string ConnectionString { get; init; }
    public required string SolutionName { get; init; }
    public required string OutputDirectory { get; init; }
    public int CompatibilityLevel { get; init; } = 120;
    public IReadOnlyList<string> Tables { get; init; } = [];
    public bool SkipApi { get; init; }
    public bool SkipTests { get; init; }
    public bool UseDataAnnotations { get; init; }
    public bool UseDatabaseNames { get; init; }
    public bool WriteDevConnectionString { get; init; }
    public bool DryRun { get; init; }
    public bool Force { get; init; }
    public string? ResumeRunId { get; init; }
    public int MaxParallelScaffolds { get; init; } = 1;
    public bool AuditSchema { get; init; }
    public bool PreMigrate { get; init; }
    public string? PreMigrateTargetDatabase { get; init; }
    public bool PreMigrateCopyData { get; init; } = true;
    public bool PreMigrationApproved { get; init; }

    public string ContextName => $"{SolutionName}Context";
    public string ProjectPath => Path.Combine(OutputDirectory, SolutionName);
    public string TestProjectName => $"{SolutionName}.Tests";
    public string TestProjectPath => Path.Combine(OutputDirectory, TestProjectName);
    public string ModelsPath => Path.Combine(ProjectPath, "Models");
    public string DatabaseName => InputValidator.ExtractDatabaseName(ConnectionString);

    public static MigrationRequest CreateValidated(
        string connectionString,
        string solutionName,
        string outputDirectory,
        int compatibilityLevel = 120,
        IEnumerable<string>? tables = null,
        bool skipApi = false,
        bool skipTests = false,
        bool writeDevConnectionString = false,
        bool dryRun = false,
        bool force = false,
        string? resumeRunId = null,
        int maxParallelScaffolds = 1,
        bool useDataAnnotations = false,
        bool useDatabaseNames = false,
        bool auditSchema = false,
        bool preMigrate = false,
        string? preMigrateTargetDatabase = null,
        bool preMigrateCopyData = true,
        bool preMigrationApproved = false)
    {
        string normalizedConn = InputValidator.NormalizeConnectionString(connectionString);
        InputValidator.ValidateSolutionName(solutionName);
        if (!string.IsNullOrWhiteSpace(preMigrateTargetDatabase))
        {
            InputValidator.ValidateDatabaseName(preMigrateTargetDatabase.Trim());
        }
        if (compatibilityLevel < 100 || compatibilityLevel > 200)
        {
            throw new ArgumentOutOfRangeException(nameof(compatibilityLevel), "Compatibility level must be between 100 and 200.");
        }

        List<string> tableList = (tables ?? []).ToList();
        foreach (string table in tableList)
        {
            InputValidator.ValidateTableName(table);
        }

        string fullDir = Path.GetFullPath(string.IsNullOrWhiteSpace(outputDirectory) ? "." : outputDirectory);

        return new MigrationRequest
        {
            ConnectionString = normalizedConn,
            SolutionName = solutionName,
            OutputDirectory = fullDir,
            CompatibilityLevel = compatibilityLevel,
            Tables = tableList,
            SkipApi = skipApi,
            SkipTests = skipTests,
            UseDataAnnotations = useDataAnnotations,
            UseDatabaseNames = useDatabaseNames,
            WriteDevConnectionString = writeDevConnectionString,
            DryRun = dryRun,
            Force = force,
            ResumeRunId = resumeRunId,
            MaxParallelScaffolds = Math.Clamp(maxParallelScaffolds, 1, 16),
            AuditSchema = auditSchema,
            PreMigrate = preMigrate,
            PreMigrateTargetDatabase = string.IsNullOrWhiteSpace(preMigrateTargetDatabase) ? null : preMigrateTargetDatabase.Trim(),
            PreMigrateCopyData = preMigrateCopyData,
            PreMigrationApproved = preMigrationApproved
        };
    }
}
