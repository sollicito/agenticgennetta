namespace CodeGenNetta.Web;

internal static class DashboardHtml
{
    public const string Content = """
        <!DOCTYPE html>
        <html lang="en">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>CodeGenNetta — Autonomous .NET 8 Migration Agent</title>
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
            body { margin: 0; min-height: 100vh; display: flex; flex-direction: column; font-family: var(--sans); background: var(--bg); color: var(--text); line-height: 1.5; -webkit-font-smoothing: antialiased; }
            .top-stripe { height: 4px; background: linear-gradient(90deg, #8ab4f8 0%, #8ab4f8 25%, #f28b82 25%, #f28b82 50%, #fdd663 50%, #fdd663 75%, #81c995 75%, #81c995 100%); }
            header { background: var(--surface); border-bottom: 1px solid var(--border-soft); box-shadow: 0 1px 2px rgba(60,64,67,.05); padding: 12px 24px; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
            .brand { display: flex; align-items: center; gap: 10px; font-family: var(--display); font-weight: 500; font-size: 1.25rem; color: var(--text2); letter-spacing: -0.01em; }
            .brand svg { width: 30px; height: 30px; }
            .pills { display: flex; flex-wrap: wrap; gap: 8px; }
            .pill { font-size: 0.76rem; font-weight: 500; padding: 4px 11px; border-radius: 999px; background: var(--surface2); border: 1px solid var(--border-soft); color: var(--muted); }
            .pill.ok { background: var(--ok-bg); color: var(--ok); border-color: var(--ok-bd); }
            .pill.warn { background: var(--warn-bg); color: var(--warn); border-color: var(--warn-bd); }
            .pill.err { background: var(--err-bg); color: var(--err); border-color: var(--err-bd); }
            main { flex: 1; width: 100%; max-width: 1180px; margin: 24px auto 8px; padding: 0 24px 16px; }
            .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 22px; }
            .stat { background: var(--surface); border: 1px solid var(--border-soft); border-radius: var(--radius); padding: 14px 18px; box-shadow: var(--shadow); }
            .stat:nth-child(1) { background: var(--accent-bg); border-color: var(--accent-bd); }
            .stat:nth-child(1) .label { color: var(--accent-ink); }
            .stat:nth-child(2) { background: var(--ok-bg); border-color: var(--ok-bd); }
            .stat:nth-child(2) .label { color: var(--ok); }
            .stat:nth-child(3) { background: var(--lav-bg); border-color: var(--lav-bd); }
            .stat:nth-child(3) .label { color: var(--lav); }
            .stat:nth-child(4) { background: var(--warn-bg); border-color: var(--warn-bd); }
            .stat:nth-child(4) .label { color: var(--warn); }
            .stat:nth-child(5) { background: var(--err-bg); border-color: var(--err-bd); }
            .stat:nth-child(5) .label { color: var(--err); }
            .stat .label { font-family: var(--display); font-size: 0.72rem; font-weight: 700; text-transform: uppercase; letter-spacing: .05em; }
            .stat .val { font-family: var(--display); font-size: 1.5rem; font-weight: 500; margin-top: 4px; color: var(--text); }
            nav.tabs { display: flex; gap: 4px; border-bottom: 1px solid var(--border-soft); margin-bottom: 20px; flex-wrap: wrap; }
            nav.tabs button { background: transparent; border: none; color: var(--muted); padding: 10px 18px; cursor: pointer; font-family: var(--display); font-size: 0.9rem; font-weight: 500; border-bottom: 3px solid transparent; border-radius: 8px 8px 0 0; transition: background .15s ease, color .15s ease; }
            nav.tabs button:hover { background: var(--accent-bg); color: var(--accent-ink); }
            nav.tabs button.active { color: var(--accent); border-bottom-color: var(--accent); }
            .panel { display: none; }
            .panel.active { display: block; }
            .card { background: var(--surface); border: 1px solid var(--border-soft); border-radius: var(--radius); box-shadow: var(--shadow); padding: 20px 22px; margin-bottom: 16px; }
            h2 { font-family: var(--display); margin: 0 0 14px; font-size: 1.08rem; font-weight: 500; color: var(--text); }
            .grid2 { display: grid; grid-template-columns: repeat(auto-fit, minmax(240px, 1fr)); gap: 14px; }
            label { display: block; font-size: 0.8rem; font-weight: 500; color: var(--text2); margin-bottom: 5px; }
            input, select, textarea { width: 100%; background: var(--surface); border: 1px solid var(--border); color: var(--text); border-radius: 8px; padding: 9px 12px; font-family: inherit; font-size: 0.89rem; transition: border-color .15s ease, box-shadow .15s ease; }
            input:hover, select:hover, textarea:hover { border-color: #80868b; }
            input:focus, select:focus, textarea:focus { outline: none; border-color: var(--accent); box-shadow: 0 0 0 3px rgba(26,115,232,.14); }
            textarea { font-family: var(--mono); font-size: 0.82rem; resize: vertical; }
            code { font-family: var(--mono); font-size: 0.84em; background: var(--surface2); color: var(--text); padding: 1px 5px; border-radius: 5px; }
            .checks { display: flex; flex-wrap: wrap; gap: 16px; margin: 14px 0; }
            .checks label { display: flex; align-items: center; gap: 7px; margin: 0; color: var(--text2); font-weight: 400; font-size: 0.86rem; cursor: pointer; }
            .checks input { width: auto; accent-color: var(--accent); }
            .actions { display: flex; flex-wrap: wrap; gap: 10px; margin-top: 14px; }
            .btn { background: var(--accent); color: #ffffff; border: 1px solid transparent; border-radius: 999px; padding: 9px 20px; font-family: var(--display); font-weight: 500; cursor: pointer; font-size: 0.87rem; transition: background .15s ease, box-shadow .15s ease; }
            .btn:hover:not(:disabled) { background: var(--accent-hover); box-shadow: 0 1px 3px rgba(26,115,232,.3); }
            .btn:disabled { opacity: .55; cursor: not-allowed; }
            .btn.secondary { background: var(--surface); color: var(--text2); border: 1px solid var(--border); }
            .btn.secondary:hover:not(:disabled) { background: var(--surface2); box-shadow: none; }
            .btn.ok { background: var(--ok-btn); color: var(--ok-btn-ink); border-color: var(--ok-bd); }
            .btn.ok:hover:not(:disabled) { background: var(--ok-btn-hover); box-shadow: 0 1px 2px rgba(19,115,51,.18); }
            .btn.lav { background: var(--lav-bg); color: var(--lav); border-color: var(--lav-bd); }
            .btn.lav:hover:not(:disabled) { background: #e9d2fd; box-shadow: none; }
            .audit-summary { display: flex; flex-wrap: wrap; gap: 10px; align-items: center; margin: 10px 0 14px; }
            .approval-box { border: 1px solid var(--warn-bd); background: var(--warn-bg); color: var(--warn); border-radius: 12px; padding: 13px 15px; margin: 14px 0; font-size: 0.85rem; }
            .approval-box strong { color: var(--text); }
            .badge.Blocking, .badge.blocking { background: var(--err-bg); color: var(--err); border: 1px solid var(--err-bd); }
            .badge.Warning, .badge.warning { background: var(--warn-bg); color: var(--warn); border: 1px solid var(--warn-bd); }
            .badge.Info, .badge.info { background: var(--accent-bg); color: var(--accent-ink); border: 1px solid var(--accent-bd); }
            pre { background: #f8f9fa; border: 1px solid var(--border-soft); border-radius: 12px; padding: 12px 14px; overflow-x: auto; font-family: var(--mono); font-size: 0.8rem; color: #202124; white-space: pre-wrap; word-break: break-word; }
            table { width: 100%; border-collapse: collapse; font-size: 0.86rem; }
            th, td { text-align: left; padding: 10px 12px; border-bottom: 1px solid var(--border-soft); }
            th { color: var(--muted); font-family: var(--display); font-weight: 500; font-size: 0.76rem; text-transform: uppercase; letter-spacing: .04em; background: #fafbfd; }
            tr.clickable:hover { background: var(--accent-bg); cursor: pointer; }
            .badge { display: inline-block; font-size: 0.7rem; font-weight: 700; padding: 2px 9px; border-radius: 999px; text-transform: uppercase; letter-spacing: .02em; }
            .badge.ReadOnly, .badge.succeeded, .badge.ok { background: var(--ok-bg); color: var(--ok); border: 1px solid var(--ok-bd); }
            .badge.Mutating, .badge.succeeded_with_warnings, .badge.stopped { background: var(--warn-bg); color: var(--warn); border: 1px solid var(--warn-bd); }
            .badge.Destructive, .badge.failed { background: var(--err-bg); color: var(--err); border: 1px solid var(--err-bd); }
            .muted { color: var(--muted); font-size: 0.82rem; font-weight: 400; }
            details { margin-top: 6px; }
            summary { cursor: pointer; color: var(--accent); font-family: var(--display); font-weight: 500; font-size: 0.82rem; }
            .mem-item { border: 1px solid var(--border-soft); border-radius: 12px; padding: 14px; margin-bottom: 10px; background: #fafbfd; }
            .banner { padding: 11px 15px; border-radius: 12px; margin-bottom: 16px; font-size: 0.86rem; border: 1px solid var(--warn-bd); background: var(--warn-bg); color: var(--warn); display: none; }
            .banner.show { display: block; }
            .banner.ok { border-color: var(--ok-bd); background: var(--ok-bg); color: var(--ok); }
            .conn-row { display: flex; gap: 8px; align-items: stretch; flex-wrap: wrap; }
            .conn-row input { flex: 1; min-width: 240px; font-family: var(--mono); font-size: 0.84rem; }
            .conn-row input.masked { -webkit-text-security: disc; }
            .conn-row .btn { white-space: nowrap; padding: 8px 16px; font-size: 0.82rem; }
            .conn-preview { margin-top: 6px; font-size: 0.8rem; color: var(--muted); font-family: var(--mono); }
            .conn-preview strong { color: var(--text); }
            .conn-preview .warn-text { color: var(--warn); display: block; margin-top: 3px; font-family: var(--sans); }
            .conn-preview .err-text { color: var(--err); display: block; margin-top: 3px; font-family: var(--sans); }
            .default-db-notice { margin-top: 6px; padding: 9px 13px; border-radius: 10px; border: 1px solid var(--warn-bd); background: var(--warn-bg); color: var(--warn); font-family: var(--sans); font-size: 0.82rem; line-height: 1.45; }
            .app-footer { padding: 10px 24px 16px; text-align: right; background: var(--bg); }
            .spec-dark-links { font-size: 0.72rem; color: var(--bg); letter-spacing: .01em; cursor: default; user-select: text; -webkit-user-select: text; }
            .spec-dark-links a, .spec-dark-links a:visited, .spec-dark-links a:hover { color: var(--bg); text-decoration: none; padding: 2px 3px; border-radius: 4px; cursor: default; }
            .spec-dark-links a:active, .spec-dark-links a:focus-visible { color: var(--text2); text-decoration: underline; outline: 1px solid var(--accent); cursor: pointer; }
            .spec-dark-links::selection, .spec-dark-links *::selection { background: var(--accent); color: #ffffff; }
          </style>
        </head>
        <body>
          <div class="top-stripe" aria-hidden="true"></div>
          <header>
            <div class="brand">
              <svg viewBox="0 0 28 28" fill="none" aria-hidden="true">
                <polygon points="14,2 25,8.5 14,15 3,8.5" fill="#d2e3fc" stroke="#4285f4" stroke-width="1.5" stroke-linejoin="round"/>
                <polygon points="3,8.5 14,15 14,26 3,19.5" fill="#ceead6" stroke="#34a853" stroke-width="1.5" stroke-linejoin="round"/>
                <polygon points="25,8.5 25,19.5 14,26 14,15" fill="#feefc3" stroke="#fbbc04" stroke-width="1.5" stroke-linejoin="round"/>
                <circle cx="14" cy="15" r="2.2" fill="#ea4335"/>
              </svg>
              <span>CodeGenNetta</span>
              <span class="pill" id="versionPill">v1.0.0</span>
            </div>
            <div class="pills" id="statusPills">
              <span class="pill">Loading...</span>
            </div>
          </header>

          <main>
            <div id="keyBanner" class="banner"></div>

            <section class="stats">
              <div class="stat"><div class="label">LLM Provider</div><div class="val" id="statProvider" style="font-size:1rem">—</div></div>
              <div class="stat"><div class="label">Registered Tools</div><div class="val" id="statTools">—</div></div>
              <div class="stat"><div class="label">Specialist Agents</div><div class="val" id="statSpecs">—</div></div>
              <div class="stat"><div class="label">Memories Stored</div><div class="val" id="statMem">—</div></div>
              <div class="stat"><div class="label">Recorded Runs</div><div class="val" id="statRuns">—</div></div>
            </section>

            <nav class="tabs" role="tablist">
              <button class="active" data-tab="run">Run Agent / Migrate</button>
              <button data-tab="runs">Runs &amp; Traces</button>
              <button data-tab="memory">Long-Term Memory</button>
              <button data-tab="tools">Tools &amp; MCP</button>
            </nav>

            <section id="tab-run" class="panel active">
              <div class="card">
                <h2>Launch Migration Run</h2>
                <div class="grid2">
                  <div>
                    <label for="mode">Execution Mode</label>
                    <select id="mode">
                      <option value="migrate">Deterministic Pipeline (migrate)</option>
                      <option value="agent">Autonomous Multi-Agent Supervisor (agent)</option>
                    </select>
                  </div>
                  <div>
                    <label for="solutionName">Output Solution Name <span class="muted">(auto-filled from database)</span></label>
                    <input id="solutionName" value="" placeholder="e.g. ProductsDBApp" />
                  </div>
                  <div>
                    <label for="compat">SQL Server Compatibility Level</label>
                    <select id="compat">
                      <option value="120" selected>120 — SQL Server 2014</option>
                      <option value="130">130 — SQL Server 2016</option>
                      <option value="140">140 — SQL Server 2017</option>
                      <option value="150">150 — SQL Server 2019</option>
                      <option value="160">160 — SQL Server 2022</option>
                    </select>
                  </div>
                  <div>
                    <label for="tables">Tables (optional, comma-separated)</label>
                    <input id="tables" placeholder="Leave blank for all tables" />
                  </div>
                </div>
                <div style="margin-top:12px">
                  <label for="connStr">SQL Server Connection String <span class="muted">(used verbatim for this run; passwords are masked and never logged or stored in reports)</span></label>
                  <div class="conn-row">
                    <input id="connStr" name="cgn_sql_target" type="text" class="masked" autocomplete="off" autocorrect="off" autocapitalize="off" spellcheck="false" data-lpignore="true" data-1p-ignore="true" data-form-type="other" placeholder="Server=...;Database=...;User ID=...;Password=...;TrustServerCertificate=True;" />
                    <button type="button" class="btn secondary" id="connToggleBtn">Show</button>
                    <button type="button" class="btn secondary" id="connClearBtn">Clear</button>
                  </div>
                  <div id="connPreview" class="conn-preview"></div>
                </div>
                <div style="margin-top:12px">
                  <label for="goal">Custom Agent Goal <span class="muted">(optional, used in agent mode)</span></label>
                  <input id="goal" placeholder="Migrate SQL Server 2014 schema to .NET 8 MVC + REST API + InMemory tests" />
                </div>
                <div class="checks">
                  <label><input type="checkbox" id="dryRun" /> Dry Run (simulate without connecting)</label>
                  <label title="Writes the active connection string into the generated appsettings.Development.json (git-ignored) so the downloaded app runs locally right away; appsettings.json stays password-free."><input type="checkbox" id="writeDevConn" checked /> Write connection string to generated app (<code>appsettings.Development.json</code>)</label>
                  <label title="Adds [Required], [StringLength], and [Key] attributes to scaffolded models for client-side validation"><input type="checkbox" id="useDataAnnotations" /> Data Annotations</label>
                  <label title="Keep exact SQL table and column names instead of PascalCase"><input type="checkbox" id="useDatabaseNames" /> Preserve DB Names</label>
                  <label title="Routes simple tasks to Fast, analysis/testing to Balanced, and planning, build repair, or failed turns to Reasoning (with automatic fallback)"><input type="checkbox" id="modelRouting" checked /> Dynamic model routing (3-tier)</label>
                  <label><input type="checkbox" id="fallback" checked /> Fallback to deterministic if no API key</label>
                  <label><input type="checkbox" id="skipApi" /> Skip REST API / Swagger</label>
                  <label><input type="checkbox" id="skipTests" /> Skip xUnit tests</label>
                </div>
                <div class="actions">
                  <button class="btn" id="runBtn">Run Migration</button>
                  <button class="btn lav" id="auditBtn" title="Inspect a messy or legacy SQL Server database for schema risks and generate an approval-gated pre-migration plan to a brand-new database">Audit &amp; Pre-Migrate Legacy DB</button>
                  <button class="btn ok" id="demoBtn">Run Sample Dry-Run</button>
                  <button class="btn secondary" id="doctorBtn">Run Doctor Check</button>
                </div>
              </div>

              <div class="card" id="auditCard" style="display:none;border-top:4px solid #c58af9">
                <div style="display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap">
                  <h2 id="auditTitle" style="margin:0">Legacy Schema Audit &amp; Staging Pre-Migration Plan</h2>
                  <button type="button" class="btn secondary" id="auditDismissBtn" style="padding:6px 14px;font-size:0.8rem">Dismiss</button>
                </div>
                <div id="auditSummaryPills" class="audit-summary"></div>
                <p id="auditSummaryText" class="muted" style="margin:0 0 12px"></p>
                <div id="auditIssuesWrap" style="overflow-x:auto;margin-bottom:14px"></div>
                <div class="grid2" style="margin-bottom:10px">
                  <div>
                    <label for="preMigTargetDb">New Target Staging Database Name <span class="muted">(must not exist; source DB stays untouched)</span></label>
                    <input id="preMigTargetDb" placeholder="e.g. LegacyDb_Modernized" />
                  </div>
                  <div style="display:flex;align-items:flex-end;gap:12px;flex-wrap:wrap">
                    <label style="display:flex;align-items:center;gap:7px;margin:0 0 8px;cursor:pointer">
                      <input type="checkbox" id="preMigCopyData" checked style="width:auto;accent-color:var(--accent)" />
                      Copy data into new database
                    </label>
                    <button type="button" class="btn secondary" id="replanBtn" style="margin-bottom:2px">Re-plan SQL</button>
                  </div>
                </div>
                <details open style="margin-bottom:8px">
                  <summary>Preview <code>01_create_schema.sql</code> (New Staging DB DDL)</summary>
                  <pre id="auditDdlPre" style="max-height:220px;overflow-y:auto"></pre>
                </details>
                <details style="margin-bottom:8px">
                  <summary>Preview <code>02_copy_data.sql</code> (Type-Safe Data Copy)</summary>
                  <pre id="auditCopyPre" style="max-height:200px;overflow-y:auto"></pre>
                </details>
                <details style="margin-bottom:8px">
                  <summary>Preview <code>03_verify_counts.sql</code> (Row-Count Verification)</summary>
                  <pre id="auditVerifyPre" style="max-height:160px;overflow-y:auto"></pre>
                </details>
                <div class="approval-box" id="auditApprovalBox">
                  <strong>Human Approval Required:</strong> Your original database will <strong>never</strong> be altered.
                  Clicking <strong>Approve Pre-Migration &amp; Generate App</strong> below will create the brand-new staging database
                  above, copy your data with modernized types and primary keys, and scaffold the .NET 8 application from the clean database.
                </div>
                <div class="actions">
                  <button type="button" class="btn ok" id="approvePreMigBtn">Approve Pre-Migration &amp; Generate App</button>
                  <button type="button" class="btn secondary" id="cancelPreMigBtn">Cancel / Keep Original DB</button>
                </div>
              </div>

              <div class="card" id="runOutputCard" style="display:none">
                <div style="display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap">
                  <h2 id="runOutputTitle">Result</h2>
                  <div class="actions" style="margin:0" id="runOutputActions"></div>
                </div>
                <div id="runOutputNote" class="banner" style="margin:10px 0"></div>
                <details id="runProgressWrap" style="display:none;margin:8px 0">
                  <summary id="runProgressSummary">Live Progress Log</summary>
                  <pre id="runProgressPre" style="max-height:260px;overflow-y:auto"></pre>
                </details>
                <pre id="runOutputPre"></pre>
              </div>
            </section>

            <section id="tab-runs" class="panel">
              <div class="card">
                <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:10px">
                  <h2 style="margin:0">Recent Runs</h2>
                  <button class="btn secondary" id="refreshRunsBtn">Refresh</button>
                </div>
                <div style="overflow-x:auto">
                  <table>
                    <thead><tr><th>Run ID</th><th>Mode</th><th>Status</th><th>Solution (DB)</th><th>Duration</th><th>Tokens</th><th></th></tr></thead>
                    <tbody id="runsBody"><tr><td colspan="7" class="muted">Loading...</td></tr></tbody>
                  </table>
                </div>
              </div>
              <div class="card" id="traceCard" style="display:none">
                <h2 id="traceTitle">OpenTelemetry Trace</h2>
                <pre id="traceTree"></pre>
                <details><summary>Raw Span JSON</summary><pre id="traceJson"></pre></details>
              </div>
            </section>

            <section id="tab-memory" class="panel">
              <div class="card">
                <h2>Search Long-Term Memory</h2>
                <div style="display:flex;gap:10px;flex-wrap:wrap">
                  <input id="memQuery" placeholder="Search rules &amp; lessons (e.g. OPENJSON, keyless, InMemory)..." style="flex:1;min-width:220px" />
                  <button class="btn" id="memSearchBtn">Search</button>
                  <button class="btn secondary" id="memSeedBtn">Seed Defaults</button>
                </div>
              </div>
              <div class="card">
                <h2>Add Lesson</h2>
                <div class="grid2">
                  <div><label for="memCat">Category</label><select id="memCat"><option>lesson</option><option>rule</option><option>error_fix</option><option>entity_note</option></select></div>
                  <div><label for="memScope">Scope (database or global)</label><input id="memScope" value="global" /></div>
                </div>
                <div style="margin-top:10px"><label for="memContent">Content</label><input id="memContent" placeholder="e.g. LegacyOrderView has no primary key; skip CRUD scaffolding." /></div>
                <div class="actions"><button class="btn secondary" id="memAddBtn">Save Memory</button></div>
              </div>
              <div id="memList"></div>
            </section>

            <section id="tab-tools" class="panel">
              <div class="card">
                <h2>MCP JSON-RPC 2.0 Explorer (<code>POST /mcp</code>)</h2>
                <div class="actions" style="margin-top:0;margin-bottom:10px">
                  <button class="btn secondary mcp-preset" data-method="initialize">initialize</button>
                  <button class="btn secondary mcp-preset" data-method="tools/list">tools/list</button>
                  <button class="btn secondary mcp-preset" data-method="resources/list">resources/list</button>
                  <button class="btn secondary mcp-preset" data-method="resources/read">resources/read (memories)</button>
                  <button class="btn secondary mcp-preset" data-method="prompts/list">prompts/list</button>
                </div>
                <textarea id="mcpReq" rows="3">{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}</textarea>
                <div class="actions"><button class="btn" id="mcpSendBtn">Send Request</button></div>
                <pre id="mcpResp" style="display:none;margin-top:12px"></pre>
              </div>
              <div class="card">
                <h2>Specialist Sub-Agents</h2>
                <div class="grid2" id="specList"></div>
              </div>
              <div class="card">
                <h2>Registered Tools (<span id="toolsCount">0</span>)</h2>
                <div id="toolsList"></div>
              </div>
            </section>
          </main>

          <footer class="app-footer" aria-label="Documentation and specifications">
            <span class="spec-dark-links">
              <a href="/docs" draggable="false">Docs &amp; Specs</a>
            </span>
          </footer>

          <script>
            const $ = id => document.getElementById(id);
            const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));

            document.querySelectorAll('nav.tabs button').forEach(btn => {
              btn.addEventListener('click', () => {
                document.querySelectorAll('nav.tabs button').forEach(b => b.classList.remove('active'));
                document.querySelectorAll('.panel').forEach(p => p.classList.remove('active'));
                btn.classList.add('active');
                $('tab-' + btn.dataset.tab).classList.add('active');
                if (btn.dataset.tab === 'runs') loadRuns();
                if (btn.dataset.tab === 'memory') loadMemory();
                if (btn.dataset.tab === 'tools') loadTools();
              });
            });

            function formatHttpError(status, data, fallback) {
              if (status === 502 || status === 503 || status === 504) {
                const label = (data && (data.error || data.raw)) || fallback || 'Service Unavailable';
                return `HTTP ${status} — ${String(label).trim()}. The Cloud Run container likely restarted, ran out of memory, or hit the request timeout while scaffolding. For large databases, try entering a subset of tables in the Tables box (e.g. Orders,Products), or check Cloud Run Logs.`;
              }
              return (data && (data.error || data.raw)) || fallback || ('HTTP ' + status);
            }

            async function api(url, opts) {
              const res = await fetch(url, opts);
              const text = await res.text();
              let data;
              try { data = JSON.parse(text); } catch { data = { raw: text }; }
              if (!res.ok) throw new Error(formatHttpError(res.status, data, res.statusText));
              return data;
            }

            let defaultConnectionConfigured = false;
            let defaultConnectionServer = '';
            let defaultConnectionDatabase = '';
            let solutionNameEdited = false;
            const supportsTextSecurity = typeof CSS !== 'undefined' && typeof CSS.supports === 'function' && CSS.supports('-webkit-text-security', 'disc');
            let connMasked = true;

            function suggestSolutionName(dbName) {
              if (!dbName || dbName.toLowerCase() === 'unknown') return '';
              const parts = dbName.trim().split(/[^A-Za-z0-9]+/).filter(Boolean);
              if (!parts.length) return '';
              let name = parts.map(p => p[0].toUpperCase() + p.slice(1)).join('');
              if (/^\d/.test(name)) name = 'Db' + name;
              if (name.length > 90) name = name.slice(0, 90);
              if (!(name.length > 3 && name.toLowerCase().endsWith('app'))) name += 'App';
              return name;
            }

            function setConnMasked(masked) {
              connMasked = masked;
              const el = $('connStr');
              if (supportsTextSecurity) {
                el.type = 'text';
                el.classList.toggle('masked', masked);
              } else {
                el.classList.remove('masked');
                el.setAttribute('autocomplete', masked ? 'new-password' : 'off');
                el.type = masked ? 'password' : 'text';
              }
              $('connToggleBtn').textContent = masked ? 'Show' : 'Hide';
            }

            function parseConnTarget(raw) {
              const servers = [];
              const databases = [];
              let integratedAuth = false;
              const re = /(?:^|;)\s*([^=;]+?)\s*=\s*("(?:""|[^"])*"|'(?:''|[^'])*'|[^;]*)/g;
              let m;
              while ((m = re.exec(raw)) !== null) {
                const key = m[1].trim().replace(/\s+/g, ' ').toLowerCase();
                let val = m[2].trim();
                if (val.length >= 2 && val[0] === '"' && val[val.length - 1] === '"') val = val.slice(1, -1).replace(/""/g, '"');
                else if (val.length >= 2 && val[0] === "'" && val[val.length - 1] === "'") val = val.slice(1, -1).replace(/''/g, "'");
                if (!val) continue;
                if (key === 'server' || key === 'data source' || key === 'addr' || key === 'address' || key === 'network address') {
                  if (!servers.some(x => x.toLowerCase() === val.toLowerCase())) servers.push(val);
                } else if (key === 'database' || key === 'initial catalog') {
                  if (!databases.some(x => x.toLowerCase() === val.toLowerCase())) databases.push(val);
                } else if (key === 'trusted_connection' || key === 'integrated security') {
                  const lv = val.toLowerCase();
                  if (lv === 'true' || lv === 'yes' || lv === 'sspi') integratedAuth = true;
                }
              }
              return { servers, databases, integratedAuth };
            }

            function updateConnPreview() {
              const raw = $('connStr').value.trim();
              const out = $('connPreview');
              const clearBtn = $('connClearBtn');
              if (!raw) {
                clearBtn.textContent = 'Clear';
                clearBtn.disabled = true;
                if (defaultConnectionConfigured) {
                  if (!solutionNameEdited && defaultConnectionDatabase && defaultConnectionDatabase.toLowerCase() !== 'unknown') {
                    $('solutionName').value = suggestSolutionName(defaultConnectionDatabase);
                  }
                  const srv = esc(defaultConnectionServer || '(server-configured)');
                  const db = esc(defaultConnectionDatabase || '(server-configured)');
                  out.innerHTML = `<div class="default-db-notice"><strong>Default demo database active</strong> &rarr; Server: <strong>${srv}</strong> | Database: <strong>${db}</strong> <span class="muted">(credentials stored securely on the server)</span>.<br/>If you leave this box blank and run a migration, you will get the <strong>default app generated from this shared demo database &mdash; not your own</strong>. Paste your own SQL Server connection string above to replace it and generate an app from your own database.</div>`;
                } else {
                  if (!solutionNameEdited) $('solutionName').value = '';
                  out.innerHTML = 'No connection string entered yet. Enter one for &ldquo;Run Migration&rdquo;, or click &ldquo;Run Sample Dry-Run&rdquo;.';
                }
                return;
              }
              clearBtn.disabled = false;
              clearBtn.textContent = defaultConnectionConfigured ? 'Reset to Default' : 'Clear';
              const parsed = parseConnTarget(raw);
              const server = parsed.servers.length ? parsed.servers[parsed.servers.length - 1] : '(not specified)';
              const db = parsed.databases.length ? parsed.databases[parsed.databases.length - 1] : '(not specified)';
              if (!solutionNameEdited && parsed.databases.length === 1) {
                $('solutionName').value = suggestSolutionName(parsed.databases[0]);
              }
              let html = `Will send &rarr; Server: <strong>${esc(server)}</strong> | Database: <strong>${esc(db)}</strong> <span class="muted">(custom; ${raw.length} chars; credentials hidden)</span>`;
              if (parsed.databases.length > 1 || parsed.servers.length > 1) {
                const details = [];
                if (parsed.servers.length > 1) details.push('Servers: ' + parsed.servers.join(', '));
                if (parsed.databases.length > 1) details.push('Databases: ' + parsed.databases.join(', '));
                html += `<span class="err-text">Multiple entries detected (${esc(details.join('; '))}). Click Clear and paste a single connection string.</span>`;
              } else {
                const ls = server.toLowerCase();
                const isLocal = ls === 'localhost' || ls.startsWith('localhost\\') || ls.startsWith('localhost,') || ls === '.' || ls.startsWith('.\\') || ls.startsWith('(local)') || ls.startsWith('(localdb)') || ls.startsWith('127.0.0.1') || ls.includes('\\sqlexpress');
                if (isLocal || parsed.integratedAuth) {
                  html += '<span class="warn-text">Note: local hosts, SQLEXPRESS, and Windows Auth (Trusted_Connection=True) cannot be reached from Cloud Run &mdash; fine for Dry Run, or use a network-reachable SQL Server with User ID / Password for a live run.</span>';
                }
              }
              out.innerHTML = html;
            }

            $('solutionName').addEventListener('input', () => { solutionNameEdited = $('solutionName').value.trim().length > 0; });
            $('connStr').addEventListener('input', updateConnPreview);
            $('connStr').addEventListener('change', updateConnPreview);
            $('connToggleBtn').onclick = () => setConnMasked(!connMasked);
            $('connClearBtn').onclick = () => { $('connStr').value = ''; updateConnPreview(); $('connStr').focus(); };
            window.addEventListener('pageshow', updateConnPreview);
            setConnMasked(true);
            updateConnPreview();
            setTimeout(updateConnPreview, 250);

            async function loadStatus() {
              const s = await api('/api/status');
              defaultConnectionConfigured = !!s.defaultConnectionConfigured;
              defaultConnectionServer = s.defaultConnectionServer || '';
              defaultConnectionDatabase = s.defaultConnectionDatabase || '';
              $('connStr').placeholder = defaultConnectionConfigured
                ? `Default demo database (${defaultConnectionDatabase || 'configured'}) — paste your own connection string to replace it`
                : 'Server=...;Database=...;User ID=...;Password=...;TrustServerCertificate=True;';
              updateConnPreview();
              $('versionPill').textContent = 'v' + s.version;
              const provEl = $('statProvider');
              if (s.geminiConfigured || s.anthropicConfigured || s.openAiConfigured) {
                provEl.textContent = s.modelRoutingEnabled && s.modelTiers ? `${s.provider} (3-tier)` : `${s.provider} / ${s.model}`;
                provEl.title = s.modelTiers ? `Fast: ${s.modelTiers.fast} | Balanced: ${s.modelTiers.balanced} | Reasoning: ${s.modelTiers.reasoning}` : '';
              } else {
                provEl.textContent = 'Deterministic';
                provEl.title = '';
              }
              $('statTools').textContent = s.toolCount;
              $('statSpecs').textContent = s.specialists.length;
              $('statMem').textContent = s.memoryCount;
              $('statRuns').textContent = s.runCount;
              $('statusPills').innerHTML = [
                `<span class="pill ${s.geminiConfigured ? 'ok' : ''}">Gemini: ${s.geminiConfigured ? 'ready' : 'not set'}</span>`,
                `<span class="pill ${s.anthropicConfigured ? 'ok' : ''}">Claude: ${s.anthropicConfigured ? 'ready' : 'not set'}</span>`,
                `<span class="pill ${s.openAiConfigured ? 'ok' : ''}">OpenAI: ${s.openAiConfigured ? 'ready' : 'not set'}</span>`,
                `<span class="pill ${s.modelRoutingEnabled ? 'ok' : ''}" title="${esc(s.modelTiers ? `Fast: ${s.modelTiers.fast} · Balanced: ${s.modelTiers.balanced} · Reasoning: ${s.modelTiers.reasoning}` : 'Dynamic routing by task complexity')}">Routing: ${s.modelRoutingEnabled ? '3-tier' : 'static'}</span>`,
                `<span class="pill ${s.otlpConfigured ? 'ok' : ''}">OTel: ${s.otlpConfigured ? 'OTLP' : 'local JSONL'}</span>`,
                `<span class="pill ok">MCP: ${s.mcpMutationsAllowed ? 'read/write' : 'read-only'}</span>`
              ].join('');

              const banner = $('keyBanner');
              if (!s.geminiConfigured && !s.anthropicConfigured && !s.openAiConfigured) {
                banner.textContent = 'No LLM API key is configured on this Cloud Run service yet. Deterministic migrations, legacy DB auditing, dry-runs, doctor, memory, traces, and MCP all work now. Set GEMINI_API_KEY, ANTHROPIC_API_KEY, or OPENAI_API_KEY in Cloud Run environment variables/secrets to enable the autonomous multi-agent supervisor.';
                banner.classList.add('show');
              } else {
                banner.classList.remove('show');
              }

              $('specList').innerHTML = s.specialists.map(sp =>
                `<div class="mem-item"><strong>${esc(sp.name)}</strong> <span class="pill">${sp.toolCount} tools</span> ${sp.defaultTier ? `<span class="pill ok">tier: ${esc(sp.defaultTier)}</span>` : ''}<p class="muted" style="margin:6px 0 0">${esc(sp.description)}</p></div>`
              ).join('');
            }

            async function startRun(override) {
              const btn = $('runBtn'); const demo = $('demoBtn');
              const progressWrap = $('runProgressWrap');
              const progressPre = $('runProgressPre');
              const progressSummary = $('runProgressSummary');
              const note = $('runOutputNote');
              btn.disabled = demo.disabled = true;
              $('runOutputCard').style.display = 'block';
              $('runOutputTitle').textContent = 'Starting...';
              $('runOutputActions').innerHTML = '';
              note.className = 'banner';
              note.textContent = '';
              progressWrap.style.display = 'none';
              progressWrap.open = false;
              progressPre.textContent = '';
              progressSummary.textContent = 'Live Progress Log';
              $('runOutputPre').textContent = 'Connecting to server...';
              let eventCount = 0;
              function appendLog(line) {
                eventCount++;
                const ts = new Date().toTimeString().slice(0, 8);
                progressPre.textContent += (progressPre.textContent ? '\n' : '') + `[${ts}] ${line}`;
                progressPre.scrollTop = progressPre.scrollHeight;
                progressSummary.textContent = `Live Progress Log (${eventCount} events)`;
              }
              try {
                const rawConn = $('connStr').value.trim();
                if (!override && !rawConn && !defaultConnectionConfigured) {
                  throw new Error("Enter a SQL Server connection string above, or click 'Run Sample Dry-Run'.");
                }
                const tables = $('tables').value.split(',').map(x => x.trim()).filter(Boolean);
                const payload = override || {
                  mode: $('mode').value,
                  solutionName: $('solutionName').value.trim(),
                  compatibilityLevel: parseInt($('compat').value, 10),
                  connectionString: rawConn,
                  useSample: false,
                  goal: $('goal').value.trim() || null,
                  dryRun: $('dryRun').checked,
                  writeDevConnectionString: $('writeDevConn').checked,
                  useDataAnnotations: $('useDataAnnotations').checked,
                  useDatabaseNames: $('useDatabaseNames').checked,
                  enableModelRouting: $('modelRouting').checked,
                  fallbackToDeterministic: $('fallback').checked,
                  skipApi: $('skipApi').checked,
                  skipTests: $('skipTests').checked,
                  tables
                };
                const httpRes = await fetch('/api/runs/stream', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify(payload)
                });
                if (!httpRes.ok) {
                  const errText = await httpRes.text();
                  let errData;
                  try { errData = JSON.parse(errText); } catch { errData = { raw: errText }; }
                  throw new Error(formatHttpError(httpRes.status, errData, httpRes.statusText));
                }

                progressWrap.style.display = 'block';
                progressWrap.open = true;
                $('runOutputTitle').textContent = 'Running...';
                $('runOutputPre').textContent = 'Streaming live progress above — full report will appear here when finished...';

                let finalResult = null;
                let streamError = null;
                const handleEvent = ev => {
                  if (ev.type === 'started') {
                    $('runOutputTitle').textContent = `Running ${ev.runId}...`;
                    appendLog(`Started ${ev.runId} (${ev.mode}, ${ev.dryRun ? 'dry-run' : 'live'}) — database "${ev.database}" -> ${ev.solutionName}`);
                  } else if (ev.type === 'progress') {
                    $('runOutputTitle').textContent = `Running — ${ev.step}...`;
                    appendLog(`${ev.step} [${ev.state}]: ${ev.detail}`);
                  } else if (ev.type === 'result') {
                    finalResult = ev.payload;
                  } else if (ev.type === 'error') {
                    streamError = ev.error || 'Unknown server error.';
                  }
                };
                const parseFrame = frame => {
                  for (const line of frame.split('\n')) {
                    if (line.startsWith('data: ')) {
                      try { handleEvent(JSON.parse(line.slice(6))); } catch { }
                    }
                  }
                };

                if (httpRes.body && typeof httpRes.body.getReader === 'function') {
                  const reader = httpRes.body.getReader();
                  const decoder = new TextDecoder();
                  let buffer = '';
                  while (true) {
                    const { value, done } = await reader.read();
                    if (done) break;
                    buffer += decoder.decode(value, { stream: true }).replace(/\r\n/g, '\n');
                    let idx;
                    while ((idx = buffer.indexOf('\n\n')) !== -1) {
                      parseFrame(buffer.slice(0, idx));
                      buffer = buffer.slice(idx + 2);
                    }
                  }
                  if (buffer.trim()) parseFrame(buffer);
                } else {
                  parseFrame((await httpRes.text()).replace(/\r\n/g, '\n'));
                }

                if (streamError) throw new Error(streamError);
                if (!finalResult) {
                  throw new Error('Connection closed before the run finished. The Cloud Run container likely restarted, ran out of memory, or hit the request timeout. Check the last line of the progress log above — for large databases, try filtering a subset of tables in the Tables box.');
                }

                const res = finalResult;
                $('runOutputTitle').textContent = `Run ${res.report.runId} — ${res.report.status}`;
                const actions = [`<button class="btn secondary" onclick="viewTrace('${esc(res.report.runId)}', true)">View Trace</button>`];
                const failed = res.report && res.report.status === 'failed';
                if (res.downloadUrl) {
                  actions.push(failed
                    ? `<a class="btn secondary" href="${esc(res.downloadUrl)}" style="text-decoration:none">Download Partial .zip</a>`
                    : `<a class="btn ok" href="${esc(res.downloadUrl)}" style="text-decoration:none">Download .zip</a>`);
                }
                $('runOutputActions').innerHTML = actions.join('');
                if (res.dryRun || payload.dryRun) {
                  note.className = 'banner show';
                  note.textContent = 'Dry run only — no database connection was opened and no files were generated. Uncheck "Dry Run" and click "Run Migration" to read your schema and generate the downloadable .zip.';
                  progressWrap.open = false;
                } else if (failed) {
                  note.className = 'banner show';
                  note.textContent = 'Migration failed before finishing. Inspect the progress log and error below (for Cloud Run, make sure your SQL Server is network-reachable and uses SQL authentication).';
                  progressWrap.open = true;
                } else if (res.downloadUrl) {
                  note.className = 'banner ok show';
                  const usedDefault = res.connectionTarget && res.connectionTarget.source === 'env';
                  const sourceText = usedDefault
                    ? `the default demo database "${res.report.database}" (not your own — paste your own connection string above to target your database)`
                    : `database "${res.report.database}"`;
                  const cfgText = res.writeDevConnectionString
                    ? 'appsettings.Development.json is pre-configured for local runs (git-ignored; appsettings.json stays password-free).'
                    : 'Follow its README.md to configure your connection string and run it.';
                  note.textContent = `Generated ${res.report.outputName} from ${sourceText}. Click "Download .zip" — ${cfgText}`;
                  progressWrap.open = false;
                }
                $('runOutputPre').textContent = JSON.stringify(res, null, 2);
                loadStatus();
              } catch (e) {
                $('runOutputTitle').textContent = 'Run Failed';
                note.className = 'banner show';
                note.textContent = e.message;
                if (eventCount > 0) progressWrap.open = true;
                $('runOutputPre').textContent = e.message;
              } finally {
                btn.disabled = demo.disabled = false;
              }
            }

            let currentAuditState = null;

            async function runLegacyAudit(customTargetDb, customCopyData) {
              const auditBtn = $('auditBtn');
              const replanBtn = $('replanBtn');
              auditBtn.disabled = replanBtn.disabled = true;
              const card = $('auditCard');
              card.style.display = 'block';
              $('auditTitle').textContent = 'Auditing SQL Server Schema...';
              $('auditSummaryPills').innerHTML = '<span class="pill">Inspecting sys.tables, columns, keys, types, and FKs...</span>';
              $('auditSummaryText').textContent = '';
              $('auditIssuesWrap').innerHTML = '';
              $('auditDdlPre').textContent = 'Generating modernized DDL...';
              $('auditCopyPre').textContent = '';
              $('auditVerifyPre').textContent = '';
              $('approvePreMigBtn').disabled = true;

              try {
                const rawConn = $('connStr').value.trim();
                const useSample = $('dryRun').checked || (!rawConn && !defaultConnectionConfigured);
                const tables = $('tables').value.split(',').map(x => x.trim()).filter(Boolean);
                const data = await api('/api/database/audit', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({
                    connectionString: rawConn || null,
                    useSample,
                    tables,
                    targetDatabase: customTargetDb || null,
                    copyData: customCopyData !== undefined ? customCopyData : $('preMigCopyData').checked
                  })
                });

                currentAuditState = data;
                const a = data.audit;
                const p = data.plan;
                $('auditTitle').textContent = data.samplePreview
                  ? `Sample Messy Legacy DB Audit — ${a.databaseName}`
                  : `Legacy Schema Audit — ${a.databaseName} (${data.sourceServer})`;
                $('auditSummaryPills').innerHTML = [
                  `<span class="pill ${a.healthScore >= 85 ? 'ok' : a.healthScore >= 60 ? 'warn' : 'err'}">Source Health: ${a.healthScore}/100</span>`,
                  `<span class="pill ok">Projected After Pre-Migration: ${p.projectedHealthScore}/100</span>`,
                  `<span class="pill">Tables: ${a.tableCount} &middot; Views: ${a.viewCount}</span>`,
                  `<span class="pill ${a.blockingCount > 0 ? 'err' : 'ok'}">Blocking: ${a.blockingCount}</span>`,
                  `<span class="pill ${a.warningCount > 0 ? 'warn' : 'ok'}">Warnings: ${a.warningCount}</span>`,
                  `<span class="pill ${a.preMigrationRecommended ? 'warn' : 'ok'}">${a.preMigrationRecommended ? 'Pre-Migration Recommended' : 'Ready for Direct Scaffold'}</span>`
                ].join('');
                $('auditSummaryText').textContent = a.summary;

                if (a.issues && a.issues.length) {
                  $('auditIssuesWrap').innerHTML = `<table>
                    <thead><tr><th>Severity</th><th>Kind</th><th>Object</th><th>Issue</th><th>Recommended Fix</th></tr></thead>
                    <tbody>${a.issues.map(i => {
                      const obj = i.column ? `${i.schema}.${i.table}.${i.column}` : `${i.schema}.${i.table}`;
                      return `<tr>
                        <td><span class="badge ${esc(i.severity)}">${esc(i.severity)}</span></td>
                        <td><code>${esc(i.kind)}</code></td>
                        <td><code>${esc(obj)}</code></td>
                        <td>${esc(i.description)}</td>
                        <td>${esc(i.recommendedFix)}</td>
                      </tr>`;
                    }).join('')}</tbody>
                  </table>`;
                } else {
                  $('auditIssuesWrap').innerHTML = '<div class="banner ok show">No legacy schema anti-patterns detected. You can scaffold directly or still stage into a clean copy.</div>';
                }

                $('preMigTargetDb').value = p.targetDatabase;
                $('preMigCopyData').checked = !!p.copyData;
                $('auditDdlPre').textContent = p.ddlScript || '-- (no DDL)';
                $('auditCopyPre').textContent = p.dataCopyScript || '-- (data copy disabled)';
                $('auditVerifyPre').textContent = p.verificationScript || '-- (no verification SQL)';

                if (data.samplePreview) {
                  $('auditApprovalBox').innerHTML = '<strong>Sample Preview Only:</strong> Uncheck <em>Dry Run</em> and enter a live SQL Server connection string (or use the configured default database) to run a live audit and unlock human-approved staging pre-migration.';
                  $('approvePreMigBtn').disabled = true;
                } else {
                  $('auditApprovalBox').innerHTML = `<strong>Human Approval Required:</strong> Your original database <code>${esc(data.sourceDatabase)}</code> will <strong>never</strong> be altered. Approving creates brand-new database <code>${esc(p.targetDatabase)}</code>, ${p.copyData ? 'copies data with modernized types/keys,' : 'creates schema only,'} and scaffolds the .NET 8 app from <code>${esc(p.targetDatabase)}</code>.`;
                  $('approvePreMigBtn').disabled = false;
                }
              } catch (e) {
                currentAuditState = null;
                $('auditTitle').textContent = 'Schema Audit Failed';
                $('auditSummaryPills').innerHTML = '<span class="pill err">Error</span>';
                $('auditSummaryText').textContent = e.message;
                $('auditDdlPre').textContent = e.message;
              } finally {
                auditBtn.disabled = replanBtn.disabled = false;
              }
            }

            $('auditBtn').onclick = () => runLegacyAudit();
            $('replanBtn').onclick = () => runLegacyAudit($('preMigTargetDb').value.trim(), $('preMigCopyData').checked);
            $('auditDismissBtn').onclick = $('cancelPreMigBtn').onclick = () => {
              $('auditCard').style.display = 'none';
              currentAuditState = null;
            };
            $('approvePreMigBtn').onclick = () => {
              if (!currentAuditState || !currentAuditState.approvalToken) return;
              const typedTarget = $('preMigTargetDb').value.trim();
              const typedCopy = $('preMigCopyData').checked;
              if (typedTarget !== currentAuditState.targetDatabase || typedCopy !== currentAuditState.copyData) {
                alert('Target database name or Copy Data changed after audit. Click "Re-plan SQL" first so you review the exact SQL before approving.');
                return;
              }
              const rawConn = $('connStr').value.trim();
              const tables = $('tables').value.split(',').map(x => x.trim()).filter(Boolean);
              const solName = $('solutionName').value.trim() || suggestSolutionName(currentAuditState.targetDatabase);
              $('auditCard').style.display = 'none';
              startRun({
                mode: $('mode').value,
                solutionName: solName,
                compatibilityLevel: parseInt($('compat').value, 10),
                connectionString: rawConn,
                useSample: false,
                goal: $('goal').value.trim() || null,
                dryRun: false,
                writeDevConnectionString: $('writeDevConn').checked,
                useDataAnnotations: $('useDataAnnotations').checked,
                useDatabaseNames: $('useDatabaseNames').checked,
                enableModelRouting: $('modelRouting').checked,
                fallbackToDeterministic: $('fallback').checked,
                skipApi: $('skipApi').checked,
                skipTests: $('skipTests').checked,
                tables,
                auditSchema: true,
                preMigrate: true,
                preMigrateTargetDatabase: currentAuditState.targetDatabase,
                preMigrateCopyData: currentAuditState.copyData,
                preMigrationApproved: true,
                preMigrationApprovalToken: currentAuditState.approvalToken
              });
              currentAuditState = null;
            };

            $('runBtn').onclick = () => startRun(null);
            $('demoBtn').onclick = () => startRun({ mode: 'migrate', solutionName: 'NorthwindApp', compatibilityLevel: 120, dryRun: true, useSample: true });
            $('doctorBtn').onclick = async () => {
              $('runOutputCard').style.display = 'block';
              $('runOutputTitle').textContent = 'Doctor Diagnostics';
              $('runOutputActions').innerHTML = '';
              $('runOutputNote').className = 'banner';
              $('runOutputNote').textContent = '';
              $('runProgressWrap').style.display = 'none';
              $('runOutputPre').textContent = 'Checking dotnet SDK, dotnet-ef, and dotnet-aspnet-codegenerator...';
              try {
                const d = await api('/api/doctor');
                $('runOutputPre').textContent = JSON.stringify(d, null, 2);
              } catch (e) { $('runOutputPre').textContent = e.message; }
            };

            async function loadRuns() {
              const rows = await api('/api/runs');
              const body = $('runsBody');
              if (!rows.length) { body.innerHTML = '<tr><td colspan="7" class="muted">No runs recorded yet. Try "Run Sample Dry-Run".</td></tr>'; return; }
              body.innerHTML = rows.map(item => {
                const r = item.report;
                const dl = item.downloadable ? `<a class="btn ok" style="padding:4px 8px;font-size:.76rem;text-decoration:none" href="/api/runs/${esc(r.runId)}/download" onclick="event.stopPropagation()">ZIP</a>` : '';
                return `<tr class="clickable" onclick="viewTrace('${esc(r.runId)}', false)">
                  <td><code>${esc(r.runId)}</code></td>
                  <td>${esc(r.mode)}</td>
                  <td><span class="badge ${esc(r.status)}">${esc(r.status)}</span></td>
                  <td>${esc(r.outputName)} <span class="muted">(${esc(r.database)})</span></td>
                  <td>${Math.round(r.durationMs)} ms</td>
                  <td>${r.totalTokens}</td>
                  <td>${dl}</td>
                </tr>`;
              }).join('');
            }
            $('refreshRunsBtn').onclick = loadRuns;

            window.viewTrace = async (runId, switchTab) => {
              if (switchTab) document.querySelector('nav.tabs button[data-tab="runs"]').click();
              const t = await api('/api/runs/' + encodeURIComponent(runId) + '/trace');
              $('traceCard').style.display = 'block';
              $('traceTitle').textContent = `OpenTelemetry Trace — ${t.runId} (${t.spanCount} spans)`;
              $('traceTree').textContent = t.tree || 'No spans recorded.';
              $('traceJson').textContent = JSON.stringify(t.spans, null, 2);
            };

            async function loadMemory() {
              const q = $('memQuery').value.trim();
              const url = q ? '/api/memory?q=' + encodeURIComponent(q) : '/api/memory';
              const data = await api(url);
              $('memList').innerHTML = data.items.map(it => {
                const e = it.entry;
                const score = it.score != null ? ` <span class="pill ok">score ${it.score.toFixed(2)}</span>` : '';
                return `<div class="mem-item">
                  <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap">
                    <span class="badge ok">${esc(e.category)}</span>
                    <span class="pill">scope: ${esc(e.scope)}</span>
                    <span class="pill">hits: ${e.hitCount}</span>${score}
                  </div>
                  <p style="margin:8px 0 4px">${esc(e.content)}</p>
                  <div class="muted">${(e.tags || []).map(t => '#' + esc(t)).join(' ')}</div>
                </div>`;
              }).join('') || '<p class="muted">No memories found.</p>';
            }
            $('memSearchBtn').onclick = loadMemory;
            $('memSeedBtn').onclick = async () => { await api('/api/memory/seed', { method: 'POST' }); loadMemory(); loadStatus(); };
            $('memAddBtn').onclick = async () => {
              const content = $('memContent').value.trim();
              if (content.length < 5) return alert('Enter at least 5 characters.');
              await api('/api/memory', { method: 'POST', headers: {'Content-Type':'application/json'}, body: JSON.stringify({ category: $('memCat').value, scope: $('memScope').value.trim(), content }) });
              $('memContent').value = '';
              loadMemory(); loadStatus();
            };

            let toolsLoaded = false;
            async function loadTools() {
              if (toolsLoaded) return;
              const data = await api('/api/tools');
              $('toolsCount').textContent = data.count;
              $('toolsList').innerHTML = data.tools.map(t =>
                `<div class="mem-item">
                  <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap">
                    <code><strong>${esc(t.name)}</strong></code>
                    <span class="badge ${esc(t.riskLevel)}">${esc(t.riskLevel)}</span>
                    ${t.isIdempotent ? '<span class="pill">idempotent</span>' : ''}
                  </div>
                  <p class="muted" style="margin:6px 0 0">${esc(t.description)}</p>
                  <details><summary>JSON Schema</summary><pre>${esc(JSON.stringify(t.inputSchema, null, 2))}</pre></details>
                </div>`
              ).join('');
              toolsLoaded = true;
            }

            const presets = {
              'initialize': { jsonrpc: '2.0', id: 1, method: 'initialize', params: {} },
              'tools/list': { jsonrpc: '2.0', id: 2, method: 'tools/list' },
              'resources/list': { jsonrpc: '2.0', id: 3, method: 'resources/list' },
              'resources/read': { jsonrpc: '2.0', id: 4, method: 'resources/read', params: { uri: 'codegennetta://memories' } },
              'prompts/list': { jsonrpc: '2.0', id: 5, method: 'prompts/list' }
            };
            document.querySelectorAll('.mcp-preset').forEach(b => b.onclick = () => { $('mcpReq').value = JSON.stringify(presets[b.dataset.method]); });
            $('mcpSendBtn').onclick = async () => {
              const pre = $('mcpResp'); pre.style.display = 'block'; pre.textContent = 'Sending...';
              try {
                const res = await fetch('/mcp', { method: 'POST', headers: {'Content-Type':'application/json'}, body: $('mcpReq').value });
                const txt = await res.text();
                try { pre.textContent = JSON.stringify(JSON.parse(txt), null, 2); } catch { pre.textContent = txt; }
              } catch (e) { pre.textContent = e.message; }
            };

            loadStatus().catch(e => { $('statusPills').innerHTML = `<span class="pill err">${esc(e.message)}</span>`; });
          </script>
        </body>
        </html>
        """;
}
