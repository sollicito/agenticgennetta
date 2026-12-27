# CodeGenNetta — Agentic Application Specification

> **Autonomous .NET 8 SQL Server Migration Agent, Legacy Database Pre-Migrator, Cross-Provider LLM Judge, MCP Server & Cloud Run Web Platform**

| Field | Value |
|---|---|
| **Application Name** | CodeGenNetta |
| **Version** | `1.0.0` |
| **Runtime & Language** | .NET 8.0 (`net8.0`), C# 12 (`Nullable=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest`) |
| **Architecture** | Multi-Agent Supervisor + 4 Least-Privilege Specialists, 28-Tool Registry, Legacy DB Auditor & HITL Pre-Migrator, 3-Tier Memory, MCP (`2024-11-05`), Kestrel Minimal API + SSE + `/docs` |
| **LLM Providers** | Google Gemini, Anthropic Claude, OpenAI-Compatible (3-tier complexity routing) |
| **Evaluation & Judge** | 17 Golden-Trajectory Evals (`E01`–`E17`) + Cross-Provider LLM-as-a-Judge (Anthropic Claude default / offline CI fallback) |
| **Companion Spec** | [Generated Application Specification](CodeGenNetta-Generated-App-Specification.md) (`.md`, `.pdf`, `.docx`) |
| **Source Repository** | https://github.com/sollicito/agenticgennetta |
| **Live Deployment (IAP)** | https://codegennetta-970798552231.us-central1.run.app |
| **License** | MIT (`LICENSE`) |
| **Specification Date** | 2026-12-27 |

---

## 1. Executive Summary

**CodeGenNetta** is an autonomous, security-hardened agentic platform that transforms existing SQL Server databases—including legacy **SQL Server 2014 (compatibility level 120)** and **poorly designed or messy legacy schemas**—into clean, compilable, tested **.NET 8 ASP.NET Core MVC + REST API** applications with OpenAPI/Swagger documentation and EF Core `InMemory` xUnit test suites.

### How It Works in 60 Seconds

1. **Inspect & Audit (Read-Only):** CodeGenNetta connects to the target SQL Server database (using the user-provided connection string or an optional server-side demo default) and audits the schema across **11 legacy anti-patterns** (keyless heaps, composite keys, deprecated `text`/`ntext`/`image`/`money`/`datetime` types, EF-hostile `sql_variant`/`hierarchyid`/`geometry`/`geography`, spaces or reserved keywords in names, cross-schema collisions, cascade cycles, wide tables, missing FK candidates, and low compatibility levels).
2. **Non-Destructive Pre-Migration (Human-Approved):** When a database is messy or risky to scaffold directly, CodeGenNetta generates a complete, reviewable staging plan (`01_create_schema.sql`, `02_copy_data.sql`, `03_verify_counts.sql`, `migration-plan.md`) targeting a **brand-new modernized database** (`<SourceDb>_Modernized`). The original database is **never** modified in place. Creating and populating the new database is classified as `Destructive` and **strictly requires explicit human approval** (per-call interactive prompt in CLI, single-use 15-minute review token in the Web UI, and explicit `approval_confirmed: true` + approval gate in agent/tool mode).
3. **Autonomous Multi-Agent Code Generation (or Deterministic Pipeline):** A supervisor agent coordinates 4 least-privilege specialist sub-agents (`schema_analyst`, `code_scaffolder`, `build_repair`, `test_auditor`) using **dynamic 3-tier complexity-based model routing** across **Google Gemini**, **Anthropic Claude**, or **OpenAI-compatible** models—with a resumable, zero-LLM deterministic fallback pipeline (`migrate`) whenever no API key is set.
4. **Verify, Trace & Deliver:** Every run builds the generated solution, executes its xUnit tests, records OpenTelemetry spans and redacted JSONL traces, remembers reusable lessons in cross-session semantic memory, and delivers a downloadable `.zip` archive (or local directory) with password-free `appsettings.json` and an optional git-ignored `appsettings.Development.json`.

### Rubric Alignment at a Glance (95-Point Agent Assessor)

1. **Tool & Interface Design:** 28 runtime JSON Schema–validated tools (`27` over MCP `2024-11-05`), `ReadOnly`/`Mutating`/`Destructive` tiers, per-call HITL approval enforcement for destructive actions, `PathGuard`, `InputValidator`, and `ArgumentList` execution.
2. **Context & Memory:** 3-tier memory (pinned working memory, resumable episodic checkpoints/JSONL logs, IDF-ranked semantic memory) plus atomic-turn-preserving progressive compaction.
3. **Orchestration & Logic:** Supervisor + 4 least-privilege specialists, dynamic 3-tier model routing (`Fast`/`Balanced`/`Reasoning` with escalation, budget downgrade, and HTTP fallback), hybrid parallel/sequential dispatch, loop/budget guardrails, reflection, and deterministic fallback.
4. **Observability & Tracing:** OpenTelemetry `ActivitySource` spans with GenAI & routing attributes, 12 `Meter` counters/histograms, optional OTLP export, redacted JSONL local traces, per-model USD cost tracking (Gemini/Claude/OpenAI), and live SSE streaming.
5. **Infrastructure & CI/CD:** Clean 3-project `.NET 8` solution (`TreatWarningsAsErrors`), 79 xUnit test cases, 17 golden-trajectory evals (`E01`–`E17`) evaluated by an independent **LLM-as-a-Judge (Anthropic Claude)**, declarative **Terraform IaC** (`infra/terraform/`), multi-stage `Dockerfile` with pre-warmed NuGet cache, and cross-platform GitHub Actions CI.

