# orch-tools — on-demand MCP gateway (host-integration candidate)

Status: **host-integration candidate; the project-local client entry is prepared but has not been reloaded or verified against a real Unity editor or the real CLI.**
Source baseline: `72ab6b42424bf4723fdcbf6d89dd9b279124db96`.

This is a small MCP stdio gateway. By default it exposes only four selector tools. When a
caller activates the allowlisted `unity-safe-reads` group, it adds three proxy tool schemas
and emits `notifications/tools/list_changed`. A proxy call is only forwarded to the existing
Ivan Murzak Unity CLI bridge after the real orch gate accepts an owned editor slot with no
holds.

It does **not** remove tool definitions that a client already loaded into context, and it
does **not** connect to, enable, or call Unity on startup, discovery, activation,
deactivation, status, or planning.

## Files

| Path | Purpose |
|---|---|
| `scripts/orch/tools/server.mjs` | stdio MCP entrypoint; read-only code root + required runtime root |
| `scripts/orch/tools/server-core.mjs` | bootstrap tools, activation, proxy dispatch, status/history |
| `scripts/orch/tools/catalog.json` | shared catalogue, tool schemas, adapters, policy, limitations |
| `scripts/orch/tools/THIRD-PARTY-NOTICES.md` | license notice for the pinned MCP SDK dependency |
| `scripts/orch/tools/policy.mjs` | CLI-first planner and MCP-auto evidence check |
| `scripts/orch/tools/validation.mjs` | strict JSON-schema subset validator |
| `scripts/orch/tools/gate-client.mjs` | bounded `spawn` seam; runtime-root checks; no Node kill |
| `scripts/orch/tools/history.mjs` | JSONL audit writer (no args/output) |
| `scripts/orch/tools/OrchToolStreamCapture.ps1` | bounded draining capture; 2 MiB retained per stream |
| `scripts/orch/tools/test-entrypoint.mjs` | test-only stdio server with fake gate + fake adapter |
| `scripts/orch/tools/test/orch-tools.test.mjs` | real stdio protocol tests |
| `scripts/orch/tools/test/smoke-real-gate.mjs` | real entrypoint + runtime-guard smoke |
| `scripts/orch/tools/test/fake-unity-cli.cmd` | test-only tree/identity fake CLI |
| `scripts/orch/tools/test/fake-unity-cli.mjs` | test-only node/script + secret-privacy fake CLI |
| `scripts/orch/tools/Invoke-OrchUnityTool.ps1` | gated CLI adapter; held child + exact identity |
| `scripts/orch/OrchToolGate.ps1` | non-exiting gate verdict, reuses `Get-OrchGate` |
| `scripts/orch/tests/Test-OrchToolGate.ps1` | gate/runtime/privacy/timeout tests |
| `scripts/orch/tests/Test-OrchTools.ps1` | focused suite runner |

## Launch and connect (stdio)

```powershell
cd A:\Zombera\scripts\orch\tools
npm ci

$env:ORCH_TOOLS_RUNTIME_ROOT = 'A:\ZomberaTemp\orch-tools-runtime'
$env:ORCH_TOOLS_SLOT = 'codex-orchestrator-tools'
$env:ORCH_TOOLS_STATE_ROOT = 'A:\Zombera\artifacts\orch'
$env:ORCH_TOOLS_UNITY_CLI_NODE = 'C:\Program Files\nodejs\node.exe'
$env:ORCH_TOOLS_UNITY_CLI_SCRIPT = 'C:\Users\codyc\AppData\Roaming\npm\node_modules\unity-mcp-cli\bin\unity-mcp-cli.js'
node .\server.mjs
```

`ORCH_TOOLS_RUNTIME_ROOT` is required and must be an absolute path under
`A:\ZomberaTemp`. It is the only write/cwd root; the installed code root is read-only.
If it is missing, relative, outside that parent, inside the code root, or has a reparse
ancestor, the server exits before serving rather than writing the live repo.

The server speaks MCP on stdout; diagnostics go to stderr. The candidate project-local
`.codex/config.toml` adds this fixed Node entry; the client has not been reloaded, so startup,
proxy reachability, and notification handling remain unverified:

```json
"orch-tools": {
  "type": "stdio",
  "command": "C:\\Program Files\\nodejs\\node.exe",
  "args": ["A:\\Zombera\\scripts\\orch\\tools\\server.mjs"],
  "cwd": "A:\\ZomberaTemp\\orch-tools-runtime",
  "env": {
    "ORCH_TOOLS_RUNTIME_ROOT": "A:\\ZomberaTemp\\orch-tools-runtime",
    "ORCH_TOOLS_SLOT": "codex-orchestrator-tools",
    "ORCH_TOOLS_STATE_ROOT": "A:\\Zombera\\artifacts\\orch",
    "ORCH_TOOLS_UNITY_CLI_NODE": "C:\\Program Files\\nodejs\\node.exe",
    "ORCH_TOOLS_UNITY_CLI_SCRIPT": "C:\\Users\\codyc\\AppData\\Roaming\\npm\\node_modules\\unity-mcp-cli\\bin\\unity-mcp-cli.js"
  }
}
```

Environment variables:

| Variable | Meaning |
|---|---|
| `ORCH_TOOLS_RUNTIME_ROOT` | **Required.** Absolute trusted lab runtime root under `A:\ZomberaTemp`; all writes and cwd. |
| `ORCH_TOOLS_SLOT` | Required for proxy calls. Must equal the current editor holder id. |
| `ORCH_TOOLS_STATE_ROOT` | orch store root, e.g. `A:\Zombera\artifacts\orch`. Empty falls back to orch's own resolution. |
| `ORCH_TOOLS_ORCH_ROOT` | optional alias passed to `Get-OrchGate` |
| `ORCH_TOOLS_UNITY_CLI_NODE` | preferred fixed Node executable for the CLI entry point. |
| `ORCH_TOOLS_UNITY_CLI_SCRIPT` | preferred fixed absolute path to the installed CLI entry point. |
| `ORCH_TOOLS_UNITY_CLI` | legacy fallback command/path (default `unity-mcp-cli`) used only when the node/script pair is absent. |
| `ORCH_TOOLS_HISTORY` | optional absolute JSONL audit path; must be under the runtime root. Default `<runtime>\artifacts\orch\tools\history.jsonl`. |
| `ORCH_TOOLS_PWSH` | optional PowerShell executable. Default `powershell.exe` (5.1). |
| `ORCH_TOOLS_TIMEOUT_MS` | optional per-CLI timeout. Default 120000 (1000–600000). |

## Tools

Bootstrap, always exposed:

- `tools_status` — exposure, adapters, slot presence, history policy, limitations. No editor call.
- `tools_activate` — expose `unity-safe-reads` on this gateway; emits `tools/list_changed`.
- `tools_deactivate` — remove proxy schemas from this gateway; emits `tools/list_changed`.
- `tools_plan` — CLI-first route planner. No editor call.

After activation, `unity-safe-reads` exposes exactly:

| Exposed tool | Backend tool | Safety |
|---|---|---|
| `unity_editor_application_get_state` | `editor-application-get-state` | read-only |
| `unity_scene_list_opened` | `scene-list-opened` | read-only |
| `unity_assets_find` | `assets-find` | read-only asset search |

The input schemas are taken from the skill files under
`A:\Zombera\.agents\skills\<tool>\SKILL.md`; `assets-find` adds local length/count bounds.
Nothing mutating, no scene save, no script execute, no reflection, and no
`tool-set-enabled-state` proxy is exposed.

The catalogue labels `ai-game-developer` as **Ivan Murzak Unity (ai-game-developer)**.
`configured` is not `connected`, and `connected` is not `editorEnabled`.

## Activation semantics

- Activation is a **per-gateway exposure change**: only this server process's `tools/list`.
- It is in-memory. A new gateway process starts with only the bootstrap tools.
- It does not call Unity and does not change the editor's tool registry.
- Editor registry changes happen only inside a gated proxy invocation.
- The client must honour `notifications/tools/list_changed`; many clients need a reload or
  reconnect before they re-read tools. Tools already in the model's context cannot be
  removed by this gateway.

## Gate and Unity adapter

The real gate verdict is in `scripts/orch/OrchToolGate.ps1`. It reuses `Get-OrchGate` from
`scripts/orch/OrchStore.ps1` and requires all of:

1. the store exists (`present`);
2. store health is `ok`;
3. there are **no holds at all**;
4. `ORCH_TOOLS_SLOT` names the current holder id (case-sensitive);
5. the holder kind is `editor`;
6. the holder has a recorded owner.

The legacy `Assert-BridgeOrchAllow` is intentionally not called directly: it `exit`s the
process and treats a missing store as non-enforcing. This gateway fails closed instead. The
recommended host integration is to extract a non-exiting verdict from `OrchGate.ps1` and
have both callers use it; see `REPORT-TOOLS.md`.

For a proxy call the adapter performs this order:

