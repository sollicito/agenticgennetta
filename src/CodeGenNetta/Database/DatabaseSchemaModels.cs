namespace CodeGenNetta.Database;

public sealed record ColumnSchema(
    string Name,
    string DataType,
    int? MaxLength = null,
    int? Precision = null,
    int? Scale = null,
    bool IsNullable = true,
    bool IsIdentity = false,
    bool IsComputed = false,
    string? DefaultDefinition = null);

public sealed record ForeignKeySchema(
    string Name,
    string FromColumn,
    string ReferencedSchema,
    string ReferencedTable,
    string ReferencedColumn,
    string DeleteAction = "NO_ACTION");

public sealed record TableSchema(
    string Schema,
    string Name,
    bool IsView,
    IReadOnlyList<ColumnSchema> Columns,
    IReadOnlyList<string> PrimaryKeyColumns,
    IReadOnlyList<ForeignKeySchema> ForeignKeys,
    long ApproximateRowCount = 0)
{
    public string FullName => $"{Schema}.{Name}";
}

public sealed record DatabaseSchemaSnapshot(
    string DatabaseName,
    int CompatibilityLevel,
    IReadOnlyList<TableSchema> Tables);

public enum SchemaIssueSeverity
{
    Info,
    Warning,
    Blocking
}

public enum SchemaIssueKind
{
    NoPrimaryKey,
    CompositePrimaryKey,
    LegacyDataType,
    UnsupportedDataType,
    ProblematicTableName,
    ProblematicColumnName,
    CrossSchemaNameCollision,
    CascadeCycleRisk,
    MissingForeignKeyCandidate,
    WideTable,
    LowCompatibilityLevel
}

public sealed record SchemaIssue(
    SchemaIssueKind Kind,
    SchemaIssueSeverity Severity,
    string Schema,
    string Table,
    string? Column,
    string Description,
    string RecommendedFix);

public sealed record DatabaseAuditReport(
    string DatabaseName,
    int CompatibilityLevel,
    int TableCount,
    int ViewCount,
    int HealthScore,
    bool PreMigrationRecommended,
    IReadOnlyList<SchemaIssue> Issues,
    string Summary)
{
    public int BlockingCount => Issues.Count(i => i.Severity == SchemaIssueSeverity.Blocking);
    public int WarningCount => Issues.Count(i => i.Severity == SchemaIssueSeverity.Warning);
    public int InfoCount => Issues.Count(i => i.Severity == SchemaIssueSeverity.Info);
}

public sealed record ColumnMigrationMapping(
    string SourceColumn,
    string TargetColumn,
    string SourceType,
    string TargetType,
    bool IsNullable,
    bool WasRenamed,
    bool TypeModernized,
    bool IsIdentity,
    bool IsComputed);

public sealed record TableMigrationMapping(
    string SourceSchema,
    string SourceTable,
    string TargetSchema,
    string TargetTable,
    bool AddedSurrogateKey,
    string? SurrogateKeyColumn,
    bool ConvertedCompositeKeyToUnique,
    IReadOnlyList<string> NaturalKeyTargetColumns,
    IReadOnlyList<ColumnMigrationMapping> Columns);

public sealed record DatabasePreMigrationPlan(
    string SourceDatabase,
    string TargetDatabase,
    bool CopyData,
    int SourceHealthScore,
    int ProjectedHealthScore,
    IReadOnlyList<TableMigrationMapping> Tables,
    IReadOnlyList<string> Warnings,
    string DdlScript,
    string DataCopyScript,
    string VerificationScript);

public sealed record DatabasePreMigrationResult(
    bool Executed,
    bool DryRun,
    string SourceDatabase,
    string TargetDatabase,
    int TablesCreated,
    long RowsCopied,
    string? EffectiveConnectionStringRedacted,
    string Summary,
    IReadOnlyList<string> Warnings);
