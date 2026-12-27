namespace CodeGenNetta.Web;

internal static class DocsHtml
{
    public const string Content = """
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>CodeGenNetta — Documentation, Specifications &amp; Source Code</title>
          <link rel="preconnect" href="https://fonts.googleapis.com" />
          <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
          <link href="https://fonts.googleapis.com/css2?family=Google+Sans:wght@400;500;700&family=Roboto:wght@400;500;700&family=Roboto+Mono:wght@400;500&display=swap" rel="stylesheet" />
          <style>
            :root {
              --bg: #f8fafd; --surface: #ffffff; --surface2: #f1f3f4; --border: #dadce0; --border-soft: #e0e3e7;
              --text: #1f1f1f; --text2: #3c4043; --muted: #5f6368;
              --accent: #1a73e8; --accent-hover: #1557b0; --accent-bg: #e8f0fe; --accent-bd: #d2e3fc; --accent-ink: #174ea6;
              --ok: #137333; --ok-bg: #e6f4ea; --ok-bd: #ceead6; --ok-btn: #c4eed0; --ok-btn-hover: #a8e2b9; --ok-btn-ink: #072711;
              --warn: #8c4f00; --warn-bg: #fef7e0; --warn-bd: #feefc3;
              --err: #c5221f; --err-bg: #fce8e6; --err-bd: #fad2cf;
              --lav: #681da8; --lav-bg: #f3e8fd; --lav-bd: #e9d2fd;
              --radius: 16px;
              --shadow: 0 1px 2px rgba(60,64,67,.08), 0 1px 3px 1px rgba(60,64,67,.04);
              --display: 'Google Sans', 'Roboto', 'Segoe UI', system-ui, -apple-system, sans-serif;
              --sans: 'Roboto', 'Segoe UI', system-ui, -apple-system, sans-serif;
              --mono: 'Roboto Mono', ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
            }
            * { box-sizing: border-box; }
            body { margin: 0; min-height: 100vh; display: flex; flex-direction: column; font-family: var(--sans); background: var(--bg); color: var(--text); line-height: 1.55; -webkit-font-smoothing: antialiased; }
            .top-stripe { height: 4px; background: linear-gradient(90deg, #8ab4f8 0%, #8ab4f8 25%, #f28b82 25%, #f28b82 50%, #fdd663 50%, #fdd663 75%, #81c995 75%, #81c995 100%); }
            header { background: var(--surface); border-bottom: 1px solid var(--border-soft); box-shadow: 0 1px 2px rgba(60,64,67,.05); padding: 12px 24px; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
            .brand { display: flex; align-items: center; gap: 10px; font-family: var(--display); font-weight: 500; font-size: 1.25rem; color: var(--text2); text-decoration: none; letter-spacing: -0.01em; }
            .brand svg { width: 30px; height: 30px; }
            .pill { font-size: 0.76rem; font-weight: 500; padding: 4px 11px; border-radius: 999px; background: var(--accent-bg); border: 1px solid var(--accent-bd); color: var(--accent-ink); }
            .pill.ok { background: var(--ok-bg); color: var(--ok); border-color: var(--ok-bd); }
            .pill.lav { background: var(--lav-bg); color: var(--lav); border-color: var(--lav-bd); }
            .pill.warn { background: var(--warn-bg); color: var(--warn); border-color: var(--warn-bd); }
            main { flex: 1; width: 100%; max-width: 1080px; margin: 28px auto 32px; padding: 0 24px; }
            .hero { background: linear-gradient(135deg, #e8f0fe 0%, #f3e8fd 55%, #e6f4ea 100%); border: 1px solid var(--accent-bd); border-radius: 20px; padding: 26px 28px; margin-bottom: 22px; box-shadow: var(--shadow); }
            .hero h1 { font-family: var(--display); margin: 0 0 8px; font-size: 1.65rem; font-weight: 500; color: var(--text); letter-spacing: -0.015em; }
            .hero p { margin: 0; color: var(--text2); max-width: 78ch; font-size: 0.96rem; }
            .grid2 { display: grid; grid-template-columns: repeat(auto-fit, minmax(340px, 1fr)); gap: 18px; margin-bottom: 18px; }
            .card { background: var(--surface); border: 1px solid var(--border-soft); border-radius: var(--radius); box-shadow: var(--shadow); padding: 22px 24px; display: flex; flex-direction: column; }
            .card.accent-top { border-top: 4px solid #8ab4f8; }
            .card.green-top { border-top: 4px solid #81c995; }
            .card.lav-top { border-top: 4px solid #c58af9; }
            .card-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap; margin-bottom: 10px; }
            .card h2 { font-family: var(--display); margin: 0; font-size: 1.15rem; font-weight: 500; color: var(--text); }
            .card p { margin: 0 0 12px; color: var(--text2); font-size: 0.9rem; }
            ul.highlights { margin: 0 0 18px; padding-left: 18px; color: var(--text2); font-size: 0.87rem; flex: 1; }
            ul.highlights li { margin-bottom: 6px; }
            .actions { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; }
            .btn { display: inline-flex; align-items: center; gap: 6px; background: var(--accent); color: #ffffff; border: 1px solid transparent; border-radius: 999px; padding: 9px 18px; font-family: var(--display); font-weight: 500; cursor: pointer; font-size: 0.85rem; text-decoration: none; transition: background .15s ease, box-shadow .15s ease; }
            .btn:hover { background: var(--accent-hover); box-shadow: 0 1px 3px rgba(26,115,232,.3); }
            .btn.secondary { background: var(--surface); color: var(--text2); border: 1px solid var(--border); }
            .btn.secondary:hover { background: var(--surface2); box-shadow: none; }
            .btn.ok { background: var(--ok-btn); color: var(--ok-btn-ink); border-color: var(--ok-bd); }
            .btn.ok:hover { background: var(--ok-btn-hover); box-shadow: 0 1px 2px rgba(19,115,51,.18); }
            .btn.lav { background: var(--lav-bg); color: var(--lav); border-color: var(--lav-bd); }
            .btn.lav:hover { background: #e9d2fd; box-shadow: none; }
            .btn.warn { background: var(--warn-bg); color: var(--warn); border-color: var(--warn-bd); }
            .btn.warn:hover { background: #feefc3; box-shadow: none; }
            .code-box { display: flex; align-items: center; justify-content: space-between; gap: 10px; background: #f8f9fa; border: 1px solid var(--border-soft); border-radius: 10px; padding: 10px 14px; margin-top: 14px; font-family: var(--mono); font-size: 0.82rem; color: var(--text); overflow-x: auto; }
            .code-box code { background: transparent; padding: 0; white-space: nowrap; }
            .summary-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(210px, 1fr)); gap: 12px; margin-top: 14px; }
            .mini-box { background: #fafbfd; border: 1px solid var(--border-soft); border-radius: 12px; padding: 12px 14px; }
            .mini-box strong { display: block; font-family: var(--display); font-size: 0.86rem; color: var(--text); margin-bottom: 4px; }
            .mini-box span { font-size: 0.81rem; color: var(--muted); }
            footer { padding: 14px 24px 22px; text-align: center; color: var(--muted); font-size: 0.8rem; }
          </style>
        </head>
        <body>
          <div class="top-stripe" aria-hidden="true"></div>
          <header>
            <a class="brand" href="/">
              <svg viewBox="0 0 28 28" fill="none" aria-hidden="true">
                <polygon points="14,2 25,8.5 14,15 3,8.5" fill="#d2e3fc" stroke="#4285f4" stroke-width="1.5" stroke-linejoin="round"/>
                <polygon points="3,8.5 14,15 14,26 3,19.5" fill="#ceead6" stroke="#34a853" stroke-width="1.5" stroke-linejoin="round"/>
                <polygon points="25,8.5 25,19.5 14,26 14,15" fill="#feefc3" stroke="#fbbc04" stroke-width="1.5" stroke-linejoin="round"/>
                <circle cx="14" cy="15" r="2.2" fill="#ea4335"/>
              </svg>
              <span>CodeGenNetta</span>
              <span class="pill">Docs &amp; Specifications</span>
            </a>
            <div class="actions">
              <a class="btn secondary" href="/">&larr; Back to Dashboard</a>
            </div>
          </header>

          <main>
            <section class="hero">
              <h1>Architecture Specifications &amp; Complete Source Code</h1>
              <p>
                Download comprehensive documentation in <strong>Markdown (.md)</strong>, <strong>PDF (.pdf)</strong>, or
                <strong>Microsoft Word (.docx)</strong> format covering both the <strong>CodeGenNetta Agentic Platform</strong>
                and the <strong>.NET 8 Applications It Generates</strong>, or grab the entire source repository in one click.
              </p>
            </section>

            <div class="grid2">
              <article class="card accent-top">
                <div class="card-head">
                  <h2>CodeGenNetta Application Specification</h2>
                  <span class="pill">Platform &amp; Agent Spec</span>
                </div>
                <p>
                  Executive summary and deep technical specification of how CodeGenNetta operates as an autonomous
                  multi-agent SQL Server migration platform.
                </p>
                <ul class="highlights">
                  <li><strong>Multi-Agent Orchestration:</strong> Supervisor + 4 least-privilege specialists (<code>schema_analyst</code>, <code>code_scaffolder</code>, <code>build_repair</code>, <code>test_auditor</code>) with 3-tier complexity-based model routing (Gemini, Anthropic Claude, OpenAI).</li>
                  <li><strong>Messy Legacy DB Auditor &amp; HITL Pre-Migration:</strong> Audits 11 schema anti-patterns (keyless heaps, composite PKs, <code>text</code>/<code>ntext</code>/<code>image</code>/<code>sql_variant</code>, bad names, cross-schema collisions, cascade cycles) and non-destructively migrates into a brand-new staging database only after explicit human approval.</li>
                  <li><strong>28 JSON-Schema Tools &amp; MCP Server:</strong> Strict validation, workspace <code>PathGuard</code>, per-call destructive approval gates, and JSON-RPC 2.0 MCP over stdio and HTTP.</li>
                  <li><strong>Memory, Tracing, Evals &amp; IaC:</strong> TF-IDF cross-session memory, OpenTelemetry JSONL + OTLP tracing, 17-case golden-trajectory eval suite with cross-provider LLM-as-a-Judge (Claude), and Terraform IaC for Google Cloud Run.</li>
                </ul>
                <div class="actions">
                  <a class="btn" href="/api/spec/md" download="CodeGenNetta-Agentic-Specification.md">Download .MD</a>
                  <a class="btn ok" href="/api/spec/pdf" download="CodeGenNetta-Agentic-Specification.pdf">Download .PDF</a>
                  <a class="btn lav" href="/api/spec/docx" download="CodeGenNetta-Agentic-Specification.docx">Download .DOCX</a>
                </div>
              </article>

              <article class="card green-top">
                <div class="card-head">
                  <h2>Generated Application Specification</h2>
                  <span class="pill ok">Generated .NET 8 Apps</span>
                </div>
                <p>
                  Dedicated specification detailing the exact architecture, project structure, security posture, and
                  runtime behavior of every .NET 8 application produced by CodeGenNetta.
                </p>
                <ul class="highlights">
                  <li><strong>Solution Layout:</strong> Clean <code>.sln</code> with ASP.NET Core 8 MVC + REST API web project and companion xUnit + EF Core InMemory + Moq + FluentAssertions test project.</li>
                  <li><strong>Data Access &amp; Legacy Safety:</strong> Database-First EF Core 8 <code>DbContext</code> pinned to <code>UseCompatibilityLevel(120..160)</code>, non-destructive <code>*.Display.partial.cs</code> metadata buddies, and safe keyless/composite-key handling.</li>
                  <li><strong>UI, API &amp; Tests:</strong> Responsive MVC CRUD controllers &amp; 5 Razor views per entity, Swagger/OpenAPI JSON controllers under <code>/api/*</code>, and automated controller CRUD tests.</li>
                  <li><strong>Credentials &amp; Provenance:</strong> Password-free <code>appsettings.json</code>, git-ignored <code>appsettings.Development.json</code>, <code>dotnet user-secrets</code> guide, and <code>PreMigrationPlan/</code> SQL scripts when a legacy DB was pre-migrated.</li>
                </ul>
                <div class="actions">
                  <a class="btn" href="/api/spec/generated/md" download="CodeGenNetta-Generated-App-Specification.md">Download .MD</a>
                  <a class="btn ok" href="/api/spec/generated/pdf" download="CodeGenNetta-Generated-App-Specification.pdf">Download .PDF</a>
                  <a class="btn lav" href="/api/spec/generated/docx" download="CodeGenNetta-Generated-App-Specification.docx">Download .DOCX</a>
                </div>
              </article>
            </div>

            <article class="card lav-top">
              <div class="card-head">
                <h2>Download Complete Source Code</h2>
                <span class="pill lav">Open Source &middot; GitHub</span>
              </div>
              <p>
                Get the entire CodeGenNetta codebase — agent runtime, legacy database auditor &amp; pre-migrator,
                Anthropic Claude + Gemini + OpenAI clients, LLM-as-a-Judge evaluation suite, xUnit tests, Dockerfile,
                GitHub Actions CI, Terraform IaC, and all specifications.
              </p>
              <div class="actions">
                <a class="btn ok" href="/api/source/zip">Download All Code (.ZIP)</a>
                <a class="btn secondary" href="https://github.com/sollicito/agenticgennetta" target="_blank" rel="noopener noreferrer">Browse Repository on GitHub &nearr;</a>
              </div>
              <div class="code-box">
                <code id="cloneCmd">git clone https://github.com/sollicito/agenticgennetta.git</code>
                <button type="button" class="btn secondary" id="copyCloneBtn" style="padding:5px 12px;font-size:0.78rem">Copy</button>
              </div>
              <div class="summary-grid">
                <div class="mini-box">
                  <strong><code>src/CodeGenNetta/</code></strong>
                  <span>Multi-agent supervisor, 28 tools, legacy DB auditor/pre-migrator, Claude/Gemini/OpenAI clients, LLM Judge, MCP &amp; Web UI.</span>
                </div>
                <div class="mini-box">
                  <strong><code>tests/CodeGenNetta.Tests/</code></strong>
                  <span>Unit &amp; integration tests covering schema auditing, pre-migration HITL gates, model routing, Claude client, judge, memory, and MCP.</span>
                </div>
                <div class="mini-box">
                  <strong><code>evals/CodeGenNetta.Evals/</code></strong>
                  <span>17-case golden-trajectory benchmark suite (E01&ndash;E17) scored by an independent cross-provider LLM-as-a-Judge.</span>
                </div>
                <div class="mini-box">
                  <strong><code>infra/terraform/</code> &amp; <code>docs/</code></strong>
                  <span>Declarative Cloud Run + Secret Manager + IAP Terraform IaC and full MD/PDF/DOCX specifications.</span>
                </div>
              </div>
            </article>
          </main>

          <footer>CodeGenNetta &middot; Autonomous .NET 8 Migration Agent &amp; Specification Portal</footer>

          <script>
            document.getElementById('copyCloneBtn').addEventListener('click', async () => {
              const btn = document.getElementById('copyCloneBtn');
              const txt = document.getElementById('cloneCmd').textContent;
              try {
                await navigator.clipboard.writeText(txt);
                btn.textContent = 'Copied!';
                setTimeout(() => { btn.textContent = 'Copy'; }, 1800);
              } catch {
                btn.textContent = 'Select & copy';
              }
            });
          </script>
        </body>
        </html>
        """;
}
