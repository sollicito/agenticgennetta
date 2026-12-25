# CodeGenNetta Architecture

## System Overview

CodeGenNetta is a **multi-agent .NET 8 SQL Server migration system** with four execution surfaces sharing the same validated tool registry and scaffolding engine:

1. **Autonomous Agent (`agent`)**: A supervisor-and-specialist ReAct/plan-and-execute loop backed by Google Gemini or any OpenAI-compatible Chat Completions API.
2. **MCP Server (`mcp`)**: A Model Context Protocol (JSON-RPC 2.0, `2024-11-05`) stdio server exposing 24 of 25 tools, 2 resources, and 2 prompts to external agent hosts (Antigravity, Claude Desktop, VS Code, Cursor).
3. **Deterministic Pipeline (`migrate`)**: A resumable, checkpointed, zero-LLM 11-step pipeline for CI/batch runs or offline `--fallback` execution (with single-build `--no-build` controller scaffolding).
4. **Web Dashboard, REST, SSE & HTTP MCP (`serve`)**: A Kestrel Minimal API hosting a Google Material 3 pastel dashboard, `POST /api/runs/stream` live progress via Server-Sent Events, `.zip` downloads, `POST /mcp`, and downloadable Markdown/PDF specifications (`/api/spec/md`, `/api/spec/pdf`).

```mermaid
flowchart TD
    UI["Web Browser (Google Pastel UI)"] --> Web["WebServer.cs (REST + SSE + POST /mcp)"]
    User["CLI / MCP Client"] --> Entry["Program.cs (DI + OTel + Logging)"]
    Entry --> Web
    Entry --> Agent["MigrationAgent (Supervisor)"]
    Entry --> Mcp["McpServer (JSON-RPC 2.0 stdio)"]
    Entry --> Pipe["MigrationPipeline (Deterministic)"]
    Web --> Agent
    Web --> Pipe
    Web --> Mcp

    Agent <--> Router["IModelRouter (Fast / Balanced / Reasoning)"]
    Router <--> Llm["ILlmClient (Gemini / OpenAI-Compatible)"]
    Agent <--> Ctx["ContextManager (Token Budget + Compaction)"]
    Agent <--> Mem["JsonMemoryStore (3-Tier Memory & Checkpoints)"]
    Agent --> Spec["Specialist Sub-Agents"]
    Spec --> S1["schema_analyst (read-only)"]
    Spec --> S2["code_scaffolder"]
    Spec --> S3["build_repair"]
    Spec --> S4["test_auditor"]

    Agent --> Reg["ToolRegistry (Schema Validator + ApprovalGate + OTel)"]
    Spec --> Reg
    Mcp --> Reg
    Reg --> Tools["25 Migration & Workspace Tools"]
    Tools --> Guard["PathGuard + InputValidator + SecretRedactor"]
    Tools --> Pipe
    Pipe --> Proc["ProcessRunner (ArgumentList + Timeout)"]
    Pipe --> FS["FileSystem (Atomic Writes)"]

    Entry --> Trace["JsonlTraceExporter + Optional OTLP"]
```

## Evaluation Criteria Mapping

### 1. Tool & Interface Design
- **25 typed tools** in `src/CodeGenNetta/Tools/MigrationTools.cs` (prerequisites, workspace inspection, planning, scaffolding, model analysis/enrichment, `Program.cs` wiring, build/test, file read/search/patch/write/delete, memory search/save, specialist delegation).
- **Runtime JSON Schema validation** (`ToolArgumentValidator.cs`) checks `type`, `required`, `additionalProperties`, `enum`, `minLength`/`maxLength`, `minimum`/`maximum`, `pattern`, and `items`, returning retryable structured errors (`INVALID_ARGUMENTS`) so models self-correct.
- **Risk tiers & HITL guardrails** (`IApprovalGate.cs`): `ReadOnly`, `Mutating`, and `Destructive` classifications with `PolicyApprovalGate` (auto-approves read-only, prompts once or per-session via `ConsoleApprovalGate`, or `--auto-approve`). `mcp` mode defaults to read-only (`DenyMutatingGate`) unless `--auto-approve` is explicitly supplied.
- **Security**: `ProcessRunner` exclusively uses `ProcessStartInfo.ArgumentList` (no shell interpolation), `InputValidator` rejects invalid C# identifiers/keywords/newlines, and `PathGuard` blocks relative and sibling-prefix directory traversal.
- **MCP Server** (`McpServer.cs`): implements `initialize`, `notifications/initialized`, `ping`, `tools/list` (with `readOnlyHint`/`destructiveHint`/`idempotentHint` annotations), `tools/call`, `resources/list`, `resources/read` (`codegennetta://memories`, `codegennetta://reports/latest`), `prompts/list`, and `prompts/get`. Logs redirect strictly to `stderr`.