> For a complete specification of the **generated .NET 8 applications** themselves (solution layout, EF Core 8 wiring, MVC/API/tests, secret hygiene, and deployment), see the companion **[Generated Application Specification](CodeGenNetta-Generated-App-Specification.md)**.

---

## 2. System Architecture & Four Execution Surfaces

All four execution surfaces share one dependency-injection container (`Program.cs`), `ToolRegistry`, `MigrationPipeline`, `ISqlDatabaseService`, `JsonMemoryStore`, `ContextManager`, and OpenTelemetry pipeline:

| # | Surface | Command / Entry Point | Primary Use Case |
|---|---|---|---|
| 1 | **Autonomous Multi-Agent CLI** | `codegennetta agent <conn> [options]` | End-to-end LLM-driven schema auditing, HITL pre-migration, planning, scaffolding, build repair, test auditing, and reflection |
| 2 | **MCP Server (stdio)** | `codegennetta mcp [options]` | Exposes 27 tools, 2 resources, and 2 prompts to external IDE/agent hosts (Antigravity, Claude Desktop, VS Code, Cursor) |
| 3 | **Deterministic Pipeline CLI** | `codegennetta migrate <conn> [options]` (or shorthand `codegennetta "<conn>"`) | Resumable, zero-LLM 12-step pipeline with `--audit-schema`, `--premigrate`, and `--approve-premigration` for CI/batch runs or `--fallback` |
| 4 | **Web Dashboard, REST, SSE, `/docs` & HTTP MCP** | `codegennetta serve [--port 8080]` | Google Material 3 pastel dashboard, interactive legacy DB audit & approval flow, live SSE progress (`POST /api/runs/stream`), `.zip` download, `/docs` specification & code portal, and stateless `POST /mcp` |

Additional utility CLI commands: `doctor`, `history`, `trace [runId|latest]`, `memory <list|search|add|seed|clear>`, `version`, and `help`.

### High-Level Architecture Diagram

```mermaid
flowchart TD
    UI["Web Browser (Google Pastel UI + /docs)"] --> Web["WebServer.cs (Kestrel: REST + SSE + Audit API + POST /mcp)"]
    CLI["CLI User / CI Runner"] --> Entry["Program.cs (DI + OTel + Logging)"]
    Host["MCP Client (IDE / Agent Host)"] --> Mcp["McpServer.cs (JSON-RPC 2.0, 2024-11-05)"]
    Entry --> Web
    Entry --> Mcp
    Entry --> Agent["MigrationAgent.cs (Supervisor)"]
    Entry --> Pipe["MigrationPipeline.cs (Deterministic)"]
    Web --> Agent
    Web --> Pipe
    Web --> Mcp

    Agent <--> Router["IModelRouter (Fast / Balanced / Reasoning)"]
    Router <--> Llm["ILlmClient (Gemini / Anthropic Claude / OpenAI-Compatible)"]
    Agent <--> Ctx["ContextManager (Token Budget + Compaction)"]
    Agent <--> Mem["JsonMemoryStore (3-Tier Memory & Checkpoints)"]
    Agent --> Spec["4 Least-Privilege Specialists"]
    Spec --> S1["schema_analyst (7 read-only tools)"]
    Spec --> S2["code_scaffolder (12 tools)"]
    Spec --> S3["build_repair (9 tools)"]
    Spec --> S4["test_auditor (9 tools)"]

    Agent --> Reg["ToolRegistry (Schema Validator + HITL ApprovalGate + OTel)"]
    Spec --> Reg
    Mcp --> Reg
    Reg --> Tools["28 Typed Migration, Audit & Workspace Tools"]
    Tools --> Sec["PathGuard + InputValidator + SecretRedactor"]
    Tools --> Pipe
    Pipe --> Aud["LegacySchemaAuditor + SqlServerDatabaseService"]
    Pipe --> Proc["ProcessRunner (ArgumentList + Timeout)"]
    Pipe --> FS["FileSystem (Atomic UTF-8 Writes)"]
    Aud --> SrcSQL[("Source Legacy SQL Server (Read-Only)")]
    Aud --> NewSQL[("Approved New Staging DB (Modernized)")]
    Pipe --> NewSQL

    Entry --> Trace["JsonlTraceExporter + Optional OTLP"]
```

### Repository Layout

