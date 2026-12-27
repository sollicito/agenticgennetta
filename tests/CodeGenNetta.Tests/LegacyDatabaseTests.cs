using CodeGenNetta.Configuration;
using CodeGenNetta.Database;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using CodeGenNetta.Security;
using CodeGenNetta.Tools;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace CodeGenNetta.Tests;

public sealed class LegacyDatabaseTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_legacydb_{Guid.NewGuid():N}");

    public LegacyDatabaseTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    private sealed class StubSqlService(DatabaseSchemaSnapshot snapshot) : ISqlDatabaseService
    {
        public int IntrospectCalls { get; private set; }
        public int ExecuteCalls { get; private set; }

        public Task<DatabaseSchemaSnapshot> IntrospectSchemaAsync(string connectionString, IReadOnlyList<string>? tableFilter = null, CancellationToken ct = default)
        {
            IntrospectCalls++;
            return Task.FromResult(snapshot);
        }

        public Task<(DatabasePreMigrationResult Result, string EffectiveConnectionString)> ExecutePreMigrationAsync(
            string sourceConnectionString, DatabasePreMigrationPlan plan, bool dryRun, CancellationToken ct = default)
        {
            ExecuteCalls++;
            string targetConn = BuildTargetConnectionString(sourceConnectionString, plan.TargetDatabase);
            var res = new DatabasePreMigrationResult(
                Executed: !dryRun,
                DryRun: dryRun,
                SourceDatabase: plan.SourceDatabase,
                TargetDatabase: plan.TargetDatabase,
                TablesCreated: plan.Tables.Count,
                RowsCopied: plan.CopyData ? 42 : 0,
                EffectiveConnectionStringRedacted: SecretRedactor.Redact(targetConn),
                Summary: $"Created {plan.TargetDatabase} with {plan.Tables.Count} tables.",
                Warnings: plan.Warnings);
            return Task.FromResult((res, targetConn));
        }

        public string BuildTargetConnectionString(string sourceConnectionString, string targetDatabase) =>
            new SqlServerDatabaseService().BuildTargetConnectionString(sourceConnectionString, targetDatabase);
    }

    private sealed class StubProcessRunner(Action<string, IReadOnlyList<string>, string>? onRun = null) : IProcessRunner
    {
        public List<string> Commands { get; } = [];
        public Task<ProcessResult> RunAsync(string command, IReadOnlyList<string> arguments, string workingDirectory, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            Commands.Add($"{command} {string.Join(' ', arguments)}");
            onRun?.Invoke(command, arguments, workingDirectory);
            return Task.FromResult(new ProcessResult(0, "ok", "", TimeSpan.FromMilliseconds(1), false, command));
        }
    }

    private sealed class CountingApprovalGate(params ApprovalDecision[] decisions) : IApprovalGate
    {
        private readonly Queue<ApprovalDecision> _queue = new(decisions);
        public List<(string ToolName, ToolRiskLevel RiskLevel)> Requests { get; } = [];

        public Task<ApprovalDecision> RequestApprovalAsync(ITool tool, string redactedArguments, CancellationToken ct = default)
        {
            Requests.Add((tool.Name, tool.RiskLevel));
            return Task.FromResult(_queue.Count > 0 ? _queue.Dequeue() : ApprovalDecision.Denied);
        }
    }

    [Fact]
    public void Audit_DetectsKeylessHeap_AndBuildsNonCollidingSurrogateKey()
    {
        var snapshot = new DatabaseSchemaSnapshot(
            "MessyHeapDb",
            120,
            [
                new TableSchema(
                    "dbo",
                    "EventLog",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("SurrogateId", "varchar", MaxLength: 20, IsNullable: true),
                        new ColumnSchema("Message", "nvarchar", MaxLength: 200, IsNullable: true)
                    ],
                    PrimaryKeyColumns: [],
                    ForeignKeys: [])
            ]);

        DatabaseAuditReport audit = LegacySchemaAuditor.Audit(snapshot);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.NoPrimaryKey && i.Severity == SchemaIssueSeverity.Blocking);
        audit.PreMigrationRecommended.Should().BeTrue();

        DatabasePreMigrationPlan plan = LegacySchemaAuditor.BuildPreMigrationPlan(snapshot, audit);
        plan.TargetDatabase.Should().Be("MessyHeapDb_Modernized");
        TableMigrationMapping table = plan.Tables.Should().ContainSingle().Subject;
        table.AddedSurrogateKey.Should().BeTrue();
        table.SurrogateKeyColumn.Should().NotBe("SurrogateId");
        table.SurrogateKeyColumn.Should().Contain("SurrogateId");
        plan.DdlScript.Should().Contain($"[{table.SurrogateKeyColumn}] INT IDENTITY(1,1) NOT NULL");
        plan.ProjectedHealthScore.Should().BeGreaterThan(plan.SourceHealthScore);
    }

    [Fact]
    public void Audit_DetectsCompositeKey_AndConvertsToSurrogatePkPlusUniqueConstraint()
    {
        var snapshot = new DatabaseSchemaSnapshot(
            "OrdersLegacy",
            120,
            [
                new TableSchema(
                    "dbo",
                    "OrderLines",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("OrderId", "int", IsNullable: false),
                        new ColumnSchema("LineNo", "int", IsNullable: false),
                        new ColumnSchema("Quantity", "int", IsNullable: false)
                    ],
                    PrimaryKeyColumns: ["OrderId", "LineNo"],
                    ForeignKeys: [])
            ]);

        DatabaseAuditReport audit = LegacySchemaAuditor.Audit(snapshot);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.CompositePrimaryKey && i.Severity == SchemaIssueSeverity.Blocking);

        DatabasePreMigrationPlan plan = LegacySchemaAuditor.BuildPreMigrationPlan(snapshot, audit);
        TableMigrationMapping map = plan.Tables.Single();
        map.AddedSurrogateKey.Should().BeTrue();
        map.ConvertedCompositeKeyToUnique.Should().BeTrue();
        plan.DdlScript.Should().Contain("CREATE UNIQUE NONCLUSTERED INDEX [UQ_OrderLines_NaturalKey] ON [dbo].[OrderLines] ([OrderId], [LineNo]);");
    }

    [Fact]
    public void Audit_ModernizesLegacyAndUnsupportedTypes_AndCastsDataCopy()
    {
        var snapshot = new DatabaseSchemaSnapshot(
            "OldTypesDb",
            110,
            [
                new TableSchema(
                    "dbo",
                    "Documents",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("Id", "int", IsNullable: false, IsIdentity: true),
                        new ColumnSchema("Body", "text", IsNullable: true),
                        new ColumnSchema("UnicodeBody", "ntext", IsNullable: true),
                        new ColumnSchema("RawPhoto", "image", IsNullable: true),
                        new ColumnSchema("VariantProp", "sql_variant", IsNullable: true),
                        new ColumnSchema("GeoPoint", "geography", IsNullable: true),
                        new ColumnSchema("Amount", "money", Precision: 19, Scale: 4, IsNullable: false),
                        new ColumnSchema("Fee", "smallmoney", Precision: 10, Scale: 4, IsNullable: false),
                        new ColumnSchema("Created", "datetime", IsNullable: false),
                        new ColumnSchema("Updated", "smalldatetime", IsNullable: true),
                        new ColumnSchema("Ver", "timestamp", IsNullable: false),
                        new ColumnSchema("ComputedTag", "nvarchar", MaxLength: 40, IsNullable: true, IsComputed: true)
                    ],
                    PrimaryKeyColumns: ["Id"],
                    ForeignKeys: [])
            ]);

        DatabaseAuditReport audit = LegacySchemaAuditor.Audit(snapshot);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.LowCompatibilityLevel);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.LegacyDataType);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.UnsupportedDataType && i.Severity == SchemaIssueSeverity.Blocking);

        DatabasePreMigrationPlan plan = LegacySchemaAuditor.BuildPreMigrationPlan(snapshot, audit, copyData: true);
        plan.DdlScript.Should().Contain("VARCHAR(MAX)");
        plan.DdlScript.Should().Contain("NVARCHAR(MAX)");
        plan.DdlScript.Should().Contain("VARBINARY(MAX)");
        plan.DdlScript.Should().Contain("DECIMAL(19,4)");
        plan.DdlScript.Should().Contain("DECIMAL(10,4)");
        plan.DdlScript.Should().Contain("DATETIME2(3)");
        plan.DdlScript.Should().Contain("DATETIME2(0)");
        plan.DdlScript.Should().Contain("ROWVERSION");

        // Identity insert enabled for natural identity PK; computed and ROWVERSION columns skipped in INSERT
        plan.DataCopyScript.Should().Contain("SET IDENTITY_INSERT [OldTypesDb_Modernized].[dbo].[Documents] ON;");
        plan.DataCopyScript.Should().Contain("SET IDENTITY_INSERT [OldTypesDb_Modernized].[dbo].[Documents] OFF;");
        plan.DataCopyScript.Should().Contain("CAST([VariantProp] AS NVARCHAR(MAX))");
        plan.DataCopyScript.Should().NotContain("[ComputedTag]");
        plan.DataCopyScript.Should().NotContain("[Ver]");
    }

    [Fact]
    public void Audit_NormalizesProblematicNames_AndResolvesCrossSchemaCollisions()
    {
        var snapshot = new DatabaseSchemaSnapshot(
            "DirtyNames",
            130,
            [
                new TableSchema(
                    "dbo",
                    "123 Order-Details!",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("Order ID", "int", IsNullable: false),
                        new ColumnSchema("class", "nvarchar", MaxLength: 50, IsNullable: true),
                        new ColumnSchema("select", "nvarchar", MaxLength: 50, IsNullable: true),
                        new ColumnSchema("2024$Total", "decimal", Precision: 18, Scale: 2, IsNullable: false)
                    ],
                    PrimaryKeyColumns: ["Order ID"],
                    ForeignKeys: []),
                new TableSchema(
                    "dbo",
                    "Users",
                    IsView: false,
                    Columns: [new ColumnSchema("Id", "int", IsNullable: false, IsIdentity: true)],
                    PrimaryKeyColumns: ["Id"],
                    ForeignKeys: []),
                new TableSchema(
                    "sales",
                    "Users",
                    IsView: false,
                    Columns: [new ColumnSchema("Id", "int", IsNullable: false, IsIdentity: true)],
                    PrimaryKeyColumns: ["Id"],
                    ForeignKeys: [])
            ]);

        DatabaseAuditReport audit = LegacySchemaAuditor.Audit(snapshot);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.ProblematicTableName);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.ProblematicColumnName);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.CrossSchemaNameCollision);

        DatabasePreMigrationPlan plan = LegacySchemaAuditor.BuildPreMigrationPlan(snapshot, audit);
        plan.Tables.Select(t => t.TargetTable).Should().OnlyHaveUniqueItems();
        plan.Tables.Should().Contain(t => t.SourceSchema == "sales" && t.TargetTable.StartsWith("Sales", StringComparison.Ordinal));
        TableMigrationMapping dirty = plan.Tables.Single(t => t.SourceTable == "123 Order-Details!");
        dirty.TargetTable.Should().MatchRegex("^[A-Za-z_][A-Za-z0-9_]*$");
        dirty.Columns.Select(c => c.TargetColumn).Should().OnlyHaveUniqueItems();
        dirty.Columns.Should().OnlyContain(c => !c.TargetColumn.Contains(' ') && !char.IsDigit(c.TargetColumn[0]));
    }

    [Fact]
    public void Audit_DetectsCascadeCycle_AndRewritesForeignKeysToNoAction()
    {
        var snapshot = new DatabaseSchemaSnapshot(
            "CycleDb",
            140,
            [
                new TableSchema(
                    "dbo",
                    "Parent",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("Id", "int", IsNullable: false, IsIdentity: true),
                        new ColumnSchema("Name", "nvarchar", MaxLength: 100, IsNullable: false)
                    ],
                    PrimaryKeyColumns: ["Id"],
                    ForeignKeys: []),
                new TableSchema(
                    "dbo",
                    "Child",
                    IsView: false,
                    Columns:
                    [
                        new ColumnSchema("Id", "int", IsNullable: false, IsIdentity: true),
                        new ColumnSchema("ParentIdA", "int", IsNullable: false),
                        new ColumnSchema("ParentIdB", "int", IsNullable: false)
                    ],
                    PrimaryKeyColumns: ["Id"],
                    ForeignKeys:
                    [
                        new ForeignKeySchema("FK_Child_ParentA", "ParentIdA", "dbo", "Parent", "Id", "CASCADE"),
                        new ForeignKeySchema("FK_Child_ParentB", "ParentIdB", "dbo", "Parent", "Id", "CASCADE")
                    ])
            ]);

        DatabaseAuditReport audit = LegacySchemaAuditor.Audit(snapshot);
        audit.Issues.Should().Contain(i => i.Kind == SchemaIssueKind.CascadeCycleRisk);

        DatabasePreMigrationPlan plan = LegacySchemaAuditor.BuildPreMigrationPlan(snapshot, audit);
        plan.DdlScript.Should().Contain("ON DELETE NO ACTION");
        plan.DdlScript.Should().NotContain("ON DELETE CASCADE");
    }

    [Fact]
    public void BuildPreMigrationPlan_RejectsSameTargetDatabaseName()
    {
        var snapshot = new DatabaseSchemaSnapshot("ProdDb", 140, []);
        DatabaseAuditReport audit = LegacySchemaAuditor.Audit(snapshot);

        Action act = () => LegacySchemaAuditor.BuildPreMigrationPlan(snapshot, audit, targetDatabaseName: "ProdDb");
        act.Should().Throw<ArgumentException>().WithMessage("*different from source database*");
    }

    [Theory]
    [InlineData("master")]
    [InlineData("tempdb")]
    [InlineData("msdb")]
    [InlineData("model")]
    [InlineData("Bad;DROP TABLE x")]
    [InlineData("123LeadingDigit")]
    [InlineData("")]
    public void InputValidator_ValidateDatabaseName_RejectsUnsafeOrSystemNames(string badName)
    {
        Action act = () => InputValidator.ValidateDatabaseName(badName);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SqlServerDatabaseService_BuildTargetConnectionString_ReplacesDatabaseCleanly()
    {
        var svc = new SqlServerDatabaseService();
        string updated = svc.BuildTargetConnectionString(
            "Server=db.example.com,1433;Database=OldDb;User Id=app;Password=Secret123!;TrustServerCertificate=True;",
            "OldDb_Modernized");

        InputValidator.ExtractDatabaseName(updated).Should().Be("OldDb_Modernized");
        InputValidator.ExtractServerName(updated).Should().Be("db.example.com,1433");
    }

    [Fact]
    public async Task PolicyApprovalGate_AlwaysPromptsForDestructiveEvenAfterSessionApprovalOnMutating()
    {
        var inner = new CountingApprovalGate(
            ApprovalDecision.ApprovedForSession,
            ApprovalDecision.Denied,
            ApprovalDecision.Approved);
        var gate = new PolicyApprovalGate(inner);
        var registry = new ToolRegistry(MigrationTools.CreateAll());
        registry.TryGetTool("write_file", out ITool writeTool).Should().BeTrue();
        registry.TryGetTool("execute_database_premigration", out ITool preMigTool).Should().BeTrue();

        (await gate.RequestApprovalAsync(writeTool, "{}")).Should().Be(ApprovalDecision.Approved);
        // Second mutating call is cached from session approval
        (await gate.RequestApprovalAsync(writeTool, "{}")).Should().Be(ApprovalDecision.Approved);
        inner.Requests.Should().HaveCount(1);

        // Destructive call MUST STILL prompt explicitly
        (await gate.RequestApprovalAsync(preMigTool, "{}")).Should().Be(ApprovalDecision.Denied);
        (await gate.RequestApprovalAsync(preMigTool, "{}")).Should().Be(ApprovalDecision.Approved);
        inner.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task MigrationPipeline_RejectsUnapprovedPreMigration_AndSucceedsWhenApproved()
    {
        var snapshot = new DatabaseSchemaSnapshot(
            "MessyDb",
            110,
            [
                new TableSchema("dbo", "Items", false, [new ColumnSchema("Name", "text", IsNullable: true)], [], [])
            ]);
        var dbSvc = new StubSqlService(snapshot);
        string run2Dir = Path.Combine(_tempDir, "run2");
        string run2Proj = Path.Combine(run2Dir, "MessyApp");
        var proc = new StubProcessRunner((_, args, _) =>
        {
            if (args.Contains("scaffold"))
            {
                Directory.CreateDirectory(Path.Combine(run2Proj, "Models"));
                File.WriteAllText(Path.Combine(run2Proj, "Program.cs"),
                    "var builder = WebApplication.CreateBuilder(args);\nbuilder.Services.AddControllersWithViews();\nvar app = builder.Build();\napp.Run();\n");
                File.WriteAllText(Path.Combine(run2Proj, "appsettings.json"), "{}\n");
                File.WriteAllText(Path.Combine(run2Proj, "Models", "Items.cs"),
                    "namespace MessyApp.Models;\npublic partial class Items { public int SurrogateId { get; set; } public string? Name { get; set; } }\n");
                File.WriteAllText(Path.Combine(run2Proj, "Models", "MessyAppContext.cs"),
                    "namespace MessyApp.Models;\npublic class MessyAppContext { protected override void OnModelCreating(ModelBuilder modelBuilder) { modelBuilder.Entity<Items>(e => { e.HasKey(x => x.SurrogateId); }); } }\n");
            }
        });
        var fs = new FileSystem();
        var mem = new JsonMemoryStore(Path.Combine(_tempDir, ".state"), fs);
        var pipeline = new MigrationPipeline(proc, fs, new ModelEnricher(fs), new ModelAnalyzer(fs), mem, NullLogger<MigrationPipeline>.Instance, maxRetries: 0, databaseService: dbSvc);

        // 1. Unapproved live pre-migration must fail before executing SQL
        MigrationRequest unapproved = MigrationRequest.CreateValidated(
            "Server=sql.local;Database=MessyDb;User Id=u;Password=p;",
            "MessyApp",
            Path.Combine(_tempDir, "run1"),
            preMigrate: true,
            preMigrationApproved: false,
            force: true);

        RunReport failedReport = await pipeline.ExecuteAsync(unapproved, "run-unapproved");
        failedReport.Status.Should().Be("failed");
        failedReport.Errors.Should().Contain(e => e.Contains("approval", StringComparison.OrdinalIgnoreCase));
        dbSvc.ExecuteCalls.Should().Be(0);

        // 2. Approved live pre-migration writes scripts, executes staging DB, and scaffolds from target DB
        MigrationRequest approved = MigrationRequest.CreateValidated(
            "Server=sql.local;Database=MessyDb;User Id=u;Password=p;",
            "MessyApp",
            run2Dir,
            preMigrate: true,
            preMigrateTargetDatabase: "MessyDb_Modernized",
            preMigrationApproved: true,
            skipTests: true,
            force: true);

        RunReport okReport = await pipeline.ExecuteAsync(approved, "run-approved");
        okReport.Status.Should().BeOneOf("succeeded", "succeeded_with_warnings");
        okReport.Database.Should().Be("MessyDb_Modernized");
        okReport.DatabaseAudit.Should().NotBeNull();
        okReport.PreMigration.Should().NotBeNull();
        okReport.PreMigration!.Executed.Should().BeTrue();
        dbSvc.ExecuteCalls.Should().Be(1);
        File.Exists(Path.Combine(_tempDir, "run2", "PreMigrationPlan", "01_create_schema.sql")).Should().BeTrue();
        File.Exists(Path.Combine(_tempDir, "run2", "PreMigrationPlan", "migration-plan.md")).Should().BeTrue();
        proc.Commands.Should().Contain(c => c.Contains("dbcontext scaffold") && c.Contains("MessyDb_Modernized"));
    }

    [Fact]
    public async Task ModelAnalyzer_DetectsCompositeKeysAndSqlVariantWithoutBreakingWarnings()
    {
        var fs = new FileSystem();
        string modelsDir = Path.Combine(_tempDir, "Models");
        Directory.CreateDirectory(modelsDir);

        await File.WriteAllTextAsync(Path.Combine(modelsDir, "AppContext.cs"), """
            public class AppContext {
                protected override void OnModelCreating(ModelBuilder modelBuilder) {
                    modelBuilder.Entity<OrderDetail>(entity => {
                        entity.HasKey(e => new { e.OrderId, e.ProductId });
                    });
                }
            }
            """);
        await File.WriteAllTextAsync(Path.Combine(modelsDir, "OrderDetail.cs"), """
            public partial class OrderDetail {
                public int OrderId { get; set; }
                public int ProductId { get; set; }
                public object? ExtraPayload { get; set; }
            }
            """);

        SchemaAnalysisReport report = await new ModelAnalyzer(fs).AnalyzeAsync(modelsDir, "AppContext");
        report.CompositeKeyEntities.Should().NotBeNull().And.Contain("OrderDetail");
        report.SchemaRisks.Should().NotBeNull().And.Contain(r => r.Contains("sql_variant", StringComparison.OrdinalIgnoreCase));
        report.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void CliParser_ParsesPreMigrationFlags()
    {
        CliParseResult parsed = CliParser.Parse(
        [
            "migrate",
            "Server=s;Database=OldDb;User Id=u;Password=p;",
            "--audit-schema",
            "--premigrate",
            "--premigrate-db", "OldDb_Clean",
            "--premigrate-no-data",
            "--approve-premigration"
        ]);

        parsed.AuditSchema.Should().BeTrue();
        parsed.PreMigrate.Should().BeTrue();
        parsed.PreMigrateTargetDatabase.Should().Be("OldDb_Clean");
        parsed.PreMigrateNoData.Should().BeTrue();
        parsed.ApprovePreMigration.Should().BeTrue();
    }

    [Fact]
    public async Task ExecutePreMigrationTool_RequiresExplicitApprovalConfirmedFlag()
    {
        var snapshot = new DatabaseSchemaSnapshot("DirtyDb", 120, [new TableSchema("dbo", "Logs", false, [new ColumnSchema("Msg", "text")], [], [])]);
        var dbSvc = new StubSqlService(snapshot);
        var fs = new FileSystem();
        var mem = new JsonMemoryStore(Path.Combine(_tempDir, ".state"), fs);
        var pipeline = new MigrationPipeline(new StubProcessRunner(), fs, new ModelEnricher(fs), new ModelAnalyzer(fs), mem, NullLogger<MigrationPipeline>.Instance, maxRetries: 0, databaseService: dbSvc);
        var registry = new ToolRegistry(MigrationTools.CreateAll());
        var req = MigrationRequest.CreateValidated("Server=s;Database=DirtyDb;User Id=u;Password=p;", "DirtyApp", _tempDir, force: true);
        var ctx = new ToolExecutionContext { RunId = "tool-test", Request = req, PathGuard = new PathGuard(_tempDir), FileSystem = fs, Pipeline = pipeline, MemoryStore = mem };

        ToolResult blocked = await registry.ExecuteAsync("execute_database_premigration", """{"approval_confirmed":false}""", ctx, new AutoApproveGate());
        blocked.Success.Should().BeFalse();
        blocked.ErrorCode.Should().Be("APPROVAL_REQUIRED");
        dbSvc.ExecuteCalls.Should().Be(0);
    }
}
