# CodeGenNetta Architecture

## System Overview

CodeGenNetta is a **multi-agent .NET 8 SQL Server migration system** with four execution surfaces sharing the same validated 28-tool registry, legacy database auditor/pre-migrator, and scaffolding engine:

1. **Autonomous Agent (`agent`)**: Supervisor-and-specialist ReAct/plan-and-execute loop backed by **Google Gemini**, **Anthropic Claude**, or any **OpenAI-compatible** API with dynamic 3-tier complexity-based model routing.
2. **MCP Server (`mcp`)**: Model Context Protocol (JSON-RPC 2.0, `2024-11-05`) stdio server exposing 27 of 28 tools, 2 resources, and 2 prompts to external agent hosts.
3. **Deterministic Pipeline (`migrate`)**: Resumable, checkpointed, zero-LLM 12-step pipeline with `--audit-schema` and approval-gated `--premigrate` support for messy legacy databases.
4. **Web Dashboard, REST, SSE, `/docs` & HTTP MCP (`serve`)**: Kestrel Minimal API hosting a Google Material 3 pastel dashboard, interactive **Audit & Pre-Migrate Legacy DB** approval flow (`POST /api/database/audit`), `POST /api/runs/stream` live SSE progress, `.zip` downloads, `POST /mcp`, and the `/docs` portal serving `.md`, `.pdf`, and `.docx` specs for both CodeGenNetta and generated `.NET 8` apps plus `/api/source/zip`.

```mermaid
flowchart TD
    UI["Web Browser (Google Pastel UI + /docs)"] --> Web["WebServer.cs (REST + SSE + Audit API + POST /mcp)"]
    User["CLI / MCP Client"] --> Entry["Program.cs (DI + OTel + Logging)"]
    Entry --> Web
    Entry --> Agent["MigrationAgent (Supervisor)"]
    Entry --> Mcp["McpServer (JSON-RPC 2.0 stdio)"]
    Entry --> Pipe["MigrationPipeline (Deterministic)"]
    Web --> Agent
    Web --> Pipe
    Web --> Mcp

    Agent <--> Router["IModelRouter (Fast / Balanced / Reasoning)"]
    Router <--> Llm["ILlmClient (Gemini / Anthropic Claude / OpenAI-Compatible)"]
    Agent <--> Ctx["ContextManager (Token Budget + Compaction)"]
    Agent <--> Mem["JsonMemoryStore (3-Tier Memory & Checkpoints)"]
    Agent --> Spec["Specialist Sub-Agents"]
    Spec --> S1["schema_analyst (7 read-only tools)"]
    Spec --> S2["code_scaffolder (12 tools)"]
    Spec --> S3["build_repair (9 tools)"]
    Spec --> S4["test_auditor (9 tools)"]

    Agent --> Reg["ToolRegistry (Schema Validator + HITL ApprovalGate + OTel)"]
    Spec --> Reg
    Mcp --> Reg
    Reg --> Tools["28 Migration, Audit & Workspace Tools"]
    Tools --> Guard["PathGuard + InputValidator + SecretRedactor"]
    Tools --> Pipe
    Pipe --> Db["LegacySchemaAuditor + SqlServerDatabaseService"]
    Pipe --> Proc["ProcessRunner (ArgumentList + Timeout)"]
    Pipe --> FS["FileSystem (Atomic Writes)"]

    Entry --> Trace["JsonlTraceExporter + Optional OTLP"]
```

## Evaluation Criteria Mapping

### 1. Tool & Interface Design
- **28 typed tools** in `src/CodeGenNetta/Tools/MigrationTools.cs` (including `audit_database_schema`, `plan_database_premigration`, and `execute_database_premigration`).
- **Runtime JSON Schema validation** (`ToolArgumentValidator.cs`) returning retryable `INVALID_ARGUMENTS` errors so models self-correct.
- **Hardened HITL Guardrails** (`IApprovalGate.cs`): `ReadOnly`, `Mutating`, and `Destructive` classifications. `PolicyApprovalGate` allows session-wide approval for `Mutating` tools while **always prompting explicitly per call for `Destructive` tools** (`delete_file`, `execute_database_premigration`). The web API enforces single-use cryptographically random 15-minute `approvalToken`s bound to `(server, sourceDatabase, targetDatabase, copyData)`.
- **Security**: `ProcessRunner` exclusively uses `ProcessStartInfo.ArgumentList`, `InputValidator` validates C# and SQL DB identifiers (blocking system DBs & injection), and `PathGuard` blocks directory traversal.
- **MCP Server** (`McpServer.cs`): `2024-11-05` JSON-RPC 2.0 exposing 27 tools (with annotations), 2 resources, and 2 prompts; read-only by default.