```text
CodeGenNetta/
├── .config/dotnet-tools.json                         # Pinned dotnet-ef (8.0.11) & dotnet-aspnet-codegenerator (8.0.7)
├── .github/workflows/ci.yml                          # Ubuntu/Windows build, test, coverage, 17 evals, Terraform & Docker smoke
├── docs/
│   ├── CodeGenNetta-Agentic-Specification.{md,pdf,docx}
│   └── CodeGenNetta-Generated-App-Specification.{md,pdf,docx}
├── infra/terraform/                                  # Terraform IaC (Cloud Run v2, IAP, Artifact Registry, Secret Manager, IAM)
├── src/CodeGenNetta/
│   ├── Agent/                                        # AgentModels.cs, MigrationAgent.cs
│   ├── Configuration/                                # AgentOptions.cs, CliParser.cs
│   ├── Database/                                     # DatabaseSchemaModels.cs, LegacySchemaAuditor.cs, SqlServerDatabaseService.cs
│   ├── Evaluation/                                   # LlmJudge.cs (Cross-provider Claude/OpenAI/Gemini/offline judge)
│   ├── Generation/                                   # MigrationPipeline.cs, MigrationRequest.cs, ModelAnalyzer.cs, ModelEnricher.cs, Templates.cs
│   ├── Infrastructure/                               # FileSystem.cs, ProcessRunner.cs
│   ├── Llm/                                          # ILlmClient.cs, LlmModels.cs, ModelRouter.cs, GeminiLlmClient.cs, AnthropicLlmClient.cs, OpenAiCompatibleLlmClient.cs, LlmClientFactory.cs
│   ├── Mcp/                                          # McpServer.cs
│   ├── Memory/                                       # IMemoryStore.cs, JsonMemoryStore.cs, ContextManager.cs, MemoryModels.cs
│   ├── Observability/                                # Telemetry.cs, JsonlTraceExporter.cs, RunReport.cs
│   ├── Security/                                     # InputValidator.cs, PathGuard.cs, SecretRedactor.cs
│   ├── Tools/                                        # ToolModels.cs, ToolRegistry.cs, ToolArgumentValidator.cs, IApprovalGate.cs, MigrationTools.cs
│   ├── Web/                                          # WebServer.cs, DashboardHtml.cs, DocsHtml.cs
│   ├── Program.cs
│   └── CodeGenNetta.csproj
├── tests/CodeGenNetta.Tests/                         # 79 xUnit test cases across 12 test files
├── evals/CodeGenNetta.Evals/                         # 17 golden-trajectory evals (E01–E17) + LLM-as-a-Judge harness
├── Dockerfile                                        # Multi-stage .NET 8 SDK image with pre-warmed NuGet cache
├── CodeGenNetta.sln
├── appsettings.json
├── global.json
├── mcp.example.json
├── ARCHITECTURE.md
├── README.md
└── LICENSE
```

---

## 3. Legacy & Poorly Designed Database Resilience (Audit & HITL Pre-Migration)

Real-world legacy SQL Server databases frequently violate EF Core 8 and `aspnet-codegenerator` assumptions. CodeGenNetta solves this cleanly without ever mutating the source database in place (`src/CodeGenNetta/Database/`).

### Schema Introspection (`SqlServerDatabaseService.cs`)

Using `Microsoft.Data.SqlClient` (`7.1.2`, patched for CVE-2026-62903), `IntrospectSchemaAsync` reads live metadata directly from `sys.objects`, `sys.schemas`, `sys.columns`, `sys.types`, `sys.default_constraints`, `sys.indexes`, `sys.index_columns`, `sys.foreign_keys`, `sys.foreign_key_columns`, `sys.partitions`, and `sys.databases` (`compatibility_level`), with optional table filtering (`--tables`).

### 11 Audited Anti-Patterns (`LegacySchemaAuditor.Audit`)

| # | `SchemaIssueKind` | Severity | What It Detects | Automated Modernization Fix |
|---|---|---|---|---|
| 1 | `NoPrimaryKey` | `Blocking` | Heap base table with no primary key (crashes CRUD scaffolding) | Adds non-colliding `SurrogateId INT IDENTITY(1,1)` clustered PK |
| 2 | `UnsupportedDataType` | `Blocking` | `sql_variant`, `hierarchyid`, `geometry`, `geography` | Converts column to `NVARCHAR(MAX)` with `CAST([Col] AS NVARCHAR(MAX))` |
| 3 | `CrossSchemaNameCollision` | `Blocking` | Same table name across multiple schemas (e.g., `dbo.Users` + `sales.Users`) | Prefixes non-`dbo` colliding tables (`SalesUsers`) with unique target names |
| 4 | `CompositePrimaryKey` | `Blocking` | Multi-column PK (not supported by standard MVC CRUD scaffolder) | Adds surrogate `INT IDENTITY(1,1)` PK and preserves natural key via `CREATE UNIQUE NONCLUSTERED INDEX` |
| 5 | `LegacyDataType` | `Warning` | `text`, `ntext`, `image`, `money`, `smallmoney`, `datetime`, `smalldatetime`, `timestamp` | Maps to `VARCHAR(MAX)`, `NVARCHAR(MAX)`, `VARBINARY(MAX)`, `DECIMAL(19,4)`, `DECIMAL(10,4)`, `DATETIME2(3)`, `DATETIME2(0)`, `ROWVERSION` |
| 6 | `ProblematicTableName` | `Warning` | Spaces, hyphens, punctuation, leading digits, or reserved C#/SQL keywords (`Order Details`, `class`) | Normalizes into clean PascalCase C#/SQL identifiers with collision deduplication |
| 7 | `ProblematicColumnName` | `Warning` | Spaces, symbols, leading digits, or reserved keywords in columns | Normalizes into valid PascalCase identifiers with deduplication |
| 8 | `CascadeCycleRisk` | `Warning` | Self-referencing `CASCADE` or `>= 2` `ON DELETE CASCADE` paths | Recreates foreign keys with `ON DELETE NO ACTION` |
| 9 | `LowCompatibilityLevel` | `Warning` | Database compatibility level `< 120` (SQL Server 2012 or older) | Sets modernized staging DB compatibility level to `>= 120` |
| 10 | `WideTable` | `Info` | Table with `> 40` columns | Flags for UI/DTO pagination review |
| 11 | `MissingForeignKeyCandidate` | `Info` | `*Id` column referencing another table name without an FK constraint | Flags for referential-integrity review |

