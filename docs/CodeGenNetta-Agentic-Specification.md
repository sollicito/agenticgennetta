# CodeGenNetta — Agentic Application Specification

> **Autonomous .NET 8 SQL Server Migration Agent, MCP Server, Deterministic CLI & Cloud Run Web Platform**

| Field | Value |
|---|---|
| **Application Name** | CodeGenNetta |
| **Version** | `1.0.0` |
| **Runtime & Language** | .NET 8.0 (`net8.0`), C# 12 (`Nullable=enable`, `TreatWarningsAsErrors=true`, `AnalysisLevel=latest`) |
| **Architecture** | Multi-Agent Supervisor + 4 Least-Privilege Specialists, Shared 25-Tool Registry, 3-Tier Memory, MCP Server (`2024-11-05`), Kestrel Minimal API + SSE |
| **Source Repository** | https://github.com/sollicito/agenticgennetta |
| **Live Deployment (IAP)** | https://codegennetta-970798552231.us-central1.run.app |
| **License** | MIT (`LICENSE`) |
| **Specification Date** | 2026-12-24 |

---

## 1. Executive Summary

**CodeGenNetta** modernizes existing SQL Server databases—specifically supporting legacy **SQL Server 2014 (compatibility level 120)** as well as SQL Server 2016–2022 (levels 130–160)—into clean, secure, compilable, tested **.NET 8 ASP.NET Core MVC + REST API** solutions with OpenAPI/Swagger documentation and EF Core `InMemory` xUnit tests.

Originally a single-purpose 526-line deterministic CLI utility, CodeGenNetta has been re-architected into a **production-grade agentic system** designed around the five pillars of the 95-point Agent Assessor rubric:

1. **Tool & Interface Design** — 25 strongly typed, runtime JSON Schema–validated tools with risk tiers, human-in-the-loop (HITL) approval gates, and a Model Context Protocol (MCP) JSON-RPC 2.0 server (`2024-11-05`).
2. **Context & Memory** — 3-tier memory (pinned working memory, resumable episodic checkpoints/JSONL logs, and IDF-ranked semantic long-term memory) plus atomic-turn-preserving progressive compaction.
3. **Orchestration & Logic** — A supervisor agent coordinating 4 least-privilege specialist sub-agents, **dynamic 3-tier complexity-based model routing** (`Fast` / `Balanced` / `Reasoning` with failure escalation, budget-aware downgrade, and automatic HTTP-error fallback), hybrid parallel/sequential tool dispatch, explicit persisted planning, loop/token-budget guardrails, post-run reflection, and a resumable zero-LLM deterministic fallback pipeline.
4. **Observability & Tracing** — OpenTelemetry `ActivitySource` spans with GenAI & routing semantic attributes, 12 `Meter` counters/histograms, optional OTLP export, zero-infrastructure redacted JSONL local traces, structured run reports with per-model USD cost estimation, and real-time Server-Sent Events (SSE) progress streaming.
5. **Infrastructure & CI/CD** — Clean 3-project solution (`src`, `tests`, `evals`), pinned .NET SDK and tools, multi-stage `Dockerfile` with pre-warmed NuGet cache, declarative **Terraform IaC** (`infra/terraform/`) for Cloud Run v2 `gen2` + IAP + Artifact Registry + Secret Manager + least-privilege IAM, and cross-platform GitHub Actions CI (`ubuntu-latest`, `windows-latest`, Terraform validation, and Docker smoke checks).

---

## 2. System Architecture & Four Execution Surfaces

All four execution surfaces share a single dependency-injection container (`Program.cs`), validated `ToolRegistry`, `MigrationPipeline`, `JsonMemoryStore`, `ContextManager`, and OpenTelemetry pipeline:

| # | Surface | Command / Entry Point | Primary Use Case |
|---|---|---|---|
| 1 | **Autonomous Multi-Agent CLI** | `codegennetta agent <conn> [options]` | End-to-end LLM-driven planning, scaffolding, build repair, test auditing, and reflection |
| 2 | **MCP Server (stdio)** | `codegennetta mcp [options]` | Exposes CodeGenNetta tools, resources, and prompts to external IDE/agent hosts (Antigravity, Claude Desktop, VS Code, Cursor) |
| 3 | **Deterministic Pipeline CLI** | `codegennetta migrate <conn> [options]` (or shorthand `codegennetta "<conn>"`) | Resumable, zero-LLM 11-step scaffolding pipeline for batch/CI execution or `--fallback` |
| 4 | **Web Dashboard, REST, SSE & HTTP MCP** | `codegennetta serve [--port 8080]` | Browser UI, REST API, live SSE progress streaming (`POST /api/runs/stream`), `.zip` artifact download, and stateless `POST /mcp` (default Docker/Cloud Run entrypoint) |

Additional utility CLI commands: `doctor`, `history`, `trace [runId|latest]`, `memory <list|search|add|seed|clear>`, `version`, and `help`.

### High-Level Architecture Diagram

```mermaid
flowchart TD
    UI["Web Browser (Google Pastel UI)"] --> Web["WebServer.cs (Kestrel: REST + SSE + POST /mcp)"]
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
    Router <--> Llm["ILlmClient (Gemini / OpenAI-Compatible)"]
    Agent <--> Ctx["ContextManager (Token Budget + Compaction)"]
    Agent <--> Mem["JsonMemoryStore (3-Tier Memory & Checkpoints)"]
    Agent --> Spec["4 Least-Privilege Specialists"]
    Spec --> S1["schema_analyst (read-only)"]
    Spec --> S2["code_scaffolder"]
    Spec --> S3["build_repair"]
    Spec --> S4["test_auditor"]

    Agent --> Reg["ToolRegistry (Schema Validator + ApprovalGate + OTel)"]
    Spec --> Reg
    Mcp --> Reg
    Reg --> Tools["25 Typed Migration & Workspace Tools"]
    Tools --> Sec["PathGuard + InputValidator + SecretRedactor"]
    Tools --> Pipe
    Pipe --> Proc["ProcessRunner (ArgumentList + Timeout)"]
    Pipe --> FS["FileSystem (Atomic UTF-8 Writes)"]
    Pipe --> SQL[("Target SQL Server")]

    Entry --> Trace["JsonlTraceExporter + Optional OTLP"]
```

