# CodeGenNetta

An **autonomous .NET 8 SQL Server migration agent**, **MCP (Model Context Protocol) server**, and **resumable deterministic CLI** that modernizes legacy SQL Server databases (including SQL Server 2014 / compatibility level 120) into secure, compilable, tested .NET 8 ASP.NET Core MVC + REST API solutions.

## Key Capabilities

- **Multi-Agent Orchestration & Dynamic Model Routing (`agent`)**: Supervisor agent with explicit persisted planning (`record_plan` / `update_plan_step`), 4 least-privilege specialist sub-agents (`schema_analyst`, `code_scaffolder`, `build_repair`, `test_auditor`), **dynamic 3-tier complexity-based model routing** (`ComplexityModelRouter`: `Fast` for scaffolding/compaction/reflection/routine execution, `Balanced` for schema analysis and test auditing, `Reasoning` for planning, `build_repair`, failure escalation, and complex schemas — with budget-aware downgrades at `>= 85%` token usage and automatic HTTP-error fallback to the balanced model), parallel read-only / sequential mutating tool dispatch, stuck-loop detection, token-budget enforcement, and post-run reflection.
- **Provider-Agnostic LLM Clients**: Native REST adapters for **Google Gemini** (`GEMINI_API_KEY`: `gemini-2.5-flash-lite` / `gemini-2.5-flash` / `gemini-2.5-pro`) and **OpenAI-compatible** Chat Completions endpoints (`OPENAI_API_KEY`: `gpt-4.1-nano` / `gpt-4o-mini` / `gpt-4o`, works with OpenAI, OpenRouter, LiteLLM, vLLM, Ollama) with exponential-backoff retry on `429`/`5xx`.
- **MCP Server (`mcp` / `POST /mcp`)**: Spec-compliant JSON-RPC 2.0 (`2024-11-05`) server exposing 24 of 25 workspace/migration tools (with safety annotations; `delegate_to_specialist` is reserved for the internal supervisor), resources (`codegennetta://memories`, `codegennetta://reports/latest`), and reusable prompts (`migrate-sql2014`, `repair-build`). See [mcp.example.json](mcp.example.json).
- **Web Dashboard, REST API & Live SSE (`serve`)**: Google Material 3 pastel single-page UI backed by Kestrel Minimal API (`POST /api/runs/stream` live progress via Server-Sent Events, anti-autofill connection-string input with live `Server | Database` preview, auto-filled solution name, `.zip` artifact download, `POST /mcp`, and downloadable spec files at `/api/spec/md` and `/api/spec/pdf`).
- **25 Schema-Validated Tools & Guardrails**: Runtime JSON Schema validation (`ToolArgumentValidator`), `ReadOnly`/`Mutating`/`Destructive` risk tiers, human-in-the-loop approval gate (`IApprovalGate`), workspace sandboxing (`PathGuard`), `ProcessStartInfo.ArgumentList` (no shell injection), and `SecretRedactor` scrubbing credentials from prompts, logs, traces, checkpoints, and reports.
- **3-Tier Memory & Context Compaction**: Pinned working memory (plan + retrieved rules + rolling summary), resumable per-turn checkpoints (`--resume <runId>`), IDF-ranked long-term memory store (`.codegennetta/memory.json`) seeded with SQL Server 2014 / EF Core 8 migration rules, and progressive context compaction that preserves assistant/tool-result pairing.
- **OpenTelemetry Observability**: Nested `ActivitySource` spans with GenAI attributes, `Meter` counters/histograms, optional OTLP export (`OTEL_EXPORTER_OTLP_ENDPOINT`), local redacted JSONL traces (`trace latest`), structured JSON logging (`--json-logs`), and per-run cost/metric reports (`history`).
- **Infrastructure as Code (`infra/terraform/`)**: Declarative Terraform (`>= 1.6`, `hashicorp/google`) provisioning required GCP APIs, an Artifact Registry Docker repository with cleanup policies, a dedicated least-privilege runtime service account, Secret Manager secret containers (no secret values in Terraform state) with secret-scoped `secretAccessor` IAM, Cloud Run v2 (`gen2`, `8Gi` / `4` vCPU / `1800s`, `/healthz` startup & liveness probes, 3-tier model routing env vars), and native IAP bindings (no `allUsers`). See [infra/terraform/README.md](infra/terraform/README.md).
- **Deterministic Fallback (`migrate`)**: Resumable, idempotent, zero-LLM 11-step pipeline that detects keyed vs. keyless entities (brace-depth `OnModelCreating` scan + `[PrimaryKey]`/`[Keyless]`), emits `[Display]` attributes into non-destructive `Models/*.Display.partial.cs` (`[ModelMetadataType]`), supports `--data-annotations` and `--use-database-names`, pre-builds once before scaffolding with `--no-build`, reads `DefaultConnection` from configuration (never hardcoded in `Program.cs`), writes a generated `README.md`, enables Swagger UI, builds responsive mobile + desktop sidebar navigation, and generates compilable EF Core `InMemory` xUnit controller tests.