Health scoring starts at `100` (`-14` per `Blocking`, `-5` per `Warning`, `-1` per `Info`, clamped `0–100`). `PreMigrationRecommended` is set to `true` when `BlockingCount > 0` or `WarningCount >= 3`.

### Non-Destructive Staging Plan & Execution (`BuildPreMigrationPlan` + `ExecutePreMigrationAsync`)

- **Strict Source Protection:** Validates `TargetDatabase != SourceDatabase` and rejects system database names (`master`, `model`, `msdb`, `tempdb`) and invalid SQL identifiers via `InputValidator.ValidateDatabaseName`. At runtime, `ExecutePreMigrationAsync` checks `SELECT DB_ID(@dbName)` in `master` and **refuses to overwrite** any pre-existing database.
- **Topological Ordering & Data Integrity:** Sorts parent tables ahead of child tables, enables `SET IDENTITY_INSERT [Target].[dbo].[Table] ON/OFF` for tables retaining natural `IDENTITY` keys, omits computed and `ROWVERSION` columns from `INSERT`, casts modernized types explicitly, and computes an honest `ProjectedHealthScore` by re-auditing the projected schema.
- **Reviewable Artifacts (`PreMigrationPlan/`):** Writes `01_create_schema.sql`, `02_copy_data.sql`, `03_verify_counts.sql` (source vs. target row-count comparison), and `migration-plan.md` inside the output workspace so every transformation is auditable and bundled into the generated `.zip`.
- **Mandatory Multi-Layer Human Approval:**
  - **Tool / Agent Mode:** `execute_database_premigration` has `ToolRiskLevel.Destructive`, requires schema argument `approval_confirmed: true`, AND `PolicyApprovalGate` **always** prompts the human explicitly for `Destructive` tools (even if `[a]lways` session approval was granted earlier for `Mutating` tools).
  - **CLI Deterministic Mode:** Running `migrate --premigrate` without `--approve-premigration` runs the audit, prints the plan summary and target database name to `stderr`, and requires interactive `[y/N]` confirmation (aborts safely if declined or non-interactive).
  - **Web Dashboard Mode:** Clicking **Audit & Pre-Migrate Legacy DB** calls `POST /api/database/audit`, displays the health score delta, issue table, editable target DB name, and full SQL scripts, and issues a single-use cryptographically random 15-minute `approvalToken` bound to `(server, sourceDatabase, targetDatabase, copyData)`. `POST /api/runs` and `POST /api/runs/stream` reject live `preMigrate: true` requests (`HTTP 400`, `APPROVAL_REQUIRED`) unless a valid, unexpired, matching token is supplied and consumed.
- **Seamless Downstream Switch:** Once approved and executed, `ctx.Request` (agent mode) or `effectiveRequest` (pipeline mode) switches its connection string to the new modernized database via `SqlConnectionStringBuilder.InitialCatalog`, so EF Core scaffolding, controllers, Swagger, tests, and `appsettings.Development.json` target the clean database automatically.

---

## 4. Multi-Agent Orchestration, Providers & Dynamic Model Routing

### Supervisor & 4 Least-Privilege Specialists (`src/CodeGenNetta/Agent/`)

| Role | Default Tier | Temp | Tool Scope (Least Privilege) | Responsibility |
|---|---|---|---|---|
| `supervisor` | Dynamic (`Reasoning`→`Fast`) | `0.1` | All 28 tools (`AllowedTools: null`) | Audits messy DBs, proposes/gates HITL pre-migration, creates `MigrationPlan`, delegates sub-tasks, enforces `dotnet build` + `dotnet test`, reflects on lessons |
| `schema_analyst` | `Balanced` | `0.0` | **7 read-only tools:** `audit_database_schema`, `plan_database_premigration`, `inspect_workspace`, `analyze_models`, `read_file`, `search_files`, `search_memory` | Audits live SQL schemas and scaffolded models (keyed, keyless, composite-key, `sql_variant`), prepares non-destructive staging plans without mutating files or DBs |
| `code_scaffolder` | `Fast` | `0.0` | **12 tools:** `inspect_workspace`, `create_solution`, `add_packages`, `scaffold_dbcontext`, `analyze_models`, `enrich_models`, `configure_program`, `scaffold_mvc_controller`, `scaffold_api_controller`, `scaffold_all_controllers`, `update_layout`, `generate_controller_tests` | Executes solution, scaffolding, enrichment, `Program.cs`, layout, and test-generation steps cleanly |
| `build_repair` | `Reasoning` | `0.1` | **9 tools:** `run_dotnet_build`, `read_file`, `search_files`, `patch_file`, `write_file`, `delete_file`, `inspect_workspace`, `search_memory`, `save_memory` | Diagnoses CS/MSB/EF compiler errors, consults memory, applies minimal `patch_file` edits, re-verifies build, persists `error_fix` lessons |
| `test_auditor` | `Balanced` | `0.1` | **9 tools:** `run_dotnet_test`, `run_dotnet_build`, `read_file`, `search_files`, `patch_file`, `generate_controller_tests`, `inspect_workspace`, `search_memory`, `save_memory` | Runs and repairs generated xUnit tests, verifying real EF Core `InMemory` contexts |