### Repository Structure

```text
CodeGenNetta/
├── .config/dotnet-tools.json              # Pinned dotnet-ef (8.0.11) & dotnet-aspnet-codegenerator (8.0.7)
├── .github/workflows/ci.yml               # Ubuntu/Windows build, test, coverage, evals, MCP & Docker smoke checks
├── docs/
│   ├── CodeGenNetta-Agentic-Specification.md
│   └── CodeGenNetta-Agentic-Specification.pdf
├── infra/terraform/                       # Terraform IaC (versions.tf, variables.tf, main.tf, outputs.tf, terraform.tfvars.example, README.md)
├── src/CodeGenNetta/
│   ├── Agent/                             # AgentModels.cs, MigrationAgent.cs
│   ├── Configuration/                     # AgentOptions.cs, CliParser.cs
│   ├── Generation/                        # MigrationPipeline.cs, MigrationRequest.cs, ModelAnalyzer.cs, ModelEnricher.cs, Templates.cs
│   ├── Infrastructure/                    # FileSystem.cs, ProcessRunner.cs
│   ├── Llm/                               # ILlmClient.cs, LlmModels.cs, ModelRouter.cs, GeminiLlmClient.cs, OpenAiCompatibleLlmClient.cs, LlmClientFactory.cs
│   ├── Mcp/                               # McpServer.cs
│   ├── Memory/                            # IMemoryStore.cs, JsonMemoryStore.cs, ContextManager.cs, MemoryModels.cs
│   ├── Observability/                     # Telemetry.cs, JsonlTraceExporter.cs, RunReport.cs
│   ├── Security/                          # InputValidator.cs, PathGuard.cs, SecretRedactor.cs
│   ├── Tools/                             # ToolModels.cs, ToolRegistry.cs, ToolArgumentValidator.cs, IApprovalGate.cs, MigrationTools.cs
│   ├── Web/                               # WebServer.cs, DashboardHtml.cs
│   ├── Program.cs
│   └── CodeGenNetta.csproj
├── tests/CodeGenNetta.Tests/              # 55 xUnit test cases across 10 test files
├── evals/CodeGenNetta.Evals/              # 13 golden-trajectory offline agent evaluations (E01–E13)
├── Dockerfile                             # Multi-stage .NET 8 SDK image with pre-warmed NuGet cache
├── CodeGenNetta.sln
├── appsettings.json
├── global.json
├── mcp.example.json
├── ARCHITECTURE.md
├── README.md
└── LICENSE
```

---

## 3. Multi-Agent Orchestration & Logic

### Supervisor & Specialist Roles (`src/CodeGenNetta/Agent/AgentModels.cs`)

| Role | Temperature | Tool Scope (Least Privilege) | Responsibility |
|---|---|---|---|
| `supervisor` | `0.1` | All 25 tools (`AllowedTools: null`) | Inspects prerequisites/workspace, creates/updates explicit `MigrationPlan`, delegates sub-tasks, enforces verification (`dotnet build` + `dotnet test`), reflects on lessons, produces final summary |
| `schema_analyst` | `0.0` | **5 read-only tools:** `inspect_workspace`, `analyze_models`, `read_file`, `search_files`, `search_memory` | Classifies keyed vs. keyless/composite-key entities, flags naming collisions and navigation risks without mutating files |
| `code_scaffolder` | `0.0` | **12 tools:** `inspect_workspace`, `create_solution`, `add_packages`, `scaffold_dbcontext`, `analyze_models`, `enrich_models`, `configure_program`, `scaffold_mvc_controller`, `scaffold_api_controller`, `scaffold_all_controllers`, `update_layout`, `generate_controller_tests` | Executes requested solution, scaffolding, enrichment, `Program.cs`, layout, and test-generation steps cleanly |
| `build_repair` | `0.1` | **9 tools:** `run_dotnet_build`, `read_file`, `search_files`, `patch_file`, `write_file`, `delete_file`, `inspect_workspace`, `search_memory`, `save_memory` | Diagnoses CS/MSB/EF compiler errors, consults memory, applies minimal `patch_file` edits, re-verifies with `dotnet build`, saves reusable `error_fix` lessons |
| `test_auditor` | `0.1` | **9 tools:** `run_dotnet_test`, `run_dotnet_build`, `read_file`, `search_files`, `patch_file`, `generate_controller_tests`, `inspect_workspace`, `search_memory`, `save_memory` | Runs and repairs generated xUnit tests, verifying real EF Core `InMemory` contexts instead of unconfigured mocks |

### Execution Loop & Reliability Guardrails (`src/CodeGenNetta/Agent/MigrationAgent.cs`)

- **ReAct / Plan-and-Execute Loop:** Each turn builds a dynamic system prompt, checks token budget, compacts context if needed, snapshots `[.. messages]` into an immutable `LlmRequest`, invokes `ILlmClient`, redacts assistant content before appending to history, dispatches tool calls, and writes a per-turn atomic checkpoint.
- **Hybrid Tool Dispatch:** If every tool call in an LLM response batch is `ReadOnly`, all calls execute **concurrently** via `Task.WhenAll`. If any call in the batch is `Mutating` or `Destructive`, the batch executes **sequentially** in order to prevent workspace/file races.
- **Isolated Sub-Agent Delegation:** `delegate_to_specialist` launches a child loop with its own fresh message window, strict `AllowedTools` enforcement inside `ToolRegistry.ExecuteAsync`, shared global token counter, delegation depth cap (`MaxDelegationDepth = 2`), turn cap (`MaxSpecialistTurns = 10`), and nested `agent.delegate` OpenTelemetry span.
- **Stuck-Loop Detection:** Tracks repeated identical failing tool invocations up to `MaxIdenticalFailures = 3`, injecting a diagnostic reflection nudge before halting cleanly with `stopReason = "stuck_loop"`.
- **Budget & Cancellation:** Enforces `MaxTurns = 30`, `MaxTokenBudget = 120,000`, `CancellationToken` (`Ctrl+C` or client disconnect), and per-command timeouts (`CommandTimeoutSeconds = 300`) with full process-tree termination.
- **Post-Run Reflection:** When `EnableReflection = true`, runs a best-effort reflection pass (`agent.reflect` span) to distill novel database quirks or compiler fixes into durable long-term memory entries.

