---
name: deepseek-bridge
description: Delegate implementation work to DeepSeek Harness — one fully-specified task, or a parallel batch returning one compact record per task. Use when the plan is settled and the work is implementation rather than design.
---

# DeepSeek bridge

You orchestrate and verify. DeepSeek does the edits. Two scripts in `scripts/agents/`.

**Cost rule: never wrap these in a Claude subagent.** One Bash call already fans out
to N DeepSeek agents and hands back N compact records. A Claude subagent per task
pays Claude tokens twice for the same work.

## One task

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/agents/Invoke-DeepSeek.ps1 -TaskFile artifacts/agent-bridge/brief.md
```

`stdout` is the answer, `stderr` the trace. `-Continue` resumes the last session, so
a follow-up keeps the files it read and the commands it ran.

## Many tasks — the cheap path

Write `artifacts/agent-bridge/tasks.json`:

```json
[
  { "id": "guard", "brief": "Add a null guard to PlayerSpawner.Spawn ...", "files": ["Assets/01_Game/Spawn/PlayerSpawner.cs"] },
  { "id": "docs",  "brief": "Document the spawn flow in docs/spawn.md ..." }
]
```

Then one call:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/agents/Invoke-DeepSeekBatch.ps1 -TasksFile artifacts/agent-bridge/tasks.json -MaxParallel 3
```

Pass `timeout: 600000` to Bash. Each task is a separate process and session; one
failure does not stop the others.

`stdout` is one JSON line per task — read that, not the run directories:

```json
{"id":"guard","ok":true,"exitCode":0,"elapsedSec":41.2,"toolCalls":7,
 "filesWritten":["Assets/01_Game/Spawn/PlayerSpawner.cs"],
 "final":"Added an early return when the spawn point is null ... ",
 "sessionId":"session-...","errors":[],"runDir":"..."}
```

`final` is capped (`-MaxFinalChars`, default 500). Full text is in `runDir/final.txt`
— open it only when a record needs explaining.

## What to trust

- **`<outDir>/changes.txt` is authoritative** — the working-tree delta the batch
  produced, from git. Everything a task changed is there.
- `filesWritten` is per-task attribution from the file tools only. A task that used
  the shell to create a file reports `[]`. Use it to see *who* touched a file, not
  *whether* anything changed.
- A **WARNING overlapping writes** block means two agents edited the same path.
  Resolve that by hand — a fan-out cannot merge it.

## Parallelism has a hard limit here

Every task shares one working tree, and this is a Unity project:

- Partition by file: give each task a disjoint `files` scope.
- Any task that drives the **Unity editor** (`unity command`, builds, play tests) must
  run alone — the editor is a single instance. Use `-MaxParallel 1` for those.
- Pure source edits and docs parallelise safely.

## Verifying

Do not repeat DeepSeek's summary as fact. Read `changes.txt`, then the hunks that
matter. If `.cs` changed, run `unity recompile --project-path A:\Zombera` and report
the real result. Report failures with the exit code, not a paraphrase.

Exit codes: `0` ok · `1` task failed · `2` timed out · `3` bridge/config error.