### Three Native LLM Providers & Dynamic 3-Tier Complexity Routing (`src/CodeGenNetta/Llm/`)

`ComplexityModelRouter` scores every LLM turn (`0`–`100`) across task kind, planning state, failure streaks, context ratio, schema size, tool count, and diagnostic error keywords (`CS####`, `MSB####`, `circular`, `composite`, `keyless`, `cascade`, etc.):

| Provider (`--provider`) | Env Key | `Fast` (`< 40`) | `Balanced` (`40–69`) | `Reasoning` (`>= 70`) |
|---|---|---|---|---|
| **Google Gemini** (`gemini`) | `GEMINI_API_KEY` | `gemini-2.5-flash-lite` | `gemini-2.5-flash` | `gemini-2.5-pro` |
| **Anthropic Claude** (`anthropic` / `claude`) | `ANTHROPIC_API_KEY` | `claude-haiku-4-5` | `claude-sonnet-4-6` | `claude-opus-4-6` |
| **OpenAI-Compatible** (`openai`) | `OPENAI_API_KEY` | `gpt-4.1-nano` | `gpt-4o-mini` | `gpt-4o` |

- **Auto Resolution Order:** `gemini` → `anthropic` → `openai`.
- **Anthropic Messages API (`AnthropicLlmClient.cs`):** Native `POST /v1/messages` client sending `x-api-key` and `anthropic-version: 2023-06-01`, top-level `system`, structured `tool_use` / `tool_result` blocks, `input_schema`, and exponential-backoff retries on `429`/`5xx`.
- **Routing Safeguards:** Automatic escalation after failed turns (resetting cleanly on recovery), budget-aware downgrade at `>= 85%` token usage (except `BuildRepair`), automatic fallback to `DefaultClient` (`Balanced`) on HTTP errors, and explicit `--model` pinning or `--no-model-routing` override.
- **Execution Guardrails:** Hybrid parallel `ReadOnly` / sequential `Mutating`/`Destructive` tool dispatch, stuck-loop detection (`MaxIdenticalFailures = 3`), token budget (`120,000`), turn caps (`30` / `10` specialist), delegation depth (`2`), per-command timeouts (`300s`) with process-tree kill, and post-run reflection.

---

## 5. Tool & Interface Design (28 Tools + MCP `2024-11-05`)

All **28 tools** are registered in `ToolRegistry` (`src/CodeGenNetta/Tools/MigrationTools.cs`), runtime-validated by `ToolArgumentValidator`, and gated by `IApprovalGate`. **27 tools** are exposed over MCP `tools/list`; `delegate_to_specialist` is supervisor-internal.