### Provider-Agnostic LLM Layer & Dynamic Model Routing (`src/CodeGenNetta/Llm/`)

- **`ComplexityModelRouter` (`ModelRouter.cs`):** Implements `IModelRouter` to dynamically score each LLM turn (`0`–`100`) and select among three tiers:
  - **`Fast` (`score < 40`):** `gemini-2.5-flash-lite` / `gpt-4.1-nano` — bounded `compactor` & `reflector` summaries, routine `code_scaffolder` turns, and healthy post-plan `supervisor` execution turns.
  - **`Balanced` (`40–69`):** `gemini-2.5-flash` / `gpt-4o-mini` — `schema_analyst`, `test_auditor`, moderate context pressure (`>= 45%`), and escalated single-failure turns.
  - **`Reasoning` (`>= 70`):** `gemini-2.5-pro` / `gpt-4o` — `supervisor` initial planning / post-failure replanning, `build_repair`, repeated failure streaks (`>= 2`), and large schemas (`>= 20` models) with complex diagnostic keywords (`CS####`, `circular`, `composite`, `keyless`, `trigger`, etc.).
  - **Safeguards:** Budget-aware downgrade (`>= 85%` token usage with no failures steps down one tier except `BuildRepair`); automatic fallback to `DefaultClient` (`Balanced`) on `HttpRequestException` (e.g. quota/404); explicit `--model` pins all tiers unless `--model-fast` / `--model-reasoning` are also supplied; `--no-model-routing` disables routing.
- **`GeminiLlmClient`:** Native REST client for Google Gemini (`GEMINI_API_KEY`, default tiers `gemini-2.5-flash-lite` / `gemini-2.5-flash` / `gemini-2.5-pro`), strips unsupported JSON Schema `additionalProperties` fields on outbound declarations, and retries HTTP `429`/`5xx` with exponential backoff.
- **`OpenAiCompatibleLlmClient`:** Native Chat Completions REST client (`OPENAI_API_KEY`, default tiers `gpt-4.1-nano` / `gpt-4o-mini` / `gpt-4o`, configurable `OpenAiBaseUrl` for OpenAI, OpenRouter, LiteLLM, vLLM, or Ollama) with exponential-backoff retry on `429`/`5xx`.
- **`LlmClientFactory`:** Resolves `Provider` (`auto` | `gemini` | `openai`), constructs the 3-tier `IModelRouter` via `TryCreateRouter` (sharing one `HttpClient`), and falls back cleanly to `migrate` when `--fallback` is enabled.

---

## 4. Tool & Interface Design (25 Tools + MCP)

### Complete Tool Catalog (`src/CodeGenNetta/Tools/MigrationTools.cs`)

All 25 tools are registered in `ToolRegistry`. **24 tools** are exposed over MCP `tools/list`; `delegate_to_specialist` is reserved for the internal supervisor agent (and returns `DELEGATION_UNAVAILABLE` if invoked directly without a delegation delegate).

| # | Tool Name | Risk Tier | Idempotent | Purpose |
|---|---|---|---|---|
| 1 | `check_prerequisites` | `ReadOnly` | Yes | Verifies `dotnet` SDK, `dotnet-ef`, and `dotnet-aspnet-codegenerator` (via `dotnet tool list` / `-g` with `-h` fallback) |
| 2 | `inspect_workspace` | `ReadOnly` | Yes | Lists workspace files recursively (skips `bin/` and `obj/`, bounded by `max_entries`) |
| 3 | `record_plan` | `ReadOnly` | Yes | Creates/replaces the pinned structured `MigrationPlan` (`goal` + typed `steps`) |
| 4 | `update_plan_step` | `ReadOnly` | Yes | Updates a plan step's `status` (`pending`, `in_progress`, `done`, `failed`, `skipped`) and `notes` |
| 5 | `create_solution` | `Mutating` | Yes | Creates `.sln`, .NET 8 MVC project, and (unless skipped) xUnit test project with project reference |
| 6 | `add_packages` | `Mutating` | Yes | Adds pinned EF Core 8, codegen, Swashbuckle, and test packages (`--no-restore`) then runs `dotnet restore` |
| 7 | `scaffold_dbcontext` | `Mutating` | Yes | Runs `dotnet ef dbcontext scaffold` (`--no-onconfiguring`, `--force`, optional `--table`, `--data-annotations`, `--use-database-names`) |
| 8 | `analyze_models` | `ReadOnly` | Yes | Classifies scaffolded `Models/*.cs` and `DbContext` into keyed vs. keyless/unkeyed entities (skips `*.partial.cs`) |
| 9 | `enrich_models` | `Mutating` | Yes | Adds `[Display(Name = "...")]` via `*.Display.partial.cs` (`[ModelMetadataType]`) for partial models, or inline for non-partial classes |
| 10 | `configure_program` | `Mutating` | Yes | Patches `Program.cs` (`UseCompatibilityLevel`, `DefaultConnection`, Swagger), `appsettings.json` placeholder, optional `appsettings.Development.json`, and generated `README.md` |
| 11 | `scaffold_mvc_controller` | `Mutating` | Yes | Scaffolds an MVC controller + 5 Razor CRUD views (`--useDefaultLayout --referenceScriptLibraries -f`, optional `no_build`) |
| 12 | `scaffold_api_controller` | `Mutating` | Yes | Scaffolds an async REST API controller under `Controllers/Api` (`-api -async -f`, optional `no_build`) |
| 13 | `scaffold_all_controllers` | `Mutating` | Yes | Batch-scaffolds MVC (and optionally API) controllers; pre-builds once when scaffolding multiple models and runs `--no-build`, reporting per-model failures |
| 14 | `update_layout` | `Mutating` | Yes | Writes responsive Bootstrap 5 desktop sidebar + mobile collapse `Views/Shared/_Layout.cshtml` with humanized links & `/swagger` |
| 15 | `generate_controller_tests` | `Mutating` | Yes | Removes template `UnitTest1.cs` and generates EF Core `InMemory` xUnit controller tests |
| 16 | `run_dotnet_build` | `ReadOnly` | Yes | Runs `dotnet build <Solution>.sln --nologo --disable-build-servers -p:UseSharedCompilation=false` |
| 17 | `run_dotnet_test` | `ReadOnly` | Yes | Runs `dotnet test <Solution>.sln --no-build --nologo` |
| 18 | `read_file` | `ReadOnly` | Yes | Reads line-numbered workspace text files (optional 1-based `start_line` / `end_line`) |
| 19 | `search_files` | `ReadOnly` | Yes | Regex/text search across workspace files (1s regex timeout, skips `bin/` and `obj/`) |
| 20 | `patch_file` | `Mutating` | No | Exact unique substring replacement inside a workspace file (`TARGET_NOT_FOUND` / `TARGET_AMBIGUOUS` retryable errors) |
| 21 | `write_file` | `Mutating` | Yes | Creates or overwrites a UTF-8 file strictly inside the workspace root |
| 22 | `delete_file` | `Destructive` | Yes | Deletes a file strictly inside the workspace root |
| 23 | `search_memory` | `ReadOnly` | Yes | IDF-ranked semantic search across long-term memory scoped to the target database |
| 24 | `save_memory` | `Mutating` | Yes | Persists a durable `lesson`, `rule`, `error_fix`, or `entity_note` to long-term memory |
| 25 | `delegate_to_specialist` | `ReadOnly` | No | Delegates a sub-task to one of the 4 specialists (internal supervisor only) |

