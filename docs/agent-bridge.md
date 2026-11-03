# Bridging Claude Code and DeepSeek Harness

Claude Code orchestrates (plans, specifies, reviews); DeepSeek Harness implements
(edits files, runs the Unity CLI, iterates). The seam is a process boundary, not a
protocol: one task in, one answer out.

## Why this seam

`dsh --profile headless "<task>"` is a one-shot agent run — it takes a task, works
it with the same model and tools as the GUI, prints the final answer and exits.
That is exactly the contract an orchestrator needs, and it needs no server.

DSH also ships other programmatic surfaces, which were **not** chosen for this:

| Surface | Command | Why not the default |
|---|---|---|
| Headless | `dsh --profile headless` | **Chosen** — no port, exits on its own, JSON stream |
| ACP v1 | `dsh --profile acp` | A client↔agent protocol; Claude Code is an MCP client, not an ACP client |
| SDK JSON-RPC | `dsh --profile sdk` | Richer, but needs a protocol shim Claude Code can already do without |
| MCP server | — | DSH ships `dsh-mcp-client` only; there is no MCP *server* mode |

## How it is wired

```
Claude Code (lead)
  │  Task tool → deepseek-implementer        .claude/agents/deepseek-implementer.md
  │  or /deepseek <task>                     .claude/commands/deepseek.md
  ▼
scripts/agents/Invoke-DeepSeek.ps1
  │  stdin = the brief (no quoting can corrupt it)
  ▼
node <dsh>/lib/bin.js --profile headless --json
  │  NDJSON: session, status, thinking, tool_call, tool_result, text, final
  ▼
artifacts/agent-bridge/<stamp>/   events.ndjson · stderr.txt · final.txt · summary.txt
```

`stdout` carries only the final answer. The trace — session id, every tool call,
duration — goes to `stderr`, so a caller can capture the answer without parsing
progress.

Every run is evidenced on disk under `artifacts/agent-bridge/<stamp>/`, which is
gitignored, so `git status` shows DeepSeek's *real* work and not its scratch files.

### Continuing a session

`dsh` persists every run. The wrapper records the newest id in
`artifacts/agent-bridge/last-session.txt`, and `-Continue` resumes it:

```powershell
.\scripts\agents\Invoke-DeepSeek.ps1 -Continue -LabRoot A:\ZomberaTemp\my-lab -TaskFile artifacts\agent-bridge\followup.md
```

The session file lives under `-WorkDir`, which for a lab run is the lab, so a follow-up passes the
same `-LabRoot`.

The implementer keeps the files it read and the commands it ran, so a follow-up
costs a fraction of the first run (measured: 5.6 s against 12 s, and it correctly
recalled a file from the earlier task).

## Setup, and the two traps

### 1. Credentials — the headless profile deliberately ignores the GUI login

Headless ships with the managed credential store **disabled**, using only the
launch environment, then `<cwd>/.env`, then `$DSH_HOME/.env`. If you are signed in
to the DSH GUI, headless still fails until you either export `DEEPSEEK_API_KEY`
or re-enable the store. Re-enabling is the better option; it is already applied in
`$DSH_HOME/profiles/headless/cordis.patch.yml`:

```yaml
- id: credentials
  disabled: false
- id: authorization
  disabled: false
- id: deepseek-account
  disabled: false
```

### 2. Permissions — the default mode cannot run unattended

The base profile reads `DSH_PERMISSION_MODE` and pairs `workspace-write` with an
approval policy of **ask**. Headless has no one to answer a prompt, so anything
needing approval fails closed. Worse, `workspace-write` was measured **denying a
plain shell write inside this repo**:

| Mode | Result on a trivial file-create task |
|---|---|
| `workspace-write` (default) | 23 s — shell denied, recovered via the write tool, ~⅓ of its reasoning spent on the denial |
| `danger-full-access` | 8 s — shell write first try |

So the wrapper defaults to `danger-full-access` and prints `[mode] …` to stderr on
every run. It is a real "sandbox off" switch: scope the blast radius with git (a
branch or worktree you can throw away), not with hope.

> Do **not** use Claude Code's `isolation: worktree` for this on a Unity project.
> A fresh worktree has no `Library/`, so Unity reimports everything before the
> first compile — hours, not minutes.

## Using it

```powershell
# every run declares where it writes: a lab (guarded) ...
.\scripts\agents\Invoke-DeepSeek.ps1 -LabRoot A:\ZomberaTemp\my-lab -TaskFile A:\ZomberaTemp\my-lab\brief.md

# ... or live, for work that must write this checkout
.\scripts\agents\Invoke-DeepSeek.ps1 -Live -Task "Add a null guard to PlayerSpawner.Spawn"

# follow-up on the same work, same flag
.\scripts\agents\Invoke-DeepSeek.ps1 -Continue -LabRoot A:\ZomberaTemp\my-lab -TaskFile A:\ZomberaTemp\my-lab\followup.md
```