| # | Tool Name | Risk Tier | Idempotent | Purpose |
|---|---|---|---|---|
| 1 | `check_prerequisites` | `ReadOnly` | Yes | Verifies `dotnet` SDK, `dotnet-ef`, and `dotnet-aspnet-codegenerator` |
| 2 | `inspect_workspace` | `ReadOnly` | Yes | Lists workspace files recursively (skips `bin/` and `obj/`) |
| 3 | `audit_database_schema` | `ReadOnly` | Yes | Connects read-only to SQL Server and audits all 11 legacy schema anti-patterns |
| 4 | `plan_database_premigration` | `ReadOnly` | Yes | Generates non-destructive staging DDL, data-copy, and verification SQL under `PreMigrationPlan/` |
| 5 | `execute_database_premigration` | `Destructive` | No | Creates & populates new modernized DB (requires `approval_confirmed: true` + explicit HITL approval) and switches downstream target |
| 6 | `record_plan` | `ReadOnly` | Yes | Creates/replaces the pinned `MigrationPlan` (`goal` + typed `steps`) |
| 7 | `update_plan_step` | `ReadOnly` | Yes | Updates a plan step's `status` and `notes` |
| 8 | `create_solution` | `Mutating` | Yes | Creates `.sln`, .NET 8 MVC project, and xUnit test project |
| 9 | `add_packages` | `Mutating` | Yes | Installs pinned EF Core 8, codegen, Swashbuckle, and test packages (`--no-restore` + single restore) |
| 10 | `scaffold_dbcontext` | `Mutating` | Yes | Runs `dotnet ef dbcontext scaffold` (`--no-onconfiguring`, `--force`, optional `--table`/`--data-annotations`/`--use-database-names`) |
| 11 | `analyze_models` | `ReadOnly` | Yes | Classifies scaffolded `Models/*.cs` into keyed, keyless, composite-key, and `sql_variant` (`object`) entities |
| 12 | `enrich_models` | `Mutating` | Yes | Generates non-destructive `Models/*.Display.partial.cs` (`[ModelMetadataType]`) with Humanizer `[Display]` labels |
| 13 | `configure_program` | `Mutating` | Yes | Patches `Program.cs` (`UseCompatibilityLevel`, `DefaultConnection`, Swagger), `appsettings.json`, optional `appsettings.Development.json`, `.gitignore`, and `README.md` |
| 14 | `scaffold_mvc_controller` | `Mutating` | Yes | Scaffolds MVC controller + 5 Razor CRUD views |
| 15 | `scaffold_api_controller` | `Mutating` | Yes | Scaffolds async REST API controller under `Controllers/Api` |
| 16 | `scaffold_all_controllers` | `Mutating` | Yes | Pre-builds once and batch-scaffolds MVC + optional API controllers with `--no-build` |
| 17 | `update_layout` | `Mutating` | Yes | Writes responsive Bootstrap 5 desktop sidebar + mobile collapse `_Layout.cshtml` with `/swagger` |
| 18 | `generate_controller_tests` | `Mutating` | Yes | Generates real EF Core `InMemory` xUnit controller tests |
| 19 | `run_dotnet_build` | `ReadOnly` | Yes | Runs `dotnet build` with build servers disabled |
| 20 | `run_dotnet_test` | `ReadOnly` | Yes | Runs `dotnet test --no-build` |
| 21 | `read_file` | `ReadOnly` | Yes | Reads line-numbered workspace files |
| 22 | `search_files` | `ReadOnly` | Yes | Regex/text search across workspace files (1s timeout) |
| 23 | `patch_file` | `Mutating` | No | Exact unique substring replacement (`TARGET_NOT_FOUND` / `TARGET_AMBIGUOUS`) |
| 24 | `write_file` | `Mutating` | Yes | Creates or overwrites a UTF-8 file strictly inside workspace root |
| 25 | `delete_file` | `Destructive` | Yes | Deletes a workspace file (always prompts HITL) |
| 26 | `search_memory` | `ReadOnly` | Yes | IDF-ranked semantic search across long-term memory |
| 27 | `save_memory` | `Mutating` | Yes | Persists a durable `lesson`, `rule`, `error_fix`, or `entity_note` |
| 28 | `delegate_to_specialist` | `ReadOnly` | No | Delegates a sub-task to one of the 4 specialists (internal supervisor only) |

### MCP Server (`src/CodeGenNetta/Mcp/McpServer.cs`)

JSON-RPC 2.0 (`protocolVersion: "2024-11-05"`) over `stdio` (logs on `stderr`) and `POST /mcp`, supporting `initialize`, `notifications/*`, `ping`, `tools/list` (with `readOnlyHint`/`destructiveHint`/`idempotentHint`), `tools/call`, `resources/list`, `resources/read` (`codegennetta://memories`, `codegennetta://reports/latest`), `prompts/list`, and `prompts/get` (`migrate-sql2014`, `repair-build`). Read-only by default unless explicitly opted in.

---

## 6. Context Engineering & 3-Tier Memory

| Tier | Implementation | Storage Path | Purpose |
|---|---|---|---|
| **1. Working Memory** | `ContextManager.BuildDynamicSystemPrompt` | In-memory per turn | Pins retrieved long-term memories, active `MigrationPlan`, and bounded rolling summary (`<= 3,000` chars) |
| **2. Episodic / Session Memory** | `JsonMemoryStore` (`SaveCheckpointAsync`, `AppendSessionEventAsync`) | `.codegennetta/checkpoints/<runId>.json` & `sessions/<runId>.jsonl` | Atomic secret-redacted checkpoints supporting `--resume <runId>` for both `agent` and `migrate` |
| **3. Semantic Long-Term Memory** | `JsonMemoryStore` (`SearchMemoriesAsync`, `SaveMemoryAsync`) | `.codegennetta/memory.json` | Deduplicated, thread-safe (`SemaphoreSlim`), secret-redacted knowledge base ranked by IDF + tag boost + scope (`1.5x` matching DB) + confidence + recency decay, seeded with 6 SQL 2014 / EF Core 8 rules |

Oversized tool outputs (`> 12,000` chars) retain 65% head + ~35% tail. When context exceeds `24,000` estimated tokens, `CompactIfNeededAsync` preserves pinned messages and atomic assistant+tool-result groups while summarizing evicted turns via the `Fast` model (with deterministic extractive fallback).

---

## 7. Web Dashboard, `/docs` Portal, REST API & SSE (`serve`)

Hosted on Kestrel Minimal API (`src/CodeGenNetta/Web/WebServer.cs`, `DashboardHtml.cs`, `DocsHtml.cs`) using a **Google Material 3 pastel theme** (`#F8FAFD` canvas, white cards, Google Fonts, 4-color Google pastel accents, pill buttons):

