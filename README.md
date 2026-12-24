# CodeGenNetta

An **autonomous .NET 8 SQL Server migration agent**, **MCP (Model Context Protocol) server**, and **resumable deterministic CLI** that modernizes legacy SQL Server databases (including SQL Server 2014 / compatibility level 120) into secure, compilable, tested .NET 8 ASP.NET Core MVC + REST API solutions.

## Key Capabilities

- **Multi-Agent Orchestration (`agent`)**: Supervisor agent with explicit persisted planning (`record_plan` / `update_plan_step`), 4 least-privilege specialist sub-agents (`schema_analyst`, `code_scaffolder`, `build_repair`, `test_auditor`), parallel read-only / sequential mutating tool dispatch, stuck-loop detection, token-budget enforcement, and post-run reflection.
- **Provider-Agnostic LLM Clients**: Native REST adapters for **Google Gemini** (`GEMINI_API_KEY`, default `gemini-2.5-flash`) and **OpenAI-compatible** Chat Completions endpoints (`OPENAI_API_KEY`, works with OpenAI, OpenRouter, LiteLLM, vLLM, Ollama) with exponential-backoff retry on `429`/`5xx`.
- **MCP Server (`mcp`)**: Spec-compliant JSON-RPC 2.0 (`2024-11-05`) stdio server exposing all workspace/migration tools (with safety annotations), resources (`codegennetta://memories`, `codegennetta://reports/latest`), and reusable prompts. See [mcp.example.json](mcp.example.json).
- **25 Schema-Validated Tools & Guardrails**: Runtime JSON Schema validation (`ToolArgumentValidator`), `ReadOnly`/`Mutating`/`Destructive` risk tiers, human-in-the-loop approval gate (`IApprovalGate`), workspace sandboxing (`PathGuard`), `ProcessStartInfo.ArgumentList` (no shell injection), and `SecretRedactor` scrubbing credentials from prompts, logs, traces, checkpoints, and reports.
- **3-Tier Memory & Context Compaction**: Pinned working memory (plan + retrieved rules + rolling summary), resumable per-turn checkpoints (`--resume <runId>`), IDF-ranked long-term memory store (`.codegennetta/memory.json`) seeded with SQL Server 2014 / EF Core 8 migration rules, and progressive context compaction that preserves assistant/tool-result pairing.
- **OpenTelemetry Observability**: Nested `ActivitySource` spans with GenAI attributes, `Meter` counters/histograms, optional OTLP export (`OTEL_EXPORTER_OTLP_ENDPOINT`), local redacted JSONL traces (`trace latest`), structured JSON logging (`--json-logs`), and per-run cost/metric reports (`history`).
- **Deterministic Fallback (`migrate`)**: Resumable, idempotent, zero-LLM pipeline that detects keyless entities, enriches models with `[Display]` attributes, reads `DefaultConnection` from configuration (never hardcoded in `Program.cs`), enables Swagger UI, builds responsive mobile + desktop sidebar navigation, and generates compilable EF Core `InMemory` xUnit controller tests.

See [ARCHITECTURE.md](ARCHITECTURE.md) for the full architecture diagram and rubric mapping.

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
- `--provider gemini|openai --model <name> --base-url <url>`: override LLM backend.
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

> **Connection string security:** By default, CodeGenNetta writes a safe placeholder into the generated `appsettings.json` and never writes credentials into `Program.cs`. Supply the real connection string to the generated app via `ConnectionStrings__DefaultConnection`, `dotnet user-secrets`, or pass `--write-dev-connection-string` to populate `appsettings.Development.json` (git-ignored).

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

# 12-case deterministic agent evaluation benchmark (outputs .codegennetta/eval-report.json)
dotnet run --project evals/CodeGenNetta.Evals -c Release
```

### Verification & CI

The solution includes:
- **Unit & integration test project** (`tests/CodeGenNetta.Tests`): 42 xUnit test cases (32 `[Fact]` + 10 `[InlineData]` rows) covering security (`SecretRedactor`, `InputValidator`, `PathGuard`), `FileSystem`, `ProcessRunner` (including timeouts), `ModelEnricher`, `ModelAnalyzer`, `Templates`, `JsonMemoryStore`, `ContextManager`, `JsonlTraceExporter`, `MigrationPipeline`, `GeminiLlmClient`, `OpenAiCompatibleLlmClient`, `LlmClientFactory`, `ToolRegistry`, `McpServer`, `PolicyApprovalGate`, `MigrationAgent`, `CliParser`, and `Program`.
- **Agent evaluation suite** (`evals/CodeGenNetta.Evals`): 12 golden-trajectory scenarios (`E01`–`E12`) covering happy-path planning, `build_repair` delegation, keyless-entity skipping, stuck-loop detection, token-budget enforcement, schema-validation self-correction, path-traversal blocking, HITL approval denial, MCP round-trip, cross-session memory recall, context compaction, and secret redaction.
- **GitHub Actions** (`.github/workflows/ci.yml`): Runs restore, Release build, unit tests with Cobertura coverage, the 12-case eval suite, MCP `initialize` handshake verification, and Docker build on push and pull requests.

> **Note:** On machines enforcing Windows Defender Application Control (WDAC), running locally built unsigned test/eval assemblies from a user-profile path may fail with `0x800711C7`; execute `dotnet test` and `CodeGenNetta.Evals` on a WDAC-exempt path or in CI.

## Repository Layout

```text
├── .config/dotnet-tools.json       # Pinned dotnet-ef & dotnet-aspnet-codegenerator
├── .github/workflows/ci.yml        # Cross-platform CI (build, test, coverage, evals, MCP, Docker)
├── Dockerfile                      # Multi-stage .NET 8 image with EF tools
├── CodeGenNetta.sln                # Solution containing src, tests, and evals
├── appsettings.json                # Default agent, budget, retry & logging settings
├── global.json                     # .NET 8+ SDK pin (no prereleases)
├── mcp.example.json                # Sample MCP host configuration
├── ARCHITECTURE.md                 # Architecture diagram & rubric mapping
├── src/CodeGenNetta/               # Agent, MCP server, tools, memory, LLM clients, OTel, pipeline
├── tests/CodeGenNetta.Tests/       # xUnit unit & integration tests
└── evals/CodeGenNetta.Evals/       # 12-case offline agent evaluation benchmark
```

## License

MIT — see [LICENSE](LICENSE).
