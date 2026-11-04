# Test lab plan: one editor, everything else offline

Status: PLAN by GrandPlan, 2026-11-04, for the user. Nothing here is built yet. It follows the orch work in
[`orchestration-cli-plan.md`](orchestration-cli-plan.md) (phases 1-3 landed, orch switched on 2026-11-04).

## The decision this plan starts from

**There is one Unity editor, and there will not be a second.** The user ruled out multiple Unity instances
(2026-11-04). Every editor step stays a turn in the orch queue (`-Slot <id>`, `orch preflight`, holds). Scaling comes
from moving more checks *off* the editor and making the editor turns shorter and better targeted, not from parallel
editors.

So the goal is: **most changes are proven without the editor, and an editor turn runs only the checks the change
actually needs, in the cheapest-first order, with the results kept.**

## What already exists (do not rebuild)

| Piece | Where |
|---|---|
| Offline gate: compile, NUnit, lint, audit | `tools/offline/Run-All.ps1` |
| No-Unity logic tests linking real game `.cs` files read-only, with mutation runs | `tools/offline/logic-tests/` (11 suites: firearm, melee-skill, stats-damage, inventory-craft, ...) |
| Per-area offline labs | `tools/offline-world/`, `tools/offline-combat/`, `tools/offline-sfx/`, ... |
| EditMode tests | `Assets/Tests/EditMode/` (30 assemblies, 659 files) |
| Editor job runner, one job at a time, console delta | `scripts/Run-UnityJob.ps1` + `EditorJobQueue` |
| Play session timing, frames, profiler | `PlayTestHarness` (`artifacts/playtest/`, ledger) |
| Bounded questions about the live world | `WorldProbeCatalog` |
| Queue, holds, preflight, user words | `scripts/orch/` |

## Build order

