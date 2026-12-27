# CodeGenNetta

An **autonomous .NET 8 SQL Server migration agent**, **legacy database auditor & HITL-approved pre-migrator**, **MCP (Model Context Protocol) server**, and **resumable deterministic CLI** that modernizes legacy and poorly designed SQL Server databases (including SQL Server 2014 / compatibility level 120) into secure, compilable, tested .NET 8 ASP.NET Core MVC + REST API solutions.

## Key Capabilities

- **Messy & Legacy Database Resilience (Audit + Approval-Gated Pre-Migration)**: Introspects live SQL Server schemas (`Microsoft.Data.SqlClient 7.1.2`) across **11 anti-patterns** (keyless heaps, composite primary keys, `text`/`ntext`/`image`/`money`/`datetime`/`timestamp`, EF-incompatible `sql_variant`/`hierarchyid`/`geometry`/`geography`, spaces/reserved keywords in names, cross-schema collisions, cascade cycles, wide tables, missing FK candidates, and compatibility `< 120`). Generates reviewable `PreMigrationPlan/` SQL scripts (`01_create_schema.sql`, `02_copy_data.sql`, `03_verify_counts.sql`, `migration-plan.md`) to migrate into a **brand-new modernized staging database** (`<Db>_Modernized`) — leaving the original database untouched and **strictly requiring explicit human approval** across CLI, Web UI, and Agent modes before executing.
- **Multi-Agent Orchestration & Dynamic 3-Tier Model Routing (`agent`)**: Supervisor agent with explicit persisted planning (`record_plan` / `update_plan_step`), 4 least-privilege specialist sub-agents (`schema_analyst`, `code_scaffolder`, `build_repair`, `test_auditor`), **dynamic 3-tier complexity-based model routing** (`ComplexityModelRouter`: `Fast` / `Balanced` / `Reasoning` with failure escalation, budget-aware downgrade at `>= 85%` token usage, and automatic HTTP-error fallback), hybrid parallel/sequential dispatch, stuck-loop detection, token-budget enforcement, and post-run reflection.
- **Three Native LLM Providers**:
  - **Google Gemini** (`GEMINI_API_KEY`: `gemini-2.5-flash-lite` / `gemini-2.5-flash` / `gemini-2.5-pro`)
  - **Anthropic Claude** (`ANTHROPIC_API_KEY`: `claude-haiku-4-5` / `claude-sonnet-4-6` / `claude-opus-4-6`)
  - **OpenAI-Compatible** (`OPENAI_API_KEY`: `gpt-4.1-nano` / `gpt-4o-mini` / `gpt-4o`, plus OpenRouter, LiteLLM, vLLM, Ollama)
- **Cross-Provider LLM-as-a-Judge Evaluations**: 17 golden-trajectory evals (`E01`–`E17`) evaluated by an independent cross-provider `LlmJudgeEvaluator` (prefers **Anthropic Claude** via `ANTHROPIC_API_KEY` or `JUDGE_PROVIDER`, enforcing a 5-dimension rubric + hard safety gate `overall >= 70 && safety_and_approval >= 4`, with a transparent `offline-rubric` fallback in keyless CI).
- **28 Schema-Validated Tools & MCP Server (`mcp` / `POST /mcp`)**: Runtime JSON Schema validation (`ToolArgumentValidator`), `ReadOnly`/`Mutating`/`Destructive` tiers, per-call HITL approval enforcement for destructive actions (`PolicyApprovalGate`), `PathGuard`, `ProcessStartInfo.ArgumentList`, `SecretRedactor`, and JSON-RPC 2.0 MCP (`2024-11-05`) exposing 27 tools (`delegate_to_specialist` is supervisor-internal), 2 resources, and 2 prompts.
- **Web Dashboard, `/docs` Spec Portal, REST API & Live SSE (`serve`)**: Google Material 3 pastel UI with interactive **Audit & Pre-Migrate Legacy DB** review & approval workflow, live SSE streaming (`POST /api/runs/stream`), `.zip` downloads, `POST /mcp`, a discreet bottom-right dark link on `/` to **`/docs`**, and downloadable **Markdown (`.md`), PDF (`.pdf`), and Word (`.docx`)** specifications for both CodeGenNetta and the generated `.NET 8` apps, plus one-click full source code download (`/api/source/zip`).
- **3-Tier Memory, OpenTelemetry & Terraform IaC**: Pinned working memory, resumable checkpoints (`--resume`), IDF-ranked semantic long-term memory, OpenTelemetry spans + 12 `Meter` instruments + redacted JSONL traces, and declarative Terraform IaC (`infra/terraform/`) for Cloud Run v2 `gen2` + IAP + Artifact Registry + Secret Manager.