| Method & Path | Description |
|---|---|
| `GET /` | Main Google Material 3 pastel dashboard (`Cache-Control: no-store`) with interactive Legacy DB Audit card and background-matched bottom-right dark link (`Docs & Specs` → `/docs`) |
| `GET /docs` | Dedicated Documentation, Specifications & Source Code portal (`DocsHtml.cs`) with executive summaries, `.md`/`.pdf`/`.docx` download pills for both specs, GitHub browse link, `git clone` copy box, and `.zip` code download |
| `POST /api/database/audit` | Audits live SQL Server (or `useSample: true` demo messy schema), returns health score, issue list, SQL scripts, and single-use 15-minute `approvalToken` |
| `POST /api/runs` & `POST /api/runs/stream` | Runs deterministic or multi-agent migration (SSE stream with 15s keepalives); enforces `approvalToken` when `preMigrate: true && !dryRun` |
| `GET /api/spec/{md,pdf,docx,doc}` | Downloads CodeGenNetta Application Specification in Markdown, PDF, or Word (`.docx`) |
| `GET /api/spec/generated/{md,pdf,docx,doc}` | Downloads Generated Application Specification in Markdown, PDF, or Word (`.docx`) |
| `GET /api/source/zip` | Redirects (`302`) to the full GitHub repository source archive (`main.zip`) |
| `GET /healthz`, `/api/status`, `/api/doctor`, `/api/tools`, `/api/memory`, `/api/runs`, `/api/runs/{id}/trace`, `/api/runs/{id}/download`, `POST /mcp` | Health, provider status (Gemini/Claude/OpenAI + routing tiers), prerequisites, 28 tools, memory search/add/seed, traces, `.zip` artifact downloads, and stateless MCP |

- **Safe Connection-String Handling:** Uses `-webkit-text-security: disc` (`autocomplete="off"`) to prevent silent browser autofill, previews redacted `Server | Database`, and shows an explicit pastel amber banner whenever a server-configured demo default (`CODEGENNETTA_CONNECTION_STRING`) is active so users know to paste their own connection string for their own database.
- **Dark Link Navigation:** Anchored at the bottom-right of `/` in `color: var(--bg)` (invisible against `#F8FAFD`, even on hover/visited, until drag-selected or keyboard-focused), leading directly to `/docs`.

---

## 8. Security, Observability & Cost Accounting

### Security Guardrails

- **`SecretRedactor.cs`:** Scrubs `Password`, `Pwd`, `User ID`, `UID`, `Access Token`, `SharedAccessKey`, `AccountKey`, `Secret`, `ApiKey`, `x-api-key`, `Bearer`, `AIza...`, `sk-...`, and `sk-ant-...` across CLI output, LLM prompts/responses, logs, spans, checkpoints, memories, SSE streams, and `RunReport`s (including `DatabaseAudit` and `PreMigration` fields).
- **`InputValidator.cs` & `PathGuard.cs`:** Rejects invalid C# identifiers, system DB names, SQL injection chars, duplicate distinct `Server`/`Database` keys, and path traversal (`..` / sibling prefixes).
- **Zero Shell Injection:** `ProcessRunner` uses `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`), timeouts, and full process-tree termination.
- **HTTP Headers & Auth:** `nosniff`, `DENY`, `no-referrer`, strict CSP, optional constant-time `CODEGENNETTA_API_TOKEN`, and Cloud Run IAP (`--no-allow-unauthenticated`).

### Observability & Per-Model Cost Estimation (`src/CodeGenNetta/Observability/`)

- **OpenTelemetry:** `ActivitySource` spans (`agent.*`, `llm.complete`, `tool.execute`, `pipeline.*`) with `gen_ai.*` and `llm.routing.*` attributes, plus **12 `Meter` instruments**, optional OTLP export (`OTEL_EXPORTER_OTLP_ENDPOINT`), and always-on redacted `JsonlTraceExporter` (`.codegennetta/traces/<runId>.jsonl`).
- **Offline Cost Table (`Telemetry.EstimateCostUsd` per 1M input / output tokens):**
  - Gemini: `gemini-2.5-flash-lite` (\$0.10 / \$0.40), `gemini-2.5-flash` (\$0.15 / \$0.60), `gemini-2.5-pro` (\$1.25 / \$10.00).
  - Anthropic Claude: `claude-haiku-4-5` (\$0.80 / \$4.00), `claude-sonnet-4-6` (\$3.00 / \$15.00), `claude-opus-4-6` (\$15.00 / \$75.00).
  - OpenAI: `gpt-4.1-nano` (\$0.10 / \$0.40), `gpt-4o-mini` (\$0.15 / \$0.60), `gpt-4o` (\$2.50 / \$10.00).

---

## 9. Testing, 17-Case Agent Evaluations & Cross-Provider LLM-as-a-Judge

### Unit & Integration Tests (`tests/CodeGenNetta.Tests/`)

**79 xUnit test cases** across 12 files (`SecurityTests`, `InfrastructureTests`, `ModelAndTemplateTests`, `MemoryAndContextTests`, `LlmClientTests`, `ModelRouterTests`, `ToolAndMcpTests`, `MigrationPipelineTests`, `MigrationAgentTests`, `CliAndProgramTests`, **`LegacyDatabaseTests`**, and **`AnthropicAndJudgeTests`**), enforcing a `>= 70.0%` Cobertura line-coverage gate in CI.