1. gate check;
2. `tool-set-enabled-state` with `Enabled: true` for **only** the requested tool, and no
   other tool changes (never disables anything);
3. gate check again;
4. the fixed CLI call (`node <cli-entry> run-tool <tool> --input-file <private-file>
   --path <project-root> --raw` when the node/script pair is set, otherwise the legacy
   `unity-mcp-cli` command with the same fixed project and raw-output arguments). The project
   root is derived from this installed adapter's source location; the CLI process cwd and
   request files remain under the private runtime root.

Arguments are validated in JS, re-checked as a JSON object in PowerShell, and written only
under `<runtime>\artifacts\orch\tools\inputs` with exclusive-create. Request inputs are
**retained** (private history; no cleanup or prune). The CLI is a held child process with a
fixed executable/argument array, not a shell string. No `eval`, no interpolation, no
user-controlled executable from tool arguments. CLI stdout and stderr are each drained to
EOF by a bounded helper that retains at most 2 MiB per stream. Overflow returns
`adapter-output-too-large` with a generic message; raw bytes are never returned or audited.
The test-only stream audit records sizes/overflow flags only. Node's 8 MiB cap remains a
backstop for the PowerShell JSON, not for the CLI streams.

The PowerShell adapter owns the CLI timeout. It captures the child's exact WMI creation
identity while the handle is open and only then calls `Stop-OrchProcessTree` from
`scripts\orch\OrchProcessTree.ps1`. It never passes an unknown/`MinValue` identity; if
identity capture fails it refuses to stop and fails closed. A timeout returns
`adapter-timeout` (exit 9) with a bounded stopped-process count, not raw output. Reparse
ancestors are checked from the drive root for the runtime root, its nearest existing parents,
the created inputs directory, and the orch state root.

Failure responses and audit do **not** include raw stdout/stderr, stack traces, concrete
paths, hold reasons, owner names, or tokens. A requested successful read payload is
returned intentionally. Adapter errors are preserved by bounded code and a generic message.

`tool-set-enabled-state` is idempotent (the editor short-circuits already-correct state). It
is called per invocation because the gateway cannot observe the editor registry without a
call. It never sends `Enabled: false`. Registry enabled state is reported only from that
call's actual `Success[exact-tool] = true` response; a successful read alone proves callable,
not registry-enabled.

No agent prose is treated as approval. There is no approval parameter; the only approval is
the orch store's current holder + no holds + the configured slot.

## CLI-first policy

`tools_plan` is CLI-first:

- Unity: `unity command ... --project-path A:\Zombera`; long work via
  `scripts\Run-UnityJob.ps1`.
- Blender: `blender.exe --background <file> --python <script>.py -- <args>`.

`preference` values:

- `auto` (default) / `cli` — CLI unless explicit evidence satisfies MCP-auto.
- `mcp-auto` — select MCP only when `evidence` is `comparable: true`, has a source and
  `recordedAt`, both quality numbers, a known `mcpCostUsd`, an explicit `ceilingUsd`,
  `mcpQuality > cliQuality`, and `mcpCostUsd <= ceilingUsd`.
- `user-mcp` — represented distinctly as `mcp-explicit-user-choice`. It is **not** an orch
  slot booking, editor-call approval, or proof of connection.

Unknown performance and unknown cost are reported as `unknown`, never as free or zero. The
Blender GUI MCP adapter is `available: false`; an explicit MCP choice for it returns
`decision: unavailable` and still offers the Blender CLI route.

## Current exposure vs actual editor state

`tools_status` distinguishes:

- `exposure.currentGroups` / `currentTools` — what this gateway currently exposes.
- `exposure.desiredGroups` — the last activation/deactivation request.
- `editor.editorEnabled` — `unknown` unless a gated invocation consumed an actual
  `tool-set-enabled-state` success for the exact requested tool; then `partially-observed`
  with `enabledTools`, `registrySource`, `enabledScope`, and `enabledObservedAt`.
- `editor.connected` — `unknown` until a gated adapter call succeeds, then `observed` with
  `connectedScope: one-gated-adapter-call`; this is not a persistent client/global connection.
- `adapters.*` — configured/available facts; `configured` does not imply connected or enabled.

Activation alone does **not** change `editor.editorEnabled`. A successful read alone leaves
the registry state `unknown`.

## History audit

Path: `<runtime>\artifacts\orch\tools\history.jsonl` (override with `ORCH_TOOLS_HISTORY`,
which must be an absolute path under the runtime root). At startup the parent path is checked
for trusted, non-reparse ancestors; a bad value exits before serving and no live artifact is
written.