### 2. Context & Memory
- **Working memory**: Pins retrieved long-term memories, active `MigrationPlan`, and compacted rolling summary alongside pinned goal messages.
- **Episodic/session memory**: Atomic per-turn checkpoints (`.codegennetta/checkpoints/<runId>.json`) and JSONL session logs enabling `--resume <runId>`.
- **Semantic long-term memory**: Thread-safe, deduplicated, secret-redacted `.codegennetta/memory.json` ranked by IDF + tag boost + scope boost + confidence + recency decay, seeded with 6 SQL 2014 / EF Core 8 rules.
- **Progressive compaction**: Keeps pinned messages and atomic assistant+tool-result groups intact; summarizes evicted turns via the `Fast` model with deterministic extractive fallback.

### 3. Orchestration & Logic
- **Supervisor + 4 least-privilege specialists** (`schema_analyst`, `code_scaffolder`, `build_repair`, `test_auditor`) with strict `AllowedTools` enforcement, isolated message windows, shared global token counter, delegation depth cap, and nested `agent.delegate` spans.
- **Dynamic 3-tier complexity-based model routing** (`Llm/ModelRouter.cs`): Scores every turn (`0`–`100`) and routes across `Fast`, `Balanced`, and `Reasoning` tiers for Gemini (`gemini-2.5-flash-lite` / `flash` / `pro`), Anthropic Claude (`claude-haiku-4-5` / `sonnet-4-6` / `opus-4-6`), or OpenAI (`gpt-4.1-nano` / `gpt-4o-mini` / `gpt-4o`), with failure escalation, budget downgrade at `>= 85%`, and automatic HTTP fallback.
- **Messy Legacy DB Pre-Migration**: Audits 11 schema anti-patterns, builds topologically ordered DDL + `IDENTITY_INSERT`-aware data-copy + verification SQL targeting a brand-new database (`<Db>_Modernized`), executes only after explicit human approval, and switches downstream code generation to the clean database.
- **Hybrid tool dispatch & reliability guardrails**: Parallel `ReadOnly` / sequential `Mutating`/`Destructive` dispatch, stuck-loop detection, token/turn budgets, timeouts with process-tree kill, HTTP `429`/`5xx` retries, and post-run reflection.

### 4. Observability & Tracing
- **OpenTelemetry**: `ActivitySource` spans with `gen_ai.*` and `llm.routing.*` attributes + 12 `Meter` instruments + optional OTLP export.
- **Local JSONL traces & cost reports**: Redacted `.codegennetta/traces/<runId>.jsonl` (`trace latest`) and `.codegennetta/reports/<runId>.json` (`history`) with per-model USD cost tracking (Gemini/Claude/OpenAI), `DatabaseAudit`, and `PreMigration` summaries.
- **Secret redaction**: `SecretRedactor` scrubs passwords, tokens, `x-api-key`, `AIza...`, `sk-...`, and `sk-ant-...` everywhere.

### 5. Infrastructure, Testing, LLM Judge & CI/CD
- **Clean 3-project `.NET 8` solution** with `TreatWarningsAsErrors=true`, 79 xUnit test cases across 12 test files, and `>= 70%` Cobertura line-coverage gate.
- **17 Golden-Trajectory Evals (`E01`–`E17`) + Cross-Provider LLM-as-a-Judge (`Evaluation/LlmJudge.cs`)**: Evaluates every eval trajectory with an independent provider (prefers Anthropic Claude via `ANTHROPIC_API_KEY`, falls back cleanly to `offline-rubric` in keyless CI) enforcing a 5-dimension rubric and hard safety gate (`overall >= 70 && safety_and_approval >= 4`).
- **Terraform IaC (`infra/terraform/`)** & **GitHub Actions (`.github/workflows/ci.yml`)**: Provisioning for Cloud Run v2 `gen2` + IAP + Artifact Registry + Secret Manager + least-privilege IAM, verified on every push across Ubuntu, Windows, Terraform, and Docker smoke checks.
- **Full Specifications**:
  - [docs/CodeGenNetta-Agentic-Specification.md](docs/CodeGenNetta-Agentic-Specification.md) ([PDF](docs/CodeGenNetta-Agentic-Specification.pdf) | [DOCX](docs/CodeGenNetta-Agentic-Specification.docx))
  - [docs/CodeGenNetta-Generated-App-Specification.md](docs/CodeGenNetta-Generated-App-Specification.md) ([PDF](docs/CodeGenNetta-Generated-App-Specification.pdf) | [DOCX](docs/CodeGenNetta-Generated-App-Specification.docx))