### 2. Context & Memory
- **Working memory**: `ContextManager.BuildDynamicSystemPrompt` pins retrieved long-term memories, the active `MigrationPlan`, and any compacted rolling summary alongside pinned initial goal messages.
- **Episodic/session memory**: Per-turn checkpoints (`.codegennetta/checkpoints/<runId>.json`) and JSONL session events (`.codegennetta/sessions/<runId>.jsonl`) enable `--resume <runId>` recovery for both `agent` and `migrate`.
- **Semantic long-term memory**: `JsonMemoryStore` stores deduplicated, secret-redacted entries (`.codegennetta/memory.json`) ranked by IDF-weighted term overlap, tag boost, database scope boost, confidence, and recency decay, seeded with 6 SQL Server 2014 / EF Core 8 migration rules.
- **Progressive compaction**: When estimated tokens exceed `MaxContextTokens`, `ContextManager.CompactIfNeededAsync` keeps pinned messages and recent atomic assistant+tool-result groups (never producing orphaned `tool` messages), summarizing evicted turns via the LLM with an extractive fallback. Oversized tool outputs are truncated preserving head and tail.

### 3. Orchestration & Logic
- **Supervisor + 4 scoped specialists** (`AgentModels.cs`, `MigrationAgent.cs`): `schema_analyst` (read-only, `Balanced`), `code_scaffolder` (`Fast`), `build_repair` (`Reasoning`), and `test_auditor` (`Balanced`), each with a strict `AllowedTools` allow-list, isolated message window, shared global token counter, delegation depth cap (`MaxDelegationDepth`), and nested `agent.delegate` trace span.
- **Dynamic complexity-based model routing** (`Llm/ModelRouter.cs`, `LlmClientFactory.TryCreateRouter`): Every LLM call is scored (`0`–`100`) by `ComplexityModelRouter` across task kind (`Planning`, `BuildRepair`, `Analysis`, `TestAudit`, `Scaffolding`, `Execution`, `Compaction`, `Reflection`), active-plan state, failure streaks, context window ratio, scoped entity count, tool count, and diagnostic keywords, routing to `Fast` (`gemini-2.5-flash-lite` / `gpt-4.1-nano`), `Balanced` (`gemini-2.5-flash` / `gpt-4o-mini`), or `Reasoning` (`gemini-2.5-pro` / `gpt-4o`). Supports automatic failure escalation, budget-aware downgrade at `>= 85%` token usage (except `BuildRepair`), automatic fallback to the balanced model on `HttpRequestException`, explicit `--model` pinning / `--no-model-routing`, and per-model cost/usage tracking.
- **Hybrid tool dispatch**: Batches containing only `ReadOnly` tools run concurrently via `Task.WhenAll`; batches with any `Mutating`/`Destructive` tool run sequentially in order.
- **Reliability guardrails**: `MaxTurns`, `MaxTokenBudget`, `MaxIdenticalFailures` stuck-loop detection (with a reflection nudge before halting), `CancellationToken` (`Ctrl+C`), per-command timeouts with process-tree kill, transient retries with exponential backoff (NuGet & HTTP `429`/`5xx`), and post-run best-effort reflection (`RunReflectionAsync`) to persist novel lessons.
- **Keyless entity & partial-class awareness**: `ModelAnalyzer` brace-depth scans `OnModelCreating` (handling nested blocks such as `HasTrigger`), recognizes `[Key]`/`[PrimaryKey]`/`[Keyless]`, and skips `*.partial.cs` so views and keyless tables are warned and skipped instead of crashing `aspnet-codegenerator`. `ModelEnricher` emits `[Display]` labels into `Models/<Entity>.Display.partial.cs` (`[ModelMetadataType]`) so `--force` re-scaffolding preserves them.