Each step is written by DeepSeek in a lab under `A:\ZomberaTemp\`, proven offline, reviewed by GrandPlan, and landed
in a gap. Steps T0-T3 need no editor at all.

### T0. One gate for every editor call (prerequisite)

Found on 2026-11-04: World Lab's step runner and Weapon Handling's `slot48/session.sh` call `unity command`
directly, which orch cannot see. With one shared editor this is the main remaining hole.

- Each owner routes those calls through `orch unity -Slot <id> -UnityArgs ...` (already agreed by both chats, after
  the freeze). Until then World Lab gates each step with `Run-UnityJob.ps1 -OrchCheckOnly -Slot runall-8`.
- New lint rule in `tools/offline/lint`: any `unity command` / `unity.exe command` text in a script outside
  `scripts/orch/` and `scripts/Run-UnityJob.ps1` is a finding. Must-trip on a fixture, must-pass on the gate itself.

Done when: the lint reports zero direct calls in live, and its control fixture trips.

### T1. One front door: `orch check`

Agents ask for capabilities, not scripts:

```powershell
orch check -Requirements offline_compile,logic_tests,lint,editmode,playtest -Slot <id> -Paths <changed files>
```

- A requirement table maps each name to the existing script, its cost tier and whether it needs the editor.
  Offline requirements run anywhere. Editor requirements are refused without a holding `-Slot` (the phase 2 gate).
- Runs **cheapest first and stops at the first failure**, so a compile error never spends an editor turn.
- Unknown requirement names are an error, never a silent skip.
- The same table is what a DeepSeek brief names, so swapping agents does not change the testing.

Done when: every requirement in the table has a must-pass and a must-fail fixture, and an editor requirement under
hold `editor` exits 6 without calling the stub.

### T2. One results ledger

Every `orch check` requirement writes one record to `artifacts/orch/results/results.jsonl` (append-only, the same
store rules as `events.jsonl`): requirement, git tree hash of the inputs, pass/fail, counts (tests run / failed /
skipped), duration, log path, slot, agent.

- `orch results last | failures | compare <a> <b>`.
- **Regression compare follows the rules already learned here** (AGENTS.md section 9): test counts may not drop;
  perf compares per-frame or per-call, never raw totals; equal settle windows; a control marker
  (`Terrain.UpdateSplatProperties`) checked first; a single-run difference under ~1.5 s is noise.
- Agent benchmarking falls out of it for free: first-try pass rate and retries per agent.

Done when: two runs on the same tree produce comparable records, and a fixture with a dropped test count is
reported as a regression.

### T3. Change-aware reruns: `orch affected`

`orch affected -Paths <changed files>` returns the requirements a change needs:

- a `.cs` file -> its asmdef -> the EditMode test assembly that references it;
- a file linked by a `logic-tests/<suite>.csproj` `Compile` item -> that suite;
- a file under an area lab's inputs -> that lab;
- anything under `Assets/` -> `offline_compile` always.

Default `orch check` uses this, so an editor turn runs only the EditMode assemblies a change touches. A mapping it
cannot resolve falls back to the full set and says so; it never skips.

Done when: a fixture change in one system selects exactly that system's suites, and an unmapped path selects all.

### T4. Repair loop with a retry cap

When an **offline** requirement fails, `orch check` writes a failure packet (requirement, the first error lines, the
changed files) and the bridge re-briefs the same DeepSeek lab session with it, up to **3 attempts**, then stops and
reports to the owning chat. Each attempt is one ledger record.

- Offline only. A failure inside an editor turn ends the turn (`queue release -Result fail`); a retry is a new
  booking. Whether DeepSeek may book editor retries itself is the open decision `plan-deepseek-gos`.
- A retry that changes no file is refused (no loops on the same input).

Done when: a fixture with a fixable compile error is repaired within the cap, and an unfixable one stops at 3.

### T5. Asset and scene validation (one editor job, read-only)

`orch check -Requirements validate_scenes,validate_prefabs,validate_materials,validate_animators`, run as one
bounded `EditorJobQueue` job: missing scripts (reuse `SceneMissingScriptDiagnosticsTool`), broken references,
prefabs that fail to instantiate in a preview scene, materials with no shader or a pink fallback, animators with no
controller, scenes in build settings that do not exist.

- Read-only: no `SaveAssets`, no `SetDirty`, scene dirtiness cleared with `SceneDirtiness` at both ends. Budgeted
  like `EditorPreflight.cs`.
- The project has existing problems, so the first run records a **baseline**; afterwards only an *increase* fails.
- Whether the baseline is accepted as the starting line is a user decision (below).

Done when: a fixture prefab with a missing script is found, and the live baseline is recorded.

### T6. Game logic without Unity, then simulations

The `logic-tests` harness already compiles real game files without the editor. Extend it in two steps:

1. **Linkability audit** (offline, no code change): for each system, which `Assets/01_Game` files compile with no
   UnityEngine types or with the existing shims. This ranks where pure logic already exists and where it is
   tangled with `MonoBehaviour`s.
2. **Extraction, system by system, by the owning chat**: move decision and calculation code into plain C# types
   (the `MonoBehaviour` keeps the lifecycle and calls them). Order by value: combat (damage, armour, weapons;
   suites already exist), inventory and economy, survival stats, zombie detection and aggression, squad
   targeting, world time and spawning.

Then simulation suites, each seeded and deterministic, each with a must-detect control: 200 zombies against 30
survivors, 10,000 combat resolutions, 500 inventory transfers, one in-game day of time and spawn ticks. These run in
seconds with no editor.

Done when: the audit is written, and the first simulation suite (combat) runs offline with its control tripping.

### T7. PlayMode tests (editor turn)

There are no PlayMode test assemblies yet. Start with one smoke suite in a small dedicated test scene (never
`World`), run through `orch check -Requirements playmode -Slot <id>`:

- `SceneDirtiness.ClearForTests` before and after (the 1.7 GB save prompt rule).
- The project disables scene reload on entering play mode, so the first step is proving the Test Runner behaves
  with that setting, and that it does not collide with `PlayTestHarness`.
- Scenarios that need the real engine only: NavMesh agents reach a point, an animator plays a clip on a UMA
  avatar, a spawned zombie finds a target. Logic that T6 can test offline stays offline.

Done when: one PlayMode test passes and one deliberately broken one fails, both recorded in the ledger.

### T8. Screenshots and visual regression (flag only)

Fixed cameras in the T7 test scene capture after a run, and an image diff against approved references **flags**
changes over a threshold. It never passes or fails a look on its own: the user's verdict on a picture overrides any
score. Captures go under `artifacts/`, never under `Assets/` (`capture_game_view` resolves paths under `Assets`).

Done when: an unchanged scene produces no flag and a moved object does.

### T2b. Local failure classification (no AI)

`orch check` fills an `errors[]` array (at most 10 entries; the log path holds the rest) in each failed record and in
`-Json`, so an agent reads where a failure is instead of reading the log:

- parsers for `error CS####` with file and line, NUnit failure blocks (test name, file:line), Unity exceptions (the
  top stack frame inside `Assets/`), lint findings and editor-call findings;