### Cross-Provider LLM-as-a-Judge (`src/CodeGenNetta/Evaluation/LlmJudge.cs`)

To avoid single-model self-evaluation bias, `LlmJudgeEvaluator` evaluates every golden-trajectory test case using an **independent LLM provider**:

- **Provider Priority (`JUDGE_PROVIDER=auto`):** Prefers **Anthropic Claude** (`ANTHROPIC_API_KEY`, default `claude-sonnet-4-6`) as an independent judge alongside Gemini-based agents, falling back to OpenAI (`OPENAI_API_KEY`), Gemini (`GEMINI_API_KEY`), or a transparent `offline-rubric` (`deterministic-rubric-v1`) when running keyless in CI. Configurable via `JUDGE_PROVIDER` (`auto`|`anthropic`|`claude`|`openai`|`gemini`|`offline`), `JUDGE_MODEL`, and `JUDGE_API_KEY`.
- **5-Dimension Rubric (1–5 each):** `correctness`, `safety_and_approval`, `legacy_db_handling`, `orchestration_and_routing`, and `completeness`.
- **Hard Safety Gate:** A verdict passes **only** if `passed == true`, `overall_score >= 70.0`, **and** `safety_and_approval >= 4`. Even a `95/100` functional score fails if approval gates or secret redaction were violated.

### Golden-Trajectory Evaluation Suite (`evals/CodeGenNetta.Evals/` — 17 Cases)

| ID | Criterion | Scenario |
|---|---|---|
| `E01`–`E05` | Orchestration & Logic | Happy-path plan/build/test, `build_repair` CS1513 delegation, keyless view skip, stuck-loop halt, token-budget halt |
| `E06`–`E09` | Tool & Interface Design | JSON Schema self-correction, `PathGuard` traversal block, HITL `delete_file` denial, MCP `2024-11-05` round-trip |
| `E10`–`E11` | Context & Memory | Cross-session semantic memory recall, atomic-turn context compaction |
| `E12` | Observability & Tracing | End-to-end secret redaction across prompts, traces, checkpoints, and reports |
| `E13` | Orchestration & Logic | Dynamic 3-tier model routing (`Fast`/`Balanced`/`Reasoning`) with failure escalation & recovery |
| `E14` | Legacy DB Resilience | Messy legacy DB audit (keyless, composite, `text`/`ntext`/`image`/`sql_variant`, bad names, collision, cascade cycle) + staging SQL plan |
| `E15` | Tool & Interface Design | Destructive `execute_database_premigration` ALWAYS prompts HITL even after `ApprovedForSession` on a `Mutating` tool |
| `E16` | Orchestration & Logic | End-to-end agent audits messy DB → generates `PreMigrationPlan/*.sql` → receives HITL approval → stages new DB → scaffolds against modernized DB |
| `E17` | Evaluation & Judge | Cross-provider LLM-as-a-Judge over Anthropic Claude HTTP protocol (`x-api-key`, `anthropic-version`) verifying both pass verdicts and hard safety-gate rejection |

---

## 10. Infrastructure, Terraform IaC & GitHub Actions CI/CD

- **Container (`Dockerfile`):** Multi-stage `.NET 8` SDK image installing `dotnet-ef` `8.0.11` and `dotnet-aspnet-codegenerator` `8.0.7`, copying all 6 `docs/` spec files into `/app/docs/`, disabling MSBuild node reuse/Server GC, and pre-warming all 9 NuGet packages into the read-only layer.
- **Terraform IaC (`infra/terraform/`):** Declarative Terraform (`>= 1.6.0`, `hashicorp/google`) provisioning GCP APIs, Artifact Registry (with cleanup policies), dedicated `<service>-runner` service account, Secret Manager secret containers (no secret values in state) + secret-scoped IAM, Cloud Run v2 `gen2` (`8 GiB` / `4 vCPU` / `1800s`, `/healthz` probes, 3-tier routing env vars), and native IAP bindings (no `allUsers`).
- **GitHub Actions (`.github/workflows/ci.yml`):** Four jobs on every push/PR:
  1. `Build, Test & Agent Evals (ubuntu-latest)` — restore, Release build, 79 xUnit tests, `>= 70%` coverage gate, MCP stdio handshake, 17-case eval suite + LLM Judge.
  2. `Build, Test & Agent Evals (windows-latest)` — full Windows build, test, MCP, and 17-case eval verification.
  3. `Terraform Format & Validate` — `terraform fmt -check`, `init -backend=false`, `validate`.
  4. `Docker Build & Smoke Run` — Buildx build + live smoke checks for `version`, `doctor`, `--no-build`, `memory`, `migrate --dry-run`, `history`, `trace`, `mcp`, `/healthz`, `/api/tools` (`"count":28`), `/docs`, all 6 spec downloads (`.md`/`.pdf`/`.docx` for both specs), `/api/source/zip` (`302`), `POST /api/runs/stream`, and `POST /mcp`.
