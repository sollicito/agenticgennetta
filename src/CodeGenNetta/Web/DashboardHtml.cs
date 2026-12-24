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
          <style>
            :root {
              --bg: #0b1120; --surface: #111827; --surface2: #1f2937; --border: #334155;
              --text: #e2e8f0; --muted: #94a3b8; --accent: #38bdf8; --accent2: #818cf8;
              --ok: #34d399; --warn: #fbbf24; --err: #f87171; --radius: 10px;
              --mono: ui-monospace, SFMono-Regular, Menlo, Monaco, Consolas, monospace;
              --sans: system-ui, -apple-system, Segoe UI, Roboto, sans-serif;
            }
            * { box-sizing: border-box; }
            body { margin: 0; font-family: var(--sans); background: var(--bg); color: var(--text); line-height: 1.5; }
            header { background: var(--surface); border-bottom: 1px solid var(--border); padding: 14px 24px; display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 12px; }
            .brand { display: flex; align-items: center; gap: 10px; font-weight: 700; font-size: 1.15rem; }
            .brand svg { width: 28px; height: 28px; }
            .pills { display: flex; flex-wrap: wrap; gap: 8px; }
            .pill { font-size: 0.78rem; padding: 4px 10px; border-radius: 999px; background: var(--surface2); border: 1px solid var(--border); color: var(--muted); }
            .pill.ok { color: var(--ok); border-color: rgba(52,211,153,.4); }
            .pill.warn { color: var(--warn); border-color: rgba(251,191,36,.4); }
            .pill.err { color: var(--err); border-color: rgba(248,113,113,.4); }
            main { max-width: 1180px; margin: 24px auto; padding: 0 20px 48px; }
            .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 12px; margin-bottom: 20px; }
            .stat { background: var(--surface); border: 1px solid var(--border); border-radius: var(--radius); padding: 14px 16px; }
            .stat .label { font-size: 0.75rem; color: var(--muted); text-transform: uppercase; letter-spacing: .04em; }
            .stat .val { font-size: 1.45rem; font-weight: 700; margin-top: 4px; color: #f8fafc; }
            nav.tabs { display: flex; gap: 6px; border-bottom: 1px solid var(--border); margin-bottom: 20px; flex-wrap: wrap; }
            nav.tabs button { background: transparent; border: none; color: var(--muted); padding: 10px 16px; cursor: pointer; font-size: 0.92rem; font-weight: 600; border-bottom: 2px solid transparent; }
            nav.tabs button.active { color: var(--accent); border-bottom-color: var(--accent); }
            .panel { display: none; }
            .panel.active { display: block; }
            .card { background: var(--surface); border: 1px solid var(--border); border-radius: var(--radius); padding: 18px 20px; margin-bottom: 16px; }
            h2 { margin: 0 0 12px; font-size: 1.05rem; }
            .grid2 { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 12px; }
            label { display: block; font-size: 0.82rem; color: var(--muted); margin-bottom: 4px; }
            input, select, textarea { width: 100%; background: #0f172a; border: 1px solid var(--border); color: var(--text); border-radius: 6px; padding: 8px 10px; font-family: inherit; font-size: 0.9rem; }
            textarea { font-family: var(--mono); font-size: 0.82rem; resize: vertical; }
            .checks { display: flex; flex-wrap: wrap; gap: 16px; margin: 12px 0; }
            .checks label { display: flex; align-items: center; gap: 6px; margin: 0; color: var(--text); cursor: pointer; }
            .checks input { width: auto; }
            .actions { display: flex; flex-wrap: wrap; gap: 10px; margin-top: 12px; }
            .btn { background: var(--accent); color: #082f49; border: none; border-radius: 6px; padding: 9px 16px; font-weight: 700; cursor: pointer; font-size: 0.88rem; }
            .btn:disabled { opacity: .55; cursor: not-allowed; }
            .btn.secondary { background: var(--surface2); color: var(--text); border: 1px solid var(--border); }
            .btn.ok { background: var(--ok); color: #022c22; }
            pre { background: #020617; border: 1px solid var(--border); border-radius: 8px; padding: 12px; overflow-x: auto; font-family: var(--mono); font-size: 0.8rem; color: #cbd5e1; white-space: pre-wrap; word-break: break-word; }
            table { width: 100%; border-collapse: collapse; font-size: 0.86rem; }
            th, td { text-align: left; padding: 9px 10px; border-bottom: 1px solid var(--border); }
            th { color: var(--muted); font-weight: 600; font-size: 0.76rem; text-transform: uppercase; }
            tr.clickable:hover { background: rgba(56,189,248,.07); cursor: pointer; }
            .badge { display: inline-block; font-size: 0.72rem; font-weight: 700; padding: 2px 8px; border-radius: 999px; text-transform: uppercase; }
            .badge.ReadOnly, .badge.succeeded, .badge.ok { background: rgba(52,211,153,.15); color: var(--ok); }
            .badge.Mutating, .badge.succeeded_with_warnings, .badge.stopped { background: rgba(251,191,36,.15); color: var(--warn); }
            .badge.Destructive, .badge.failed { background: rgba(248,113,113,.15); color: var(--err); }
            .muted { color: var(--muted); font-size: 0.84rem; }
            details { margin-top: 6px; }
            summary { cursor: pointer; color: var(--accent); font-size: 0.8rem; }
            .mem-item { border: 1px solid var(--border); border-radius: 8px; padding: 12px; margin-bottom: 10px; background: #0f172a; }
            .banner { padding: 10px 14px; border-radius: 8px; margin-bottom: 16px; font-size: 0.86rem; border: 1px solid rgba(251,191,36,.4); background: rgba(251,191,36,.08); color: #fde68a; display: none; }
            .banner.show { display: block; }
            .banner.ok { border-color: rgba(52,211,153,.4); background: rgba(52,211,153,.08); color: #a7f3d0; }
            .conn-row { display: flex; gap: 8px; align-items: stretch; flex-wrap: wrap; }
            .conn-row input { flex: 1; min-width: 240px; font-family: var(--mono); font-size: 0.84rem; }
            .conn-row input.masked { -webkit-text-security: disc; }
            .conn-row .btn { white-space: nowrap; padding: 8px 12px; font-size: 0.82rem; }
            .conn-preview { margin-top: 6px; font-size: 0.8rem; color: var(--muted); font-family: var(--mono); }
            .conn-preview strong { color: var(--text); }
            .conn-preview .warn-text { color: var(--warn); display: block; margin-top: 2px; font-family: var(--sans); }
            .conn-preview .err-text { color: var(--err); display: block; margin-top: 2px; font-family: var(--sans); }
          </style>
        </head>
        <body>
          <header>
            <div class="brand">
              <svg viewBox="0 0 24 24" fill="none" stroke="url(#g)" stroke-width="2">
                <defs><linearGradient id="g" x1="0" y1="0" x2="24" y2="24"><stop stop-color="#38bdf8"/><stop offset="1" stop-color="#818cf8"/></linearGradient></defs>
                <polygon points="12 2 22 8.5 22 15.5 12 22 2 15.5 2 8.5 12 2"/><line x1="12" y1="22" x2="12" y2="15.5"/>
                <polyline points="22 8.5 12 15.5 2 8.5"/>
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
                  <label for="connStr">SQL Server Connection String <span class="muted">(used verbatim for this run; passwords are masked and never persisted)</span></label>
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
                  <label title="Adds [Required], [StringLength], and [Key] attributes to scaffolded models for client-side validation"><input type="checkbox" id="useDataAnnotations" /> Data Annotations</label>
                  <label title="Keep exact SQL table and column names instead of PascalCase"><input type="checkbox" id="useDatabaseNames" /> Preserve DB Names</label>
                  <label><input type="checkbox" id="fallback" checked /> Fallback to deterministic if no API key</label>
                  <label><input type="checkbox" id="skipApi" /> Skip REST API / Swagger</label>
                  <label><input type="checkbox" id="skipTests" /> Skip xUnit tests</label>
                </div>
                <div class="actions">
                  <button class="btn" id="runBtn">Run Migration</button>
                  <button class="btn ok" id="demoBtn">Run Sample Dry-Run</button>
                  <button class="btn secondary" id="doctorBtn">Run Doctor Check</button>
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
              if (!raw) {
                if (!solutionNameEdited) $('solutionName').value = '';
                out.innerHTML = defaultConnectionConfigured
                  ? 'Blank &mdash; will use the server-configured <strong>CODEGENNETTA_CONNECTION_STRING</strong>.'
                  : 'No connection string entered yet. Enter one for &ldquo;Run Migration&rdquo;, or click &ldquo;Run Sample Dry-Run&rdquo;.';
                return;
              }
              const parsed = parseConnTarget(raw);
              const server = parsed.servers.length ? parsed.servers[parsed.servers.length - 1] : '(not specified)';
              const db = parsed.databases.length ? parsed.databases[parsed.databases.length - 1] : '(not specified)';
              if (!solutionNameEdited && parsed.databases.length === 1) {
                $('solutionName').value = suggestSolutionName(parsed.databases[0]);
              }
              let html = `Will send &rarr; Server: <strong>${esc(server)}</strong> | Database: <strong>${esc(db)}</strong> <span class="muted">(${raw.length} chars; credentials hidden)</span>`;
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
              updateConnPreview();
              $('versionPill').textContent = 'v' + s.version;
              $('statProvider').textContent = s.geminiConfigured || s.openAiConfigured ? `${s.provider} / ${s.model}` : 'Deterministic';
              $('statTools').textContent = s.toolCount;
              $('statSpecs').textContent = s.specialists.length;
              $('statMem').textContent = s.memoryCount;
              $('statRuns').textContent = s.runCount;
              $('statusPills').innerHTML = [
                `<span class="pill ${s.geminiConfigured ? 'ok' : ''}">Gemini: ${s.geminiConfigured ? 'ready' : 'not set'}</span>`,
                `<span class="pill ${s.openAiConfigured ? 'ok' : ''}">OpenAI: ${s.openAiConfigured ? 'ready' : 'not set'}</span>`,
                `<span class="pill ${s.otlpConfigured ? 'ok' : ''}">OTel: ${s.otlpConfigured ? 'OTLP' : 'local JSONL'}</span>`,
                `<span class="pill ok">MCP: ${s.mcpMutationsAllowed ? 'read/write' : 'read-only'}</span>`
              ].join('');

              const banner = $('keyBanner');
              if (!s.geminiConfigured && !s.openAiConfigured) {
                banner.textContent = 'No LLM API key is configured on this Cloud Run service yet. Deterministic migrations, dry-runs, doctor, memory, traces, and MCP all work now. Set GEMINI_API_KEY or OPENAI_API_KEY in Cloud Run environment variables/secrets to enable the autonomous multi-agent supervisor.';
                banner.classList.add('show');
              } else {
                banner.classList.remove('show');
              }

              $('specList').innerHTML = s.specialists.map(sp =>
                `<div class="mem-item"><strong>${esc(sp.name)}</strong> <span class="pill">${sp.toolCount} tools</span><p class="muted" style="margin:6px 0 0">${esc(sp.description)}</p></div>`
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
                  useDataAnnotations: $('useDataAnnotations').checked,
                  useDatabaseNames: $('useDatabaseNames').checked,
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
                  note.textContent = `Generated ${res.report.outputName} from database "${res.report.database}". Click "Download .zip" and follow its README.md to configure your connection string and run it.`;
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