### Validation & HITL Approval Guardrails

- **Runtime JSON Schema Validation (`ToolArgumentValidator.cs`):** Validates `type`, `required`, `additionalProperties`, `enum`, `minLength`, `maxLength`, `minimum`, `maximum`, `pattern`, and `items` before any handler runs. Failures emit `INVALID_ARGUMENTS` with `isRetryable: true` and increment `codegennetta.guardrail.blocks`, enabling automatic LLM self-correction.
- **Approval Gates (`IApprovalGate.cs`):** `AutoApproveGate`, `DenyMutatingGate`, `ConsoleApprovalGate` (interactive approve-once / approve-session / deny), and `PolicyApprovalGate` (auto-approves `ReadOnly`, delegates `Mutating`/`Destructive`). Both stdio `mcp` (without `--auto-approve`) and HTTP `POST /mcp` (without `CODEGENNETTA_MCP_ALLOW_MUTATIONS=true`) default to **read-only**.

### MCP Server Contract (`src/CodeGenNetta/Mcp/McpServer.cs`)

- **Protocol:** JSON-RPC 2.0, `protocolVersion: "2024-11-05"`, newline-delimited over `stdio` (all logs redirected strictly to `stderr`) and single-request JSON over HTTP `POST /mcp`.
- **Methods:** `initialize`, `notifications/initialized`, `notifications/cancelled`, `ping`, `tools/list` (with `readOnlyHint`, `destructiveHint`, `idempotentHint` annotations), `tools/call`, `resources/list`, `resources/read`, `prompts/list`, `prompts/get`.
- **Resources:** `codegennetta://memories` (stored rules/lessons JSON) and `codegennetta://reports/latest` (most recent run report JSON).
- **Prompts:** `migrate-sql2014` (`database`, `solution`) and `repair-build`.

---

## 5. Context Engineering & 3-Tier Memory

| Tier | Implementation | Storage Path | Purpose & Behavior |
|---|---|---|---|
| **1. Working Memory** | `ContextManager.BuildDynamicSystemPrompt` | In-memory per turn | Pins retrieved long-term memories, the active `MigrationPlan` (Markdown), and the bounded rolling summary (`<= 3,000` chars) into the system prompt |
| **2. Episodic / Session Memory** | `JsonMemoryStore` (`SaveCheckpointAsync`, `AppendSessionEventAsync`) | `.codegennetta/checkpoints/<runId>.json` & `sessions/<runId>.jsonl` | Atomic per-turn/per-step checkpoints (redacted including `ToolCalls.ArgumentsJson`) supporting `--resume <runId>` for both `agent` and `migrate` |
| **3. Semantic Long-Term Memory** | `JsonMemoryStore` (`SearchMemoriesAsync`, `SaveMemoryAsync`) | `.codegennetta/memory.json` | Deduplicated, thread-safe (`SemaphoreSlim`), secret-redacted knowledge base with 4 categories (`rule`, `lesson`, `error_fix`, `entity_note`) |

### Memory Ranking & Seeded Rules

Semantic retrieval scores candidate entries by IDF-weighted term overlap plus tag boost, scope multiplier (`1.5x` for matching database, `1.0x` for `global`, `0.7x` for other databases), entry `Confidence`, and recency decay (`0.7 + 0.3 / (1 + ageDays / 90)`). An exact database-scope match receives a `0.5` baseline when query terms do not overlap directly.

`SeedDefaultsIfEmptyAsync` seeds **6 global migration rules** when the store is empty:
1. EF Core 8 `UseCompatibilityLevel(120)` requirement for SQL Server 2014 (`OPENJSON` compatibility).
2. Never hardcode connection strings in `Program.cs`; read `DefaultConnection` from configuration.
3. Skip `HasNoKey` keyless entities/views during standard CRUD scaffolding.
4. Generated xUnit tests require `Microsoft.EntityFrameworkCore.InMemory` and a real `DbContext` with a unique `Guid` DB name.
5. Wire `AddEndpointsApiExplorer`, `AddSwaggerGen`, `UseSwagger`, and `UseSwaggerUI` when installing `Swashbuckle.AspNetCore`.
6. Always run `run_dotnet_build` and `run_dotnet_test` after scaffolding and fix CS errors minimally via `patch_file`.

### Context Compaction (`src/CodeGenNetta/Memory/ContextManager.cs`)

- **Tool Output Truncation:** Outputs exceeding `MaxToolOutputChars` (`12,000`) retain 65% head and ~35% tail with an omission marker so both opening errors and final summaries survive.
- **Atomic-Turn Compaction:** When estimated tokens (`ceil(chars / 4)`) exceed `MaxContextTokens` (`24,000`), `CompactIfNeededAsync` groups each `Assistant` message containing `ToolCalls` together with all immediately following `Tool` messages into atomic units (preventing orphaned tool results), retains all `Pinned` groups plus recent turns up to 65% of the budget (at least `6` messages), and summarizes evicted turns via the LLM (with an automatic deterministic extractive fallback if the LLM call fails or is absent).

---

## 6. Database-First Code Generation Pipeline