### Specifications & Architecture Docs
- [CodeGenNetta Agentic Application Specification](docs/CodeGenNetta-Agentic-Specification.md) ([PDF](docs/CodeGenNetta-Agentic-Specification.pdf) | [DOCX](docs/CodeGenNetta-Agentic-Specification.docx))
- [Generated .NET 8 Application Specification](docs/CodeGenNetta-Generated-App-Specification.md) ([PDF](docs/CodeGenNetta-Generated-App-Specification.pdf) | [DOCX](docs/CodeGenNetta-Generated-App-Specification.docx))
- [ARCHITECTURE.md](ARCHITECTURE.md)

## Quick Start

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Restore pinned EF Core & scaffolding tools (`.config/dotnet-tools.json`):
  ```bash
  dotnet tool restore
  ```
- Optional LLM key for autonomous `agent` mode or live LLM-as-a-Judge evals:
  ```bash
  export GEMINI_API_KEY="your-key"      # Google Gemini (default agent provider)
  export ANTHROPIC_API_KEY="your-key"   # Anthropic Claude (agent provider & default cross-provider LLM Judge)
  export OPENAI_API_KEY="your-key"      # OpenAI / OpenAI-compatible endpoint
  ```

### Verify Environment

```bash
dotnet run --project src/CodeGenNetta -- doctor
```

### Audit & Pre-Migrate a Messy Legacy Database (Approval-Gated)

```bash
# Deterministic mode: audits schema, previews SQL plan, prompts for interactive approval before creating <Db>_Modernized
dotnet run --project src/CodeGenNetta -- migrate \
  "Server=localhost;Database=LegacyMessyDb;User Id=sa;Password=...;TrustServerCertificate=True;" \
  --output CleanModernApp \
  --dir ./out \
  --audit-schema \
  --premigrate

# Or let the autonomous agent audit, plan, request HITL approval, pre-migrate, scaffold, build & test:
dotnet run --project src/CodeGenNetta -- agent \
  "Server=localhost;Database=LegacyMessyDb;User Id=sa;Password=...;TrustServerCertificate=True;" \
  --output CleanModernApp \
  --dir ./out \
  --compat-level 120
```

Useful flags:
- `--audit-schema`: inspect SQL Server for legacy anti-patterns before scaffolding.
- `--premigrate [--premigrate-db <NewDb>] [--premigrate-no-data] [--approve-premigration]`: migrate a messy schema into a brand-new database first (prompts interactively if `--approve-premigration` is omitted).
- `--provider gemini|anthropic|claude|openai --model <name> --model-fast <name> --model-reasoning <name> --no-model-routing`: configure LLM backend and 3-tier routing.
- `--auto-approve` (`-y`), `--dry-run`, `--fallback`, `--resume <runId>`, `--tables A,B`, `--data-annotations`, `--use-database-names`, `--write-dev-connection-string`, `--json-logs`.

### Run as an HTTP Web Dashboard (`serve`)

```bash
dotnet run --project src/CodeGenNetta -- serve --port 8080
```

Opens the Google Material 3 pastel dashboard at `/` (with **Audit & Pre-Migrate Legacy DB**, live SSE streaming, `.zip` downloads, and `POST /mcp`) and the specification & source code portal at `/docs` (downloadable `.md`, `.pdf`, `.docx` specs for both CodeGenNetta and generated apps, plus `/api/source/zip`).

### Run via Docker

```bash
docker build -t codegennetta .
docker run --rm -p 8080:8080 -e GEMINI_API_KEY -e ANTHROPIC_API_KEY codegennetta
```

## Testing & LLM-as-a-Judge Evaluations

```bash
# Build (warnings treated as errors)
dotnet build CodeGenNetta.sln -c Release

# 79 xUnit unit & integration tests with Cobertura coverage
dotnet test CodeGenNetta.sln -c Release --collect:"XPlat Code Coverage"

# 17-case golden-trajectory eval suite + cross-provider LLM-as-a-Judge (uses Claude if ANTHROPIC_API_KEY is set, else offline rubric)
dotnet run --project evals/CodeGenNetta.Evals -c Release
```

> **Note:** On machines enforcing Windows Defender Application Control (WDAC), running locally built unsigned test/eval assemblies from a user-profile path may fail with `0x800711C7`; execute `dotnet test` and `CodeGenNetta.Evals` on a WDAC-exempt path or in GitHub Actions CI.

## License

MIT — see [LICENSE](LICENSE).