- each file is mapped to a system by its asmdef, or by its folder under `Assets/01_Game/`;
- known-issue signatures (for example the build's shader-variant errors) are counted as `known`, not as new.

Done when: fixture logs for each parser produce the right `{system, kind, file, line}`, and a known signature is not
reported as new.

### T9. Usage report and live local dashboard

The real token counts are already on disk and nothing adds them up:

- Claude: every transcript message under `C:\Users\codyc\.claude\projects\A--Zombera\*.jsonl` records input, cache
  write, cache read, output and thinking tokens (34 transcripts, 1.4 GB on 2026-11-04);
- DeepSeek: every bridge run's `events.ndjson` records input, output, cache read and cache write tokens per step,
  and `summary.txt` the elapsed time and exit (897 run folders in live `artifacts/agent-bridge`);
- editor waits: orch's `events.jsonl` timestamps each booking and GO;
- checks: the T2 ledger (status, tests, duration per requirement).

`orch usage [-Since <date>] [-By session|agent|day|task] [-Json]` prints the compact report for agents.
`orch usage -Html` writes one self-contained page, `artifacts/orch/usage/index.html` (inline CSS/JS/SVG, no network,
light and dark), for the user, and `orch usage watch` refreshes it every 60 s in the background (started from
Explorer, like the MCP bridge watcher). The page reloads itself, so it stays live with no AI involved.

- **Incremental reads**: the watcher remembers each file's size and last offset and reads only new lines; it never
  re-reads 1.4 GB a minute. Bounded per refresh, like every other probe here.
- **Aggregates only**: no message text is copied into the page. Sessions show their id, folder and branch, plus a
  name from a small user-editable names file.
- **Top panel: what is running right now**, refreshed every 15 s (the token panels every 60 s):
  - Claude chats working now: a transcript written to in the last 2 minutes, or whose last line is a tool call
    with no result yet; shown with its name, folder and how long it has been going;
  - DeepSeek runs in progress: a bridge run folder (`yyyyMMdd-HHmmss-<pid>`) with no `summary.txt` yet whose pid is
    a live process; shown with the brief's first line, lab or live work folder, elapsed against its timeout. Run
    folders are found in live `artifacts/agent-bridge`, each worktree's, and each `A:\ZomberaTemp\*` lab's;
  - the editor: orch's holder and holds, the current `EditorJobQueue` job (`last-job.txt` with `running=true`), and
    an armed or running play test;
  - Blender and built-player processes (count and start time, read-only process queries);
  - the orch queue: what is booked next, and open decisions waiting on the user.
  A run whose process is gone but which never wrote its summary is shown as **stopped without a report**, not as
  running.
- Panels: tokens today and over 7 days by provider (with the cache-read share shown, since re-reading long chats is
  the expected biggest cost); the top chats by tokens; tokens per day; DeepSeek runs (count, tokens, time, pass
  rate); the editor queue (holder, waits); checks (run today, pass/fail, tests per minute).
- Dollars are shown for DeepSeek only, from prices the user confirms. Claude is shown in tokens.
- Read-only on transcripts and run folders. It writes only under `artifacts/orch/usage/`.

Done when: the report's totals for one transcript and one run folder match a hand count, an appended transcript
line shows up within one refresh without a full re-read, a fixture run folder with a live pid shows as running and
one with a dead pid as stopped without a report, and the page renders with no network.

### T10. SigMap in the orchestrator (after T9, kept only if T9's numbers show a win)

SigMap answers `sigmap ask "<question>"` in about 1 s with ~450 tokens of file paths and method signatures,
including the test files that name those methods (measured 2026-11-04: "where is zombie damage calculated"
returned `HealthRules.ZombieDamage` and `RulesTests.ZombieDamageMultipliesHeadHitsOnly`). It has no line numbers.
Two uses, both read-only:

1. **Brief context for DeepSeek.** `Invoke-DeepSeek.ps1 -SigmapQuestion "<q>"` runs the query and appends the
   context to the brief under a "Start here (SigMap, may be stale)" heading. DeepSeek still reads the real files;
   the index rebuilds only on commit, and live carries uncommitted work.
   - **Proof before keeping it**: T9 records tokens, tool calls and time per run. Compare runs with and without the
     context on similar briefs, interleaved (with, without, with, without), and keep it only if they fall.
2. **Hints for `orch affected` (T3).** For a changed `.cs` file, query its public method names and add any test
   suite whose files SigMap returns. Hints may **add** a suite, never remove one; the asmdef and csproj mappings stay
   authoritative. Never trust SigMap's rank order (tied scores are unordered, AGENTS.md section 6).

Three guards:
- **One shared output file**: `sigmap ask` writes `.context/query-context.md` in the repo root, so two agents asking
  at once overwrite each other. The orch wrapper takes the orch lock around the query and copies the file out
  immediately (no output-path option was found in `sigmap --help`).
- **Index health in `orch preflight`** (INFO, never FAIL): the age of `.sigmap/context.md` against the last commit
  that touched a `.cs` file, and `sigmap --health --json`.
- **The local `partial` patch**: SigMap's coverage depends on a patch in the global npm package that
  `npm i -g sigmap` silently reverts (95% coverage falls to 65%, AGENTS.md section 6). Preflight checks the patched
  pattern is present in `%APPDATA%\npm\node_modules\sigmap\src\extractors\csharp.js` and reports INFO when it is not.

Done when: a brief run with `-SigmapQuestion` carries the context; two concurrent queries each get their own
answer; preflight reports the index age and the patch state; and the T9 comparison is written down with its numbers,
whichever way it comes out.

## Order and editor cost

T0, T1+T2 together, T2b, T9, T10, T3, T4: no editor. T6 runs alongside as owner chats take their systems. T5, T7 and T8 need short
editor turns and come last, each booked through the orch queue like any other slot.

## Decisions for the user

1. **Retry cap**: 3 offline attempts per failure before it stops and reports (recommended), or another number?
2. **Validation baseline**: accept today's asset/scene problems as the starting line so only new ones fail
   (recommended), or fix the backlog first?
3. **Simulation priority**: combat first (recommended), or another system?