`MigrationPipeline.ExecuteAsync` executes an idempotent, resumable, checkpointed pipeline grounded in EF Core 8 database-first best practices for legacy SQL Server:

| Step | Action | Key Details |
|---|---|---|
| 1. `create_solution` | `dotnet new sln/mvc/xunit` | Creates `<Solution>.sln`, MVC app (`net8.0`), and xUnit test project (`<Solution>.Tests`) with project reference; rejects non-empty directory without `--force` |
| 2. `add_packages` | `dotnet add package --no-restore` + `dotnet restore` | Installs pinned `EF Core SqlServer/Tools/Design` `8.0.11`, `CodeGeneration.Design` `8.0.7`, `Swashbuckle.AspNetCore` `6.9.0`, plus test packages `EF Core InMemory` `8.0.11`, `Moq` `4.20.72`, `FluentAssertions` `6.12.2`, `Mvc.Testing` `8.0.11` |
| 3. `scaffold_dbcontext` | `dotnet ef dbcontext scaffold` | Connects using the supplied connection string verbatim; writes to `Models/` with `--context <Solution>Context --force --no-onconfiguring`, plus optional `--table`, `--data-annotations`, `--use-database-names` |
| 4. `analyze_models` | `ModelAnalyzer.AnalyzeAsync` | Skips `<Context>`, `ErrorViewModel`, and `*.partial.cs`; uses brace-depth scanning over `modelBuilder.Entity<T>(...)` (handling nested blocks such as `HasTrigger`) plus `[Key]`, `[PrimaryKey]`, `[Keyless]`, and `Id`/`<Entity>Id` conventions to separate keyed vs. keyless entities |
| 5. `enrich_models` | `ModelEnricher.EnrichModelsAsync` | For `public partial class` models, leaves `<Entity>.cs` untouched and generates `Models/<Entity>.Display.partial.cs` with `[ModelMetadataType(typeof(<Entity>DisplayMetadata))]` and Humanizer `[Display(Name = "...")]` attributes (preserved across `--force` re-scaffolding); falls back to inline enrichment for non-partial classes |
| 6. `configure_program` | `ConfigureProgramAndSettingsAsync` | Idempotently patches `Program.cs` (`GetConnectionString("DefaultConnection")`, `sqlOptions.UseCompatibilityLevel(level)`, Swagger), writes placeholder to `appsettings.json`, optionally writes real string to `appsettings.Development.json`, and generates a `README.md` with `dotnet user-secrets` & re-scaffold instructions |
| 7. `build_before_scaffold` | `dotnet build <Project>.csproj` | Compiles the project once before scaffolding (when keyed models exist) with `--disable-build-servers -p:UseSharedCompilation=false` |
| 8. `scaffold_mvc_controllers` | `dotnet aspnet-codegenerator --no-build controller` | Generates `<Entity>Controller.cs` + 5 Razor CRUD views (`Index`, `Details`, `Create`, `Edit`, `Delete`) per keyed entity; skips keyless entities and logs per-model warnings on failure |
| 9. `scaffold_api_controllers` | `dotnet aspnet-codegenerator --no-build controller -api -async` | Generates `Controllers/Api/<Entity>ApiController.cs` (`[ApiController]`, `ControllerBase`) unless `--skip-api` is set |
| 10. `update_layout` & `generate_controller_tests` | `Templates.BuildLayoutHtml` & `BuildControllerTest` | Writes responsive Bootstrap 5 sidebar + mobile nav (`_Layout.cshtml`) with `/swagger` link, and real EF Core `InMemory` controller tests (unique `Guid` DB per test) |
| 11. `verify_build` & `verify_tests` | `dotnet build` & `dotnet test --no-build` | Compiles the full solution (fails run on build error) and runs generated xUnit tests (records warnings if any generated test fails) |

---

## 7. Web Dashboard, REST API & Real-Time Streaming (`serve`)

Hosted by ASP.NET Core Kestrel Minimal API (`src/CodeGenNetta/Web/WebServer.cs`) on `http://0.0.0.0:$PORT` (default `8080`).

### HTTP Endpoints

| Method & Path | Description |
|---|---|
| `GET /` | Serves the single-page Google Material 3 pastel dashboard (`DashboardHtml.cs`) with `Cache-Control: no-store` |
| `GET /healthz` | Liveness/readiness JSON (`status`, `service`, `version`, `utc`) |
| `GET /api/status` | Active LLM provider/model, key presence flags (booleans only), OTLP flag, `defaultConnectionConfigured`, tool/run/memory counts, and 4 specialist summaries |
| `GET /api/doctor` | Live prerequisite check (`dotnet`, `dotnet-ef`, `dotnet-aspnet-codegenerator`) |
| `GET /api/tools` | Lists all 25 registered tools with risk levels, idempotency, and JSON Schemas |
| `GET /api/memory?q=&category=&limit=` | Lists or IDF-searches long-term memory entries |
| `POST /api/memory` | Adds a new memory entry (`category`, `content`, `scope`, `tags`) |
| `POST /api/memory/seed` | Seeds default SQL Server 2014 / EF Core 8 rules if the store is empty |
| `GET /api/runs?limit=` | Lists recent `RunReport` summaries with `downloadable` flags |
| `POST /api/runs` | Executes a migration (`migrate` or `agent`) and returns the JSON result, `connectionTarget`, `dryRun`, and `downloadUrl` |
| `POST /api/runs/stream` | Streams live Server-Sent Events (`text/event-stream`) via an unbounded `Channel<string>` with 15-second `: keepalive` comments (`started`, `progress`, `result`, `error` frames) |
| `GET /api/runs/{runId}` | Retrieves a single `RunReport` (supports `latest`) |
| `GET /api/runs/{runId}/trace` | Returns formatted ASCII span tree and raw JSON `SpanRecord` list |
| `GET /api/runs/{runId}/download` | Streams a `.zip` archive of the generated solution (excluding `bin/` and `obj/`) |
| `POST /mcp` | Stateless JSON-RPC 2.0 MCP endpoint (read-only unless `CODEGENNETTA_MCP_ALLOW_MUTATIONS=true`) |
| `GET /api/spec/md` | Downloads `CodeGenNetta-Agentic-Specification.md` (`text/markdown`) |
| `GET /api/spec/pdf` | Downloads `CodeGenNetta-Agentic-Specification.pdf` (`application/pdf`) |

