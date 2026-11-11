# orch

## `orch mcp` — on-demand Unity MCP tool sets

The Unity editor hosts the IvanMurzak MCP plugin, and every enabled tool definition costs tokens in
every MCP client. `orch mcp` turns on only the tool sets a task needs, for the length of one booked
Unity slot, and returns to the minimal set when that slot is released.

- `orch mcp status` — sets on, slot, utc and `pendingReset`, plus the live `enabled N / total M` and
  token totals when the editor has written them. **Offline: this never calls the editor.**
- `orch mcp sets` — the named-set table. Offline too.
- `orch mcp enable <set>[,<set>...] -Slot <id>` — enables the union of `minimal` and the requested
  sets (aliases: `terrain`, `navigation`, `particlesystem`, `lighting`, `physics`, `profiler` mean
  `rql`). `all` enables every tool the editor has.
- `orch mcp reset -Slot <id>` — back to `minimal` only.
- `orch mcp dump -Slot <id>` — refresh `mcp\live.json` from the editor without changing anything.

Sets: `minimal` (`unity-tool-list`, `tool-set-enabled-state`, always on), `rql`, `terrain`,
`navigation`, `particlesystem`, `lighting`, `physics`, `profiler`, `animation`, `scripts`,
`screenshots`, `packages`, `tests`, and `all`.

Unity CLI stdout comes in three shapes: table, envelope (`--format json`) and bare. The shared parser
is `scripts\orch\OrchUnityCliOutput.ps1`; it is the only place that knows those shapes.
Parse unity CLI stdout only through it.

A flip is an **editor call**, so it needs the booking currently holding the slot (`-Slot <id>`,
otherwise exit 6). `probuilder`, `inputsystem`, `timeline` and `splines` have no set: those tools are
manual-only, and only `all` reaches them.

On `queue release` the hook resets the tool set before the booking is released. If that reset fails
the release still succeeds, `state.json` gets `pendingReset: true`, and the output tells you to run
`orch mcp reset -Slot <next>` in the next slot. State lives under `<orch root>\mcp\`
(`desired.json`, `state.json`, and the editor-written `live.json`).

## `orch cost` — one token count for a period

`orch cost [-Since yyyy-MM-dd] [-Until yyyy-MM-dd] [-TranscriptDir <dir>] [-RunsIndex <file>] [-Json]`
counts Claude transcript requests and DeepSeek run events with the same rules every time. It prints a
short text report and writes the same numbers to `<orch root>\artifacts\orch\cost\cost-<since>_<until>.json`;
`-Json` prints that JSON instead. Read-only: no orch event and no state change. A missing transcripts
directory or runs index reports `not found` and the other half still runs. The report never includes
message text, command text, transcript paths or chat titles — only counts, dates, tool names and the
first 8 characters of a transcript file name.

## `orch land` — land a committed lab, commit only its hunks

`orch land -Lab <lab root> [-Base <commit>] [-Target <repo root>] [-Apply -UserSeq <n> [-Message <one line> | -MessageFile <file>]]`
runs `tools\Land-OrchToLive.ps1` against a committed lab and prints the copy list, `holder=` and one
`commit ok` / `commit skip` line per file. `-Base` defaults to the lab's single root commit and
`-Target` to the orch root. `-Apply` needs a recorded `user.say` seq and refuses while an editor slot
is held (exit 6); the copy is byte-safe and backs up first. With `-Message` or `-MessageFile` it
stages each `commit ok` patch into the target index and makes one `git commit` with no pathspec, so
someone else's uncommitted work is never committed; skipped files stay in the working tree as
`left uncommitted`. The record is `<orch root>\artifacts\orch\land\land-<yyyyMMdd-HHmmss>.json`.

## `orch evidence` — one compact debug pack

`orch evidence [collect]` gathers one folder an agent can read: the Editor.log tail, the job files,
and (with a booked slot) the console delta, a screenshot and an optional probe report. `summary.md`
is the short read; the part files are the full evidence. Nothing here replaces the recipes or the
job runner — the slot parts call them as child processes and inherit their gates.

- **No `-Slot`:** only the no-slot parts run. `-Parts console`, `shot` or `probe` are then reported
  as `skipped (no slot)`. Default parts: `log,jobs`.
- **With `-Slot <id>`:** the slot parts run through the current `kind=editor` holder. Default parts:
  `log,jobs,console,shot`. Add `probe` with `-Probe <name>` (name: `^[A-Za-z0-9_.-]{1,64}$`).
- **Parts:** `log` reads at most the last `-TailMB` MB of Editor.log (default 4) with
  `FileShare.ReadWrite`, keeps `-Pattern` matches plus `-Context` lines (default 1), collapses
  identical consecutive lines as `(xN)`, and keeps the newest `-MaxLines` (default 120).
  `-SinceCursor` starts at the byte offset saved by the previous run. `jobs` copies
  `last-job.txt` and `last-step.json` (64 KB cap each). `console` and `shot` use the
  `unity.console-delta` and `unity.screenshot-camera` / `unity.screenshot-sceneview` recipes.
  `probe` writes `queue-probe.cs` and runs `Run-UnityJob.ps1`. Recipe artifacts for the slot
  parts land under `A:\ZomberaTemp\orch-evidence\artifacts\orch-recipes`.
- **Blank shot:** fewer than 5 distinct colours in a 48x27 sample is reported as `shot: blank`
  (a warning; it does not change the exit code).
- **Token cap:** `-TokenCap` (default 2000, range 200..8000) is estimated as characters / 4. The
  longest detail sections are trimmed first, and a trimmed summary ends with
  `(trimmed to N tokens; full files in <dir>)`.
- **Output:** `<orch root>\evidence\<yyyyMMdd-HHmmss>-<6 hex>\` with the part files,
  `evidence.json` (status, reason, files, counts, ms per part) and `summary.md`. Exit 0 when every
  requested part is ok or skipped, 6 when a gate blocked a part, 1 on a failed part, 3 on bad
  options. `orch evidence last` prints the newest pack's `summary.md` and starts no process.
- Options: `-Shot camera|sceneview` (default `camera`), `-Parts`, `-Pattern`, `-Context`,
  `-MaxLines`, `-TailMB`, `-SinceCursor`, `-Probe`, `-Slot`, `-TokenCap`. Test seams:
  `-EditorLog`, `-JobsDir`, `-ProbesDir`, `-OutRoot`.