See [ARCHITECTURE.md](ARCHITECTURE.md) for the architecture summary and [docs/CodeGenNetta-Agentic-Specification.md](docs/CodeGenNetta-Agentic-Specification.md) ([PDF](docs/CodeGenNetta-Agentic-Specification.pdf)) for the complete agentic specification.

## Quick Start

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (or newer via `global.json`)
- EF Core and ASP.NET scaffolding tools (pinned in `.config/dotnet-tools.json`):
  ```bash
  dotnet tool restore
  ```
- Optional LLM key for autonomous `agent` mode:
  ```bash
  # Google Gemini (default when set)
  export GEMINI_API_KEY="your-key"

  # Or OpenAI / OpenAI-compatible endpoint
  export OPENAI_API_KEY="your-key"
  ```

### Verify Environment

```bash
dotnet run --project src/CodeGenNetta -- doctor
```

### Run Autonomous Agent Mode

```bash
dotnet run --project src/CodeGenNetta -- agent \
  "Server=localhost;Database=MyLegacyDb;Trusted_Connection=True;TrustServerCertificate=True;" \
  --output MyModernApp \
  --dir ./out \
  --compat-level 120
```

Useful flags:
- `--auto-approve` (`-y`): auto-approve mutating/destructive tool calls (otherwise prompts interactively).
- `--dry-run`: simulate mutating actions without touching disk or the database.
- `--fallback`: fall back to deterministic `migrate` if no API key is configured.
- `--resume <runId>`: continue from a saved checkpoint.
- `--tables Product,Order`: restrict scaffolding to specific tables.
- `--data-annotations`: pass `--data-annotations` to `dotnet ef dbcontext scaffold`.
- `--use-database-names`: preserve exact SQL table and column names.
- `--provider gemini|openai --model <name> --model-fast <name> --model-reasoning <name> --no-model-routing --base-url <url>`: configure LLM backend and 3-tier routing (passing `--model` alone pins all tiers).
- `--max-turns 30 --max-tokens 120000 --max-context-tokens 24000`: configure loop and context budgets.
- `--json-logs --verbose`: emit structured JSON debug logs.

### Run Deterministic Pipeline Mode

```bash
dotnet run --project src/CodeGenNetta -- migrate \
  "Server=localhost;Database=MyLegacyDb;Trusted_Connection=True;TrustServerCertificate=True;" \
  --output MyModernApp \
  --dir ./out
```

*(Backward-compatible shorthand `dotnet run --project src/CodeGenNetta -- "<connectionString>" --output MyModernApp` is also supported.)*

> **Connection string security:** CodeGenNetta always writes a SQL-auth placeholder (no password, no `Trusted_Connection=True`) into the generated `appsettings.json`, never writes credentials into `Program.cs`, and creates a `.gitignore` excluding `appsettings.Development.json`. From the web dashboard, **Write connection string to generated app (`appsettings.Development.json`)** is enabled by default so downloaded `.zip` apps run locally right away; from the CLI, pass `--write-dev-connection-string` (or configure `ConnectionStrings__DefaultConnection` / `dotnet user-secrets`).

### Run as an HTTP Web Dashboard (`serve`)

```bash
dotnet run --project src/CodeGenNetta -- serve --port 8080
```

Opens the Google Material 3 pastel dashboard, REST API, SSE live-progress endpoint (`POST /api/runs/stream`), `.zip` downloads, `POST /mcp` (read-only unless `CODEGENNETTA_MCP_ALLOW_MUTATIONS=true`), and downloadable spec endpoints (`/api/spec/md`, `/api/spec/pdf`, linked discreetly in the bottom-right footer). Set `CODEGENNETTA_CONNECTION_STRING` in the server environment (e.g. Cloud Run env var / Secret Manager — never commit credentials to git) to offer a default demo database when users leave the input blank; the dashboard displays only the redacted server/database name and warns users to paste their own connection string if they want to target their own database. Optional auth via `CODEGENNETTA_API_TOKEN`.