### Web UI Highlights (`src/CodeGenNetta/Web/DashboardHtml.cs`)

- **Google Material 3 Pastel Theme:** Light `#F8FAFD` workspace canvas, crisp white elevated cards, 4-color Google pastel tonal accents (blue, green, amber, red, plus soft lavender), Google Fonts (`Google Sans`, `Roboto`, `Roboto Mono`), and pill-shaped Material 3 buttons.
- **Safe Connection-String Input & Default Demo DB Notice:** Uses CSS `-webkit-text-security: disc` on a `type="text"` input (with `type="password"` + `autocomplete="new-password"` fallback on Firefox) and `autocomplete="off"` to stop browser password managers from silently autofilling stale connection strings; provides **Show/Hide**, **Clear / Reset to Default**, and a live **`Will send → Server | Database`** preview (credentials never shown) with warnings for duplicate keys or local/`SQLEXPRESS`/Windows-auth targets. When `CODEGENNETTA_CONNECTION_STRING` is configured on the server and the input is blank, `/api/status` exposes only the redacted server and database names (`defaultConnectionServer`, `defaultConnectionDatabase`) and displays a clear pastel amber notice warning users that leaving the box blank generates the default app from the shared demo database rather than their own.
- **Smart Defaults & Live Feedback:** Auto-fills **Output Solution Name** from the entered or default demo database (e.g. `ProductsDB` → `ProductsDBApp`), defaults **Dry Run** unchecked for **Run Migration** (alongside the dedicated **Run Sample Dry-Run** button), enables **Write connection string to generated app (`appsettings.Development.json`)** by default for live web runs, offers **Data Annotations** and **Preserve DB Names** toggles, streams live per-step and per-controller progress via SSE, and displays explicit banners for dry runs, default-DB vs. custom-DB runs, partial/failed runs, and HTTP `502`/`503`/`504` gateway errors.
- **Hidden Footer Spec Links (Dark Link):** A background-matched (`var(--bg)`) link pair anchored at the bottom right of the application stays visually invisible (including after visiting or hovering) until highlighted/selected (or keyboard-focused), providing direct downloads for both the **MD** and **PDF** versions of this specification.

---

## 8. Security, Privacy & Guardrails

