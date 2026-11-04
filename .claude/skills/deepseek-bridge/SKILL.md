---
name: deepseek-bridge
description: Delegate implementation work to DeepSeek Harness — one fully-specified task, or a parallel batch returning one compact record per task. Use when the plan is settled and the work is implementation rather than design.
---

# DeepSeek bridge

You orchestrate and verify. DeepSeek does the edits. Two scripts in `scripts/agents/`.

**Cost rule: never wrap these in a Claude subagent.** One Bash call already fans out
to N DeepSeek agents and hands back N compact records. A Claude subagent per task
pays Claude tokens twice for the same work.

## Call the live scripts, never a worktree copy

Always run `A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1` / `Invoke-DeepSeekBatch.ps1` by that absolute
path, even from a chat that works in its own worktree. A worktree carries the copy it was cut from, so it
misses every later bridge fix (guards, slot rules, Job Objects). Run from anywhere else, the bridge prints
`WARNING running the copy in ...` and carries on.

## Every run declares where it writes

A run with neither `-LabRoot` nor `-Live` is **refused, exit 3, before anything starts** — at
both levels: a batch with one undeclared task starts none of them.

- `-LabRoot A:\ZomberaTemp\<name>` — the guarded run (the default to reach for). See below.
- `-Live` — unguarded: runs in `-WorkDir` (the caller's folder by default), no watcher. Use it
  only for work that must write live, and say why in the brief.

## One task

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1 -LabRoot A:\ZomberaTemp\my-lab -TaskFile A:\ZomberaTemp\my-lab\brief.md
```

`stdout` is the answer, `stderr` the trace. `-Continue` resumes the last session, so
a follow-up keeps the files it read and the commands it ran. `-LabBaseline` adds the
exact diff of the lab to the record (`labChanges`, and `lab.diff` in the run dir).

## Many tasks — the cheap path

Write `artifacts/agent-bridge/tasks.json`:

```json
[
  { "id": "guard", "brief": "Add a null guard to PlayerSpawner.Spawn ...", "labRoot": "A:\\ZomberaTemp\\spawn-lab" },
  { "id": "docs",  "brief": "Document the spawn flow in docs/spawn.md ...", "live": true },
  { "id": "bake",  "brief": "...", "labRoot": "A:\\ZomberaTemp\\bake-lab", "allowBlender": true }
]
```

Then one call:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File A:\Zombera\scripts\agents\Invoke-DeepSeekBatch.ps1 -TasksFile artifacts/agent-bridge/tasks.json -MaxParallel 3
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

- **Read both delta files.** They come from a content hash of every dirty or untracked path
  of `-WorkDir`'s repo before and after, so a further edit to an already-dirty file shows.
  `changes.txt` holds what a task's file tool named (`modified path  <- id`);
  `changes-other.txt` holds what changed during the batch that no task named — **another
  chat, or one of this batch's shell commands**; the bridge cannot tell those apart.
  Gitignored paths (all of `artifacts/`) are in neither. For a lab, `-LabBaseline` gives
  the exact `git diff` per task instead.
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

## Rules learned from live runs

Each of these cost a run. They apply to every brief.

- **Lock the scope at the top of the brief.** Open every brief with: ignore earlier sessions/memory;
  the one garment/file/stage it may touch; the only folder it may write; folders it must never write.
  (Correction: a five-garment batch that once wrote into `clothes-fit/retopo-build218` was first
  blamed on a bridge run ignoring its brief. The dsh web chat history shows it was the user's own
  separate chat. The scope lock is still good practice, but it was not what that run showed.)
- **Never assume a process belongs to your bridge run.** The user may have their own dsh web chats
  running other jobs. Before stopping anything, walk the parent chain from the bridge's
  `Invoke-DeepSeek.ps1` PID down (`Win32_Process.ParentProcessId`) and stop only that chain. Stopping
  by "looks related" killed a different chat's work.
- **Write the brief with the Write tool, not a shell heredoc.** Backslashes in Windows paths were
  mangled (`A:\Zombera\artifacts\remesh` became `A:\Zomberartifactsemesh`) by two layers of escaping.
- **Watch a run through `events.ndjson`.** It is written live in the run directory; the other evidence
  files appear at the end. Always pass `-TimeoutSec` sized for the job (trivial 30-60, Blender stage
  300-420). The run limit is 24 h: the default, and the most `-TimeoutSec` accepts (more is capped, with a
  trace line). At the cap the bridge ends the run's Job Object and exits 2, so `-Continue` resumes. A run
  that sends no event for `-IdleAlarmSec` (default 1800) gets an `[idle] ALARM` trace line and
  `idle.alarms` in the record; it is **not** stopped, because one tool call (a bake) can be silent for hours.
- **Everything a run starts dies with it.** dsh runs in a Windows Job Object: a stop (timeout, guard, dead
  start) ends every process it started, including a Blender whose launching shell already exited, which a
  ParentProcessId walk cannot find. What is still running when dsh exits is ended too and listed in the
  record's `job.leftover`; pass `-KeepChildren` if the run is meant to leave something running. Nothing is
  ever suspended, so a driver's PAUSE flag keeps working. Not held: anything started through WMI, a
  scheduled task or Explorer.
- **Slot rules are code.** Every run trips, exit 4, on a shell command that calls `unity` / `unity.exe`
  (`unity command|recompile|test`, `Run-UnityJob`, `Restart-Unity`, `unity_diag*.py`, `localhost:24566`)
  or starts Blender, and on a `blender` or `unity` process appearing in its job. The command rules read code
  only: text inside quoted strings, here-strings and heredocs does not trip them, except a quoted program
  path, a string handed to an interpreter (`-c`, `-Command`, `/c`, `iex`) and `$( )` subexpressions; the
  `localhost:24566` and Blender-path rules read the raw text. Pass `-AllowUnity` only
  inside a granted slot and `-AllowBlender` only on the Queue's turn; in a batch, `-AllowUnity` /
  `-AllowBlender` or a task's `"allowUnity": true` / `"allowBlender": true`. The record's
  `slotGuard.blenderPeak` counts Blenders the run held. dsh reports a call after making it, so a short
  `unity command` has already reached the editor when this trips; the rule stops what comes next.
- **Dead starts are handled for you.** A `dsh` with no first event in `-StartCapSec` (default 180), or a
  batch task host that has not launched `dsh` in `-HostCapSec` (default 60), is stopped by PID and launched
  again, `-StartRetries` times (default 1). After that the record says `startHung: true`, exit 2: nothing
  ran, so send the same task again. No watcher of your own is needed.
- **`-LabRoot <folder under A:\ZomberaTemp>` is the guarded run.** dsh runs in that folder, so relative
  paths land there, and a watcher covers `-ProtectedRoot` (`;`-separated; default `Assets`,
  `ProjectSettings`, `Packages`, `scripts`, `tools` and `artifacts` of `A:\Zombera`; the run's own run dir
  and batch markers are ignored). `-WorkDir` defaults to the lab, so the run directory is there too. Refused,
  exit 3: a `-WorkDir` outside the lab, and a lab holding a junction or symlink that leads out of it (links
  are followed when comparing, so a lab that is itself a link into live is refused too). In a batch, use `-LabRoot` or a task's `"labRoot"`. The run's chain is stopped, exit 4,
  only for what is tied to the run: an `edit`/`write` tool call on a protected path, `git -C <live>` with a
  changing command, or a shell command naming the exact file changed, then a write. Any other write is only
  reported, because other chats write to live on purpose: read `liveGuard.writes` in the record, class
  `suspect` or `unattributed`. **A clean record does not prove nothing wrote**: still check `git status` on
  live after a run. Limits are in `LiveGuard.ps1`.
- **Never name a variable `$input` in a bridge script**, even in code that never runs. PowerShell then
  blocks on stdin before running the script. The Bash tool leaves stdin open when a command contains a
  heredoc, and that is what hung every "first dispatch". `tests/Test-DeepSeekBridge.ps1` checks for it.
- **Judge success from files on disk, never the exit code.** `run_clothes_source_remesh.ps1` exits 0
  when a garment fails. The bridge itself exits 0 on a DeepSeek "success" that describes a failure
  correctly, which is fine, but read what it says. Use `last-batch.txt`, the stage logs, and the
  expected output files. A run that ends with no answer at all is not exit 0: it is exit 5.
- **Ask for a short report.** An unbounded "also compare/verify" brief doubled a 6 s job to 55 s.
  List exactly which numbers to report and forbid extras.
- **Find `dsh`.** `npm i -g @deepseek-ai/dsh` puts the entry at `%APPDATA%\npm\node_modules\@deepseek-ai\dsh\lib\bin.js`.
  `Invoke-DeepSeek.ps1` resolves both the npx and global layouts. `-DshEntry <bin.js>` overrides.
  `dsh web` (the browser UI) is separate and not needed by the bridge.
- **Read-only means say so in the brief.** Name the only folder it may create files in; the bridge's
  `danger-full-access` mode will not stop it otherwise.
- **Never kill by name.** Stop only the PIDs of the chain you started (`Win32_Process` ParentProcessId).
  The user may have their own `blender.exe` and `node.exe` (dsh web, SigMap) open.

## Verifying

Do not repeat DeepSeek's summary as fact. Read `changes.txt` and `changes-other.txt` (or `labChanges`), then the hunks that
matter. If `.cs` changed, run `unity recompile --project-path A:\Zombera` and report
the real result. Report failures with the exit code, not a paraphrase.

Exit codes: `0` ok · `1` task failed · `2` timed out · `3` bridge/config error, including a run that
declares neither `-LabRoot` nor `-Live` · `4` a guard tripped (`liveGuard` or `slotGuard` in the record says which)
· `5` empty run: dsh exited 0 with no final answer (`emptyRun: true` in the record).
toolCalls: 0 means nothing ran: send the task again, or pass -RetryEmpty (batch: "retryEmpty": true) to launch it once more; emptyRetried says it was. With tool calls, check the lab diff, then -Continue.