Call the live scripts by their absolute path, `A:\Zombera\scripts\agents\...`, even from a worktree:
a worktree copy misses later bridge fixes, and the bridge warns when it runs from anywhere else.
A run with neither `-LabRoot` nor `-Live` is refused before it starts. Unity and Blender calls
trip the run unless `-AllowUnity` / `-AllowBlender`. Each dsh runs in a Job Object, so a stop ends
everything it started. The run limit is 24 h (`-TimeoutSec`, default 86400), with a report-only
alarm after 30 min without events. Details, and the lab guard, are in
`.claude/skills/deepseek-bridge/SKILL.md`.

Exit codes: `0` answered · `1` dsh failed · `2` timed out (resume with `-Continue`)
· `3` bridge/config error, including an undeclared run · `4` a guard tripped
· `5` empty run, no final answer (`-RetryEmpty` relaunches one with no tool call).

From Claude Code, ask for the `deepseek-implementer` subagent, or type
`/deepseek <what to implement>`. Both write a brief, delegate, then verify the diff.

## Fan-out: many agents, one cheap view

Claude should not supervise DeepSeek with Claude subagents — that pays orchestrator
tokens twice for the same work. The cheap shape is one call that returns many small
records:

```
Claude
  │  writes tasks.json  [{id, brief, files?, labRoot | live}]
  │  ONE Bash call
  ▼
Invoke-DeepSeekBatch.ps1  ──►  N × dsh headless (own process, own session)
  │  content-hash snapshot before / after
  ▼
stdout: results.ndjson   one bounded JSON line per task
```

Each record carries only what a decision needs:

```json
{"id":"guard","ok":true,"exitCode":0,"elapsedSec":41.2,"toolCalls":7,
 "filesWritten":["Assets/.../PlayerSpawner.cs"],"final":"…capped at 500 chars…",
 "sessionId":"session-…","errors":[],"runDir":"…"}
```

`final` is capped and the full text stays on disk in `runDir/final.txt`, so widening
the view is a deliberate choice rather than the default.

### The two attribution views, and why both exist

| View | Source | Covers |
|---|---|---|
| `filesWritten` (per task) | `write`/`edit` tool calls in the event stream | precise *who* touched *what* |
| `changes.txt` (per batch) | content hashes of dirty/untracked paths, before vs after | what changed **and** a task's file tool named |
| `changes-other.txt` (per batch) | the same snapshots | what changed that no task named: another chat, or a task's shell command |

They are not redundant. Measured: a task that created its file through the shell
rather than the file tool reported `filesWritten: []`; that change lands in
`changes-other.txt`, next to any other chat's writes, because the bridge cannot tell
them apart. Read both files. Hashing means a further edit to an already-dirty file
shows. Gitignored paths (all of `artifacts/`) are in neither. For a lab, `-LabBaseline`
gives each record an exact `git diff` of the lab instead.

### Parallelism is bounded by the repo, not the model

- Tasks share one working tree, so give each a disjoint `files` scope. Overlapping
  writes are reported as a warning, not silently merged.
- Anything driving the **Unity editor** (`unity command`, builds, play tests) must
  run alone — one editor instance. Use `-MaxParallel 1` for those rounds.
- Pure source and doc edits parallelise safely: measured 3 tasks at 9.7–12.1 s each
  completing in **13.6 s wall**.

## Permissions are files, not a chat

There are three separate knobs, and they are all static config — none of them is
created by talking to Claude:

| Knob | Where | Means |
|---|---|---|
| `tools:` | `.claude/agents/*.md` frontmatter | which tools the subagent **has** |
| `permissions.allow` | `.claude/settings.json` | which calls run **without a prompt** |
| `allowed-tools` | `.claude/commands/*.md` frontmatter | pre-approval for one slash command |

`.claude/settings.json` here allows exactly one command — the bridge script — so a
delegation does not prompt for every Bash call. Narrow that rule if you widen what
the implementer is allowed to run.

`/agents` also works, but only as an editor for these same files; it is not a
separate source of truth, and a file is version-controlled while a wizard result
is not.

## Timeouts

Claude Code's Bash tool defaults to 2 minutes and caps at 10, so pass
`timeout: 600000`. If a run outlives the call, the wrapper's own `-TimeoutSec`
(default 1200) is not the limit — the edits already on disk are, and `-Continue`
picks the work back up.

## The reverse direction

DSH orchestrating with Claude implementing needs nothing new: from a DSH session,
shell out to Claude Code's non-interactive mode.

```powershell
claude -p --output-format json "implement <task> in A:\Zombera"
```

DSH can also delegate to Claude models natively through its `subagent`/`workflow`
provider overrides when an Anthropic provider is configured, without invoking the
Claude Code CLI at all.

## Troubleshooting

| Symptom | Cause |
|---|---|
| `Not logged in · Please run /login` | Claude Code itself is unauthenticated — run `claude` and `/login` |
| `bridge: cannot locate the dsh entry point` | `dsh` not on PATH; pass `-DshEntry <...>\@deepseek-ai\dsh\lib\bin.js` |
| `dsh exited 1 :: …` | read `artifacts/agent-bridge/<stamp>/stderr.txt`; credentials and permission errors land there |
| Empty answer, exit 5 | dsh ended its turn cleanly with no final text (seen 2026-11-03: one "thinking" event, then final ""). With toolCalls 0 nothing ran: send it again or pass -RetryEmpty. With tool calls, check the diff, then -Continue |