### 4. Observability & Tracing
- **OpenTelemetry** (`Telemetry.cs`, `Program.cs`): `ActivitySource` (`agent.run`, `agent.turn`, `agent.delegate`, `agent.compact`, `agent.reflect`, `llm.complete`, `tool.execute`, `pipeline.migrate`, `pipeline.step.*`) with GenAI semantic tags (`gen_ai.system`, `gen_ai.request.model`, `gen_ai.usage.input_tokens`, `gen_ai.usage.output_tokens`, `gen_ai.tool.name`) and `Meter` counters/histograms. Exports over OTLP whenever `OTEL_EXPORTER_OTLP_ENDPOINT` is set.
- **Zero-infra local traces**: `JsonlTraceExporter` persists every span (with redacted attributes) to `.codegennetta/traces/<runId>.jsonl`, viewable with `codegennetta trace [runId|latest]`.
- **Audit reports & cost tracking**: Every run writes `.codegennetta/reports/<runId>.json` (viewable via `codegennetta history`) with duration, turns, token usage, estimated USD cost, tool failure count, delegations, compactions, and guardrail blocks.
- **Secret redaction**: `SecretRedactor` scrubs `Password`, `Pwd`, `User ID`, `UID`, `Access Token`, `SharedAccessKey`, `AccountKey`, `Bearer` tokens, and `AIza...`/`sk-...` prefixes across subprocess results, logs, traces, checkpoints, memories, and reports. Raw connection strings are never placed in LLM prompts or generated `Program.cs`.

### 5. Infrastructure & CI/CD
- **Clean 3-project solution**: `src/CodeGenNetta`, `tests/CodeGenNetta.Tests`, and `evals/CodeGenNetta.Evals` with `TreatWarningsAsErrors=true` on production and eval projects.
- **Reproducible tooling**: `global.json` (`.NET 8+`, prereleases disabled), `.config/dotnet-tools.json` (`dotnet-ef` 8.0.11, `dotnet-aspnet-codegenerator` 8.0.7), `appsettings.json`, `.editorconfig`, `.gitignore`, and multi-stage `Dockerfile`.
- **Infrastructure as Code** (`infra/terraform/`): Declarative Terraform (`versions.tf`, `variables.tf`, `main.tf`, `outputs.tf`, `terraform.tfvars.example`, `README.md`) provisioning GCP APIs, Artifact Registry (with cleanup policies), a dedicated least-privilege runtime service account, Secret Manager secret shells + secret-scoped IAM (values populated out-of-band), Cloud Run v2 (`gen2`, `8Gi`/`4` vCPU/`1800s`, `/healthz` probes, 3-tier routing env vars), and native IAP access bindings (no `allUsers`).
- **GitHub Actions** (`.github/workflows/ci.yml`): Cross-platform (`ubuntu-latest` + `windows-latest`) restore, build, xUnit tests with Cobertura coverage (`>= 70%` gate on Ubuntu), 13-case agent eval suite, live MCP stdio `initialize` handshake verification, `Terraform Format & Validate` (`fmt -check`, `init -backend=false`, `validate`), artifact upload, and multi-stage Docker build (with pre-warmed NuGet cache) + live container smoke tests.
- **Full specification**: See [docs/CodeGenNetta-Agentic-Specification.md](docs/CodeGenNetta-Agentic-Specification.md) and [docs/CodeGenNetta-Agentic-Specification.pdf](docs/CodeGenNetta-Agentic-Specification.pdf).