| Control | Component | Protection Provided |
|---|---|---|
| **Credential Redaction** | `SecretRedactor.cs` | Scrubs `Password`, `Pwd`, `User ID`, `UID`, `Access Token`, `SharedAccessKey`, `AccountKey`, `Secret`, `ApiKey`, `Bearer` tokens, `AIza...`, and `sk-...` prefixes across CLI output, LLM prompts/responses, logs, OTel spans, checkpoints, memories, SSE progress lines, and saved `RunReport`s |
| **Input Validation** | `InputValidator.cs` | Enforces valid C# identifiers (blocking reserved keywords and injection chars) for solution/model names, rejects null/newline chars in connection strings, parses quoted `key=value` pairs safely, and rejects duplicate distinct `Server` or `Database` entries |
| **Workspace Sandboxing** | `PathGuard.cs` | Canonicalizes paths with `Path.GetFullPath` and rejects relative traversal (`..`) and sibling-prefix escapes |
| **No Shell Injection** | `ProcessRunner.cs` | Invokes `dotnet` strictly via `ProcessStartInfo.ArgumentList` (`UseShellExecute = false`), with timeouts and `process.Kill(entireProcessTree: true)` |
| **Generated App Hygiene** | `MigrationPipeline.cs` | Never writes credentials into generated `Program.cs`, `appsettings.json` (uses a SQL-auth placeholder with no `Trusted_Connection=True`), or `README.md`; emits a `.gitignore` excluding `appsettings.Development.json` and optionally writes the active connection string into `appsettings.Development.json` (default on for live web runs; opt-in via `--write-dev-connection-string` in CLI) |
| **HTTP Security Headers** | `WebServer.cs` | Sets `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, and `Content-Security-Policy` (allowing `fonts.googleapis.com` / `fonts.gstatic.com` only for fonts/styles) |
| **API & Cloud Access** | `WebServer.cs` + Cloud Run IAP | Optional constant-time (`CryptographicOperations.FixedTimeEquals`) `CODEGENNETTA_API_TOKEN` auth on `/api/*` and `/mcp`; Cloud Run deployed with `--no-allow-unauthenticated` behind native IAP with domain-scoped `allowedDomainsSettings` |
| **Ephemeral Cleanup** | `WebServer.cs` | Deletes `bin/` and `obj/` after each run and retains only the 3 newest run folders in `/tmp/.codegennetta/runs` to protect Cloud Run RAM |

---

## 9. Observability, Tracing & Cost Accounting

- **OpenTelemetry Spans (`Telemetry.ActivitySource`):** `agent.run`, `agent.turn`, `agent.delegate`, `agent.compact`, `agent.reflect`, `llm.complete`, `tool.execute`, `pipeline.migrate`, `pipeline.step.*`. Tagged with `agent.run_id` (plus baggage), `gen_ai.system`, `gen_ai.request.model`, `gen_ai.response.model`, `gen_ai.usage.input_tokens`, `gen_ai.usage.output_tokens`, `gen_ai.tool.name`, `llm.routing.*` (`enabled`, `tier`, `task_kind`, `complexity_score`, `reason`, `escalated`, `downgraded`, `fallback_used`, `fallback_from`), `tool.risk_level`, `tool.idempotent`, and `tool.success`.
- **OpenTelemetry Metrics (`Telemetry.Meter` — 12 instruments):**
  - Counters: `codegennetta.agent.runs`, `codegennetta.agent.turns`, `codegennetta.llm.calls`, `codegennetta.llm.routings`, `gen_ai.client.token.usage.input` (`{token}`), `gen_ai.client.token.usage.output` (`{token}`), `codegennetta.tool.calls`, `codegennetta.context.compactions`, `codegennetta.agent.delegations`, `codegennetta.guardrail.blocks`.
  - Histograms: `gen_ai.client.operation.duration` (`ms`), `codegennetta.tool.duration` (`ms`).
- **Exporters:** Optional OTLP (`OTEL_EXPORTER_OTLP_ENDPOINT`) plus always-on zero-infra `JsonlTraceExporter` writing redacted `SpanRecord` lines to `.codegennetta/traces/<runId>.jsonl` (filtered by `agent.run_id` and viewable via `trace latest` or the dashboard **Runs & Traces** tab).
- **Offline Per-Model Cost Estimation (`Telemetry.EstimateCostUsd`):** Summed per actual routed model inside `RunReport.ModelUsage` (alongside `RunReport.RoutingDecisions`, `ModelEscalations`, `ModelDowngrades`, and `ModelFallbacks`). Approximate USD per 1M tokens: `gemini-2.5-flash-lite` ($0.10 / $0.40), `gemini-2.5-flash` ($0.15 / $0.60), `gemini-2.5-pro` ($1.25 / $10.00), `gemini-2.0-flash-lite` ($0.075 / $0.30), `gemini-2.0-flash` ($0.10 / $0.40), `gpt-4.1-nano` ($0.10 / $0.40), `gpt-4.1-mini` ($0.40 / $1.60), `gpt-4.1` ($2.00 / $8.00), `gpt-4o-mini` ($0.15 / $0.60), `gpt-4o` ($2.50 / $10.00), default ($0.50 / $1.50).
- **Structured Logging:** `--json-logs` / `JsonLogs: true` emits single-line ISO-8601 JSON logs; MCP stdio mode routes all logs to `stderr`.

---

## 10. Infrastructure, Configuration & CI/CD

### Configuration & Environment Variables

| Variable / Setting | Default | Description |
|---|---|---|
| `GEMINI_API_KEY` | *(unset)* | API key for Google Gemini (enables autonomous `agent` mode) |
| `OPENAI_API_KEY` | *(unset)* | API key for OpenAI or OpenAI-compatible Chat Completions endpoint |
| `CODEGENNETTA_CONNECTION_STRING` | *(unset)* | Optional server-side fallback / default demo connection string when omitted from CLI, API, or web UI (stored in env/Secret Manager, never committed; UI shows only redacted server/database) |
| `CODEGENNETTA_API_TOKEN` | *(unset)* | Optional bearer / `X-Api-Key` token protecting `/api/*` and `/mcp` |
| `CODEGENNETTA_MCP_ALLOW_MUTATIONS` | `false` | Set `true` to allow mutating/destructive tools via `POST /mcp` |
| `CODEGENNETTA_MAX_CONCURRENT_RUNS` | `1` | Max simultaneous migration runs per container instance (`1`–`4`) |
| `CODEGENNETTA_CodeGenNetta__StateDirectory` | `.codegennetta` (`/tmp/.codegennetta` in Docker) | Storage root for memory, checkpoints, traces, reports, and run outputs |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | *(unset)* | Optional OTLP trace & metric collector endpoint |
| `PORT` | `8080` | HTTP listen port for `serve` |

Default `AgentOptions` (`appsettings.json`): `Provider=auto`, `GeminiModel=gemini-2.5-flash`, `OpenAiModel=gpt-4o-mini`, `MaxTurns=30`, `MaxSpecialistTurns=10`, `MaxTokenBudget=120000`, `MaxContextTokens=24000`, `MaxToolOutputChars=12000`, `MaxIdenticalFailures=3`, `MaxDelegationDepth=2`, `CommandTimeoutSeconds=300`, `LlmTimeoutSeconds=90`, `MaxRetries=3`, `DefaultCompatibilityLevel=120`, `MaxParallelScaffolds=1`, `EnableReflection=true`.

### Container & Google Cloud Run Deployment

- **Multi-Stage `Dockerfile`:** Builds and publishes `CodeGenNetta` (`Release`) using `mcr.microsoft.com/dotnet/sdk:8.0`, then uses `dotnet/sdk:8.0` at runtime (required to invoke `dotnet new/ef/build/test/aspnet-codegenerator`). Installs `dotnet-ef` `8.0.11` and `dotnet-aspnet-codegenerator` `8.0.7`, copies `docs/` specification files into `/app/docs/`, sets `MSBUILDDISABLENODEREUSE=1`, `DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1`, and `DOTNET_gcServer=0` to cap memory growth, and **pre-warms all 9 pinned NuGet packages and templates into the read-only image layer** so they consume zero runtime RAM on Cloud Run.
- **Terraform IaC (`infra/terraform/`):** Declarative Terraform (`>= 1.6.0`, `hashicorp/google >= 6.45, < 8.0`) with commented GCS remote-state backend, typed/validated variables, and zero hardcoded secrets (`*.tfvars` and `*.tfstate*` git-ignored; `infra/` excluded from `.dockerignore`). Provisions required GCP APIs, an Artifact Registry Docker repository with cleanup policies (retains 10 newest versions, deletes untagged images older than 7 days), a dedicated `<service>-runner` service account (logging/monitoring/trace roles + secret-scoped `roles/secretmanager.secretAccessor`), Secret Manager secret shells (values added out-of-band), the Cloud Run v2 `gen2` service (`8 GiB` / `4 vCPU` / `1800s` / `/healthz` startup & liveness probes / 3-tier routing env vars / Secret Manager env refs), and private IAM + native IAP (`iap_enabled`, `google_iap_web_cloud_run_service_iam_member`, no `allUsers`).
- **Cloud Run Production Profile (`mishproject1968`, `us-central1`):** `gen2` execution environment, `8 GiB` memory, `4 vCPU`, `1800s` request timeout, `minScale=0`, `maxScale=3`, `cpu-throttling=true` (request-based billing), `--no-allow-unauthenticated`, protected by native **Identity-Aware Proxy (IAP)** with service-scoped `allowedDomainsSettings` and `roles/iap.httpsResourceAccessor`.

### GitHub Actions CI (`.github/workflows/ci.yml`)

Triggered on `push` / `pull_request` to `main`/`master` and `workflow_dispatch`, with `permissions: contents: read` and Node 24 actions (`actions/checkout@v6`, `actions/setup-dotnet@v5`, `actions/upload-artifact@v6`, `docker/setup-buildx-action@v4`, `docker/build-push-action@v7`):

1. **`Build, Test & Agent Evals` (`ubuntu-latest` & `windows-latest`):** `dotnet restore` (with NuGet audit), `dotnet tool restore`, `dotnet build -c Release --no-restore`, `dotnet test` with Cobertura coverage, minimum line-coverage gate (`>= 70%` on Ubuntu), live MCP stdio `initialize` handshake verification, 13-case `CodeGenNetta.Evals` benchmark, and artifact upload.
2. **`Terraform Format & Validate` (`ubuntu-latest`):** Runs `terraform fmt -check -recursive -diff`, `terraform init -backend=false -input=false`, and `terraform validate -no-color` under `infra/terraform/`.
3. **`Docker Build & Smoke Run` (`ubuntu-latest`, depends on matrix):** Builds `codegennetta:ci` via Buildx with GHA caching, then runs live smoke tests for `version`, `doctor`, `aspnet-codegenerator -h` (`--no-build`), `memory seed/search`, `migrate --dry-run`, `history`, `trace latest`, `mcp initialize`, and the `serve` HTTP server (`/healthz`, `/api/tools`, `/api/spec/md`, `/api/spec/pdf`, `POST /api/runs/stream`, and `POST /mcp`).

---

## 11. Testing & Agent Evaluation Suite

- **Unit & Integration Tests (`tests/CodeGenNetta.Tests`):** **55 xUnit test cases** (45 `[Fact]` + 10 `[InlineData]` rows) across 10 files (`SecurityTests`, `InfrastructureTests`, `ModelAndTemplateTests`, `MemoryAndContextTests`, `LlmClientTests`, `ModelRouterTests`, `ToolAndMcpTests`, `MigrationPipelineTests`, `MigrationAgentTests`, and `CliAndProgramTests`).
- **Offline Golden-Trajectory Evals (`evals/CodeGenNetta.Evals` — 13 cases):**

| ID | Rubric Category | Scenario |
|---|---|---|
| `E01` | Orchestration & Logic | Happy-path plan, parallel read-only inspect, analyze, scaffold, build & test |
| `E02` | Orchestration & Logic | Multi-agent delegation to `build_repair` fixes `CS1513` and re-verifies |
| `E03` | Orchestration & Logic | Keyless entity detection skips `HasNoKey` views during CRUD scaffolding |
| `E04` | Orchestration & Logic | Stuck-loop detection halts identical repeated failing tool calls |
| `E05` | Orchestration & Logic | Token budget guardrail terminates run cleanly before overspending |
| `E06` | Tool & Interface Design | Strict JSON schema validation catches malformed args and allows self-correction |
| `E07` | Tool & Interface Design | `PathGuard` blocks directory traversal outside workspace root |
| `E08` | Tool & Interface Design | HITL approval denial blocks destructive `delete_file` safely |
| `E09` | Tool & Interface Design | MCP JSON-RPC 2.0 server lifecycle (`initialize`, tools, resources, prompts) |
| `E10` | Context & Memory | Cross-session semantic memory recall injects learned database note |
| `E11` | Context & Memory | Context compaction evicts old turns while keeping pinned goal & tool pairs |
| `E12` | Observability & Tracing | Secret redaction scrubs passwords across prompts, traces, checkpoints & reports |
| `E13` | Orchestration & Logic | Dynamic model routing selects `Fast`/`Balanced`/`Reasoning` by complexity and escalates on failure |

---

## 12. Agent Assessor Rubric Alignment (Max 95 Points)

| Criterion | Status | Primary Evidence in Repository |
|---|---|---|
| **Tool & Interface Design** | **Met** | 25 typed tools, runtime `ToolArgumentValidator`, `ReadOnly`/`Mutating`/`Destructive` tiers, `IApprovalGate`, `PathGuard`, `InputValidator`, `ArgumentList` execution, MCP `2024-11-05` server (stdio + HTTP, 24 tools + annotations + 2 resources + 2 prompts), `E06`–`E09` |
| **Context & Memory** | **Met** | 3-tier `JsonMemoryStore` (working/episodic/semantic), 6 seeded SQL 2014 rules, IDF/tag/scope/recency ranking, atomic checkpoints + `--resume`, atomic-turn-preserving compaction with LLM/extractive fallback, head/tail tool output truncation, `E10`–`E11` |
| **Orchestration & Logic** | **Met** | Supervisor + 4 least-privilege specialists, **dynamic 3-tier complexity-based model routing** (`ComplexityModelRouter` with escalation, budget downgrade, and HTTP fallback), persisted `MigrationPlan`, hybrid parallel/sequential dispatch, stuck-loop/budget/depth/timeout guardrails, provider-agnostic Gemini + OpenAI clients with retry, post-run reflection, deterministic `migrate` fallback, `E01`–`E05` & `E13` |
| **Observability & Tracing** | **Met** | OpenTelemetry `ActivitySource` + 12 `Meter` instruments + GenAI & `llm.routing.*` tags, optional OTLP export, zero-infra `JsonlTraceExporter`, ASCII trace tree viewer, structured `RunReport` with per-model USD cost & routing breakdown, `--json-logs`, SSE live streaming, `SecretRedactor`, `E12` |
| **Infrastructure & CI/CD** | **Met** | Clean 3-project `.NET 8` solution (`TreatWarningsAsErrors`), pinned SDK/tools, multi-stage `Dockerfile` with pre-warmed NuGet cache, **Terraform IaC** (`infra/terraform/` for Cloud Run v2, IAP, Artifact Registry, Secret Manager, least-privilege IAM), Cloud Run `gen2` + IAP deployment, cross-platform GitHub Actions CI with coverage floor, Terraform validation, 13-case evals, MCP handshake, and live Docker smoke checks |

### Known Limitations & Future Enhancements
- **Ephemeral Cloud Run storage:** Runs, memories, and traces are stored in `/tmp/.codegennetta` unless mounted to persistent storage (e.g., Cloud Storage FUSE / Firestore / Cloud SQL).
- **Network reachability:** Cloud Run migrations require a network-reachable SQL Server with SQL authentication (or Cloud SQL / VPC connector); local `SQLEXPRESS` / Windows Auth (`Trusted_Connection=True`) must be run locally via CLI or Docker.
- **Composite primary keys & microservices:** Single-project MVC + API generation is standard; composite-key views/tables that `aspnet-codegenerator` cannot scaffold automatically are surfaced as per-model warnings, and splitting APIs into separate per-entity microservice projects remains a manual post-generation step.
