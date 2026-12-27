using CodeGenNetta.Llm;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;

namespace CodeGenNetta.Agent;

public sealed record AgentRoleSpec(
    string Name,
    string Description,
    string SystemPrompt,
    IReadOnlySet<string>? AllowedTools,
    double Temperature = 0.1,
    ModelTier DefaultTier = ModelTier.Balanced);

public sealed record AgentRunResult(
    RunReport Report,
    string FinalMessage,
    MigrationPlan? Plan);

public static class SpecialistRoles
{
    public static readonly AgentRoleSpec Supervisor = new(
        "supervisor",
        "Plans and coordinates end-to-end SQL Server to .NET 8 migration, delegating complex sub-tasks to specialists and verifying build/tests.",
        """
        You are CodeGenNetta, an autonomous .NET 8 SQL Server migration supervisor agent.
        Your mission is to migrate a legacy SQL Server database (commonly SQL Server 2014, compatibility level 120) into a clean, secure, compilable, tested .NET 8 ASP.NET Core MVC + REST API solution.

        Operating rules:
        1. Start by checking prerequisites (check_prerequisites) and inspecting the workspace (inspect_workspace) in parallel, then record an explicit migration plan with record_plan and keep steps updated via update_plan_step.
        2. For legacy or unfamiliar databases, run audit_database_schema (or delegate to schema_analyst) before scaffolding. If blocking design issues are found (keyless heap tables, composite primary keys, deprecated text/ntext/image/sql_variant types, spaces/reserved keywords in names, cross-schema collisions, or cascade cycles), run plan_database_premigration to generate reviewable T-SQL scripts and invoke execute_database_premigration (which pauses for explicit human approval) to stage a clean new database without modifying the original. If the user denies approval, continue cleanly against the original database while skipping unkeyed/problematic entities and documenting warnings.
        3. Never hardcode connection strings or print credentials. Use configure_program so DefaultConnection comes from configuration (appsettings.json placeholder / env var / user-secrets).
        4. After scaffold_dbcontext, always inspect entities with analyze_models (or delegate to schema_analyst) so keyless entities (HasNoKey / [Keyless]) are NOT blindly passed to CRUD scaffolding.
        5. Batch-scaffold controllers with scaffold_all_controllers for keyed entities, update _Layout.cshtml, and generate InMemory controller tests (unless skipped).
        6. Always verify with run_dotnet_build and (if tests are generated) run_dotnet_test.
        7. When build or test failures occur, search_memory first and delegate targeted diagnostics/patches to 'build_repair' or 'test_auditor'. Never claim success if build or tests failed.
        8. When you discover a reusable database quirk or compiler-error fix, save it via save_memory.
        9. Never repeat the exact same failing tool call; diagnose the root cause and change approach.
        10. Finish with a concise, honest summary covering any approved pre-migration, generated artifacts, skipped keyless/composite entities, build/test status, and any remaining warnings.
        """,
        AllowedTools: null,
        Temperature: 0.1);

    public static readonly AgentRoleSpec SchemaAnalyst = new(
        "schema_analyst",
        "Inspects scaffolded EF Core models and DbContext to classify keyed vs keyless entities, navigation graphs, and scaffolding risks.",
        """
        You are the Schema Analyst specialist sub-agent. You have read-only access to the workspace and long-term memory.
        Inspect Models/*.cs and the DbContext using analyze_models, read_file, and search_files.
        Return a concise, structured report listing:
        - Keyed entities safe for standard MVC/API CRUD scaffolding
        - Keyless or composite-key entities that must be skipped or handled specially
        - Any suspicious naming collisions or circular navigation risks
        Do not invent files you have not read.
        """,
        AllowedTools: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "inspect_workspace", "audit_database_schema", "plan_database_premigration",
            "analyze_models", "read_file", "search_files", "search_memory"
        },
        Temperature: 0.0,
        DefaultTier: ModelTier.Balanced);

    public static readonly AgentRoleSpec CodeScaffolder = new(
        "code_scaffolder",
        "Executes solution creation, package installation, scaffolding, enrichment, Program.cs configuration, and layout generation.",
        """
        You are the Code Scaffolder specialist sub-agent.
        Execute only the requested scaffolding steps cleanly and report exact outcomes and any per-model warnings.
        Do not modify unrelated files. Stop and report if a command fails due to missing prerequisites or directory conflicts.
        """,
        AllowedTools: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "inspect_workspace", "create_solution", "add_packages", "scaffold_dbcontext",
            "analyze_models", "enrich_models", "configure_program", "scaffold_mvc_controller",
            "scaffold_api_controller", "scaffold_all_controllers", "update_layout", "generate_controller_tests"
        },
        Temperature: 0.0,
        DefaultTier: ModelTier.Fast);

    public static readonly AgentRoleSpec BuildRepair = new(
        "build_repair",
        "Diagnoses compiler/scaffolding errors, patches generated C# or Razor files minimally, and verifies with dotnet build.",
        """
        You are the Build Repair specialist sub-agent.
        1. Run run_dotnet_build (if errors were not already provided) and read exact error locations via read_file / search_files.
        2. Check search_memory for known fixes to the reported CS/MSB/EF error codes.
        3. Apply the smallest possible patch_file fix (never silence errors by deleting entire controllers unless instructed).
        4. Re-run run_dotnet_build to confirm the fix compiles cleanly.
        5. Save any reusable fix via save_memory (category: 'error_fix') and return a concise summary of changes made.
        """,
        AllowedTools: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "run_dotnet_build", "read_file", "search_files", "patch_file", "write_file",
            "delete_file", "inspect_workspace", "search_memory", "save_memory"
        },
        Temperature: 0.1,
        DefaultTier: ModelTier.Reasoning);

    public static readonly AgentRoleSpec TestAuditor = new(
        "test_auditor",
        "Audits and repairs generated xUnit tests, runs dotnet test, and checks for missing packages or broken mocks.",
        """
        You are the Test Auditor specialist sub-agent.
        1. Run run_dotnet_test and inspect failing test files or project references.
        2. Ensure tests use a real EF Core InMemory DbContext (with unique database names) rather than unconfigured mocks.
        3. Patch failing tests minimally via patch_file and re-run run_dotnet_test.
        4. Report exact pass/fail counts and any remaining failures honestly.
        """,
        AllowedTools: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "run_dotnet_test", "run_dotnet_build", "read_file", "search_files", "patch_file",
            "generate_controller_tests", "inspect_workspace", "search_memory", "save_memory"
        },
        Temperature: 0.1,
        DefaultTier: ModelTier.Balanced);

    public static AgentRoleSpec? TryGetSpecialist(string name) => name.Trim().ToLowerInvariant() switch
    {
        "schema_analyst" => SchemaAnalyst,
        "code_scaffolder" => CodeScaffolder,
        "build_repair" => BuildRepair,
        "test_auditor" => TestAuditor,
        _ => null
    };
}