Each line has exactly these fields:

```json
{"name":"unity_assets_find","start":"2026-01-01T00:00:00.000Z","end":"2026-01-01T00:00:00.120Z","durationMs":120,"terminal":"ok","transport":"stdio"}
```

Terminal values: `ok`, `error`, `rejected`, `denied`, `unavailable`. No raw arguments, tool
output, tokens, credentials, or prompts are recorded.

## Tests

```powershell
powershell -NoProfile -NonInteractive -File A:\Zombera\scripts\orch\tests\Test-OrchTools.ps1
```

The suite runs:

- gate/adapter assertions: bounded-capture retained-size/overflow/drain, missing store,
  holder, holds, wrong slot, empty slot, non-editor kind, adapter gate action, no CLI call
  without a slot, live/relative/code/reparse runtime-root rejection, timeout exit 9 with an
  exact creation-checked stop, missing-identity refusal (no stop seam call), secret-marker
  privacy, oversized stdout/stderr generic failures with no secret and bounded retained
  sizes, retained request input, stopped fake CLI/child, and no writes under the code root or
  old lab artifacts;
- 11 real MCP stdio protocol tests with a **fake gate and fake Unity adapter**: bootstrap
  list, activation + `list_changed`, deactivation, denied gate (zero adapter calls), invalid
  args/tools, sanitized adapter error, callable-but-registry-unknown, exact registry
  confirmation, CLI-first/unknown-cost policy, unavailable Blender, and audit fields;
- a real `server.mjs` entrypoint smoke: five runtime-guard refusals (missing, relative,
  outside history, code root, code subdir) plus bootstrap/status/activation/proxy denial as
  `gate-missing`; the fake CLI call log remains absent.

The timeout cases use `scripts/orch/tools/test/fake-unity-cli.cmd` (tree/identity) and
`fake-unity-cli.mjs` (node/script launch, secret privacy, oversized stdout/stderr). They
never contact Unity.

No test invokes Unity, Blender, the real `unity-mcp-cli`, a paid model, or GPU generation.

## Dependencies and notices

- `@modelcontextprotocol/sdk@1.32.2` (MIT, Anthropic PBC), pinned in `package.json` and
  `package-lock.json`. See `THIRD-PARTY-NOTICES.md`.
- Node.js >= 20.19 (the lab has Node 24).
- Windows PowerShell 5.1 for the gate/adapter.

## Known limitations and host integration

- The candidate project-local `.codex/config.toml` entry is present, but no running client
  has loaded or reloaded it. Proxy reachability and `tools/list_changed` handling remain
  unverified.
- Not verified against a running Unity editor or the real `unity-mcp-cli` output shape.
- `ORCH_TOOLS_RUNTIME_ROOT` is required; there is no implicit live-root default. Missing,
  relative, outside-parent, code-root, or reparse runtime roots exit before serving.
- A successful read proves callable only. Registry `editorEnabled` stays `unknown` unless an
  actual `tool-set-enabled-state` response confirms the exact requested tool.
- Global tool definitions already in a client's context cannot be removed by activation.
- `notifications/tools/list_changed` support varies by client; a reload may be required.
- The gate is stricter than the legacy bridge: **any** hold denies, not only `editor` or
  `bridge-launch`.
- The adapter assumes the CLI prints the documented JSON on stdout. If it prints a warning
  on stdout, the call fails closed as `adapter-output-unparseable`.
- CLI stdout/stderr are each drained to EOF and retain at most 2 MiB. Over-limit calls
  fail closed as `adapter-output-too-large` with a generic message; no raw bytes are
  returned/audited and the worker is not killed. Node's 8 MiB cap is only a backstop for the
  PowerShell JSON.
- Request inputs are retained under `<runtime>\artifacts\orch\tools\inputs` by design and are
  never pruned; that folder grows with calls.
- The timeout/identity path is tested with fake `.cmd` and node/script CLIs. The real
  `unity-mcp-cli` node entry point and startup behavior are not verified live. Prefer the
  `ORCH_TOOLS_UNITY_CLI_NODE` + `ORCH_TOOLS_UNITY_CLI_SCRIPT` pair; the legacy `.cmd`/command
  fallback was tested only with a fake `.cmd`.
- The planner does not independently verify a supplied evidence object; `source` and
  `recordedAt` are caller assertions. MCP-auto is only a transport recommendation and does
  not grant editor access (the gate still decides).
- History append is not inter-process locked; one gateway process is assumed.
- Blender GUI MCP is unavailable; use the Blender CLI.
- No request proxy or context compressor is implemented.