### Run as an MCP Server

```bash
# Read-only by default; add --auto-approve to allow mutating tools from the host MCP client
dotnet run --project src/CodeGenNetta -- mcp --dir ./out --output MyModernApp
```

### Inspect Memory, History & Traces

```bash
dotnet run --project src/CodeGenNetta -- memory seed
dotnet run --project src/CodeGenNetta -- memory search "OPENJSON"
dotnet run --project src/CodeGenNetta -- history
dotnet run --project src/CodeGenNetta -- trace latest
```

### Run via Docker

```bash
docker build -t codegennetta .
docker run --rm -e GEMINI_API_KEY -v "$PWD/out:/workspace/out" codegennetta doctor
```

## Testing & Agent Evaluations

```bash
# Build (warnings treated as errors)
dotnet build CodeGenNetta.sln -c Release

# Unit & integration tests with Cobertura coverage
dotnet test CodeGenNetta.sln -c Release --collect:"XPlat Code Coverage"

# 13-case deterministic agent evaluation benchmark (outputs .codegennetta/eval-report.json)
dotnet run --project evals/CodeGenNetta.Evals -c Release
```

### Verification & CI

The solution includes:
- **Unit & integration test project** (`tests/CodeGenNetta.Tests`): 55 xUnit test cases (45 `[Fact]` + 10 `[InlineData]` rows) across 10 test files covering security (`SecretRedactor`, `InputValidator`, `PathGuard`), `FileSystem`, `ProcessRunner` (including timeouts), `ModelEnricher`, `ModelAnalyzer`, `Templates`, `JsonMemoryStore`, `ContextManager`, `JsonlTraceExporter`, `MigrationPipeline`, `GeminiLlmClient`, `OpenAiCompatibleLlmClient`, `LlmClientFactory`, `ComplexityModelRouter`, `ToolRegistry`, `McpServer`, `PolicyApprovalGate`, `MigrationAgent`, `CliParser`, and `Program`.
- **Agent evaluation suite** (`evals/CodeGenNetta.Evals`): 13 golden-trajectory scenarios (`E01`–`E13`) covering happy-path planning, `build_repair` delegation, keyless-entity skipping, stuck-loop detection, token-budget enforcement, schema-validation self-correction, path-traversal blocking, HITL approval denial, MCP round-trip, cross-session memory recall, context compaction, secret redaction, and dynamic 3-tier model routing with failure escalation.
- **GitHub Actions** (`.github/workflows/ci.yml`): Runs restore, Release build, unit tests with Cobertura coverage (enforcing a `>= 70%` minimum line-coverage gate on Ubuntu), the 13-case eval suite, MCP `initialize` handshake verification, `Terraform Format & Validate` (`fmt -check`, `init -backend=false`, `validate`), and a Docker build + live container smoke test (including `--no-build`, `POST /api/runs/stream`, `/api/spec/md`, `/api/spec/pdf`, and `POST /mcp`).

> **Note:** On machines enforcing Windows Defender Application Control (WDAC), running locally built unsigned test/eval assemblies from a user-profile path may fail with `0x800711C7`; execute `dotnet test` and `CodeGenNetta.Evals` on a WDAC-exempt path or in CI.

## Repository Layout

```text
├── .config/dotnet-tools.json       # Pinned dotnet-ef & dotnet-aspnet-codegenerator
├── .github/workflows/ci.yml        # Cross-platform CI (build, test, coverage, evals, MCP, Docker)
├── Dockerfile                      # Multi-stage .NET 8 image with EF tools & pre-warmed NuGet cache
├── docs/                           # Complete agentic specification (Markdown + PDF)
├── infra/terraform/                # Terraform IaC (Cloud Run v2, IAP, Artifact Registry, Secret Manager, IAM)
├── CodeGenNetta.sln                # Solution containing src, tests, and evals
├── appsettings.json                # Default agent, budget, retry & logging settings
├── global.json                     # .NET 8+ SDK pin (no prereleases)
├── mcp.example.json                # Sample MCP host configuration
├── ARCHITECTURE.md                 # Architecture diagram & rubric mapping
├── src/CodeGenNetta/               # Agent, MCP server, tools, memory, LLM clients, OTel, pipeline
├── tests/CodeGenNetta.Tests/       # xUnit unit & integration tests
└── evals/CodeGenNetta.Evals/       # 13-case offline agent evaluation benchmark
```

## License

MIT — see [LICENSE](LICENSE).
