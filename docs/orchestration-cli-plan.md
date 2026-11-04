# CLI orchestration plan: file-backed queue, holds, and a DeepSeek orchestrator mode

Status: PLAN, nothing built. Written 2026-11-04 by GrandPlan at the user's request:
"yes plan it stop everything else going on, id also like a way to swap to deepseek being the orchestrator
when low on claude usage". CLI only, no MCP, no database, no Redis.

## Why

Coordination today lives in Claude chat messages and in each chat's head:

- The Unity Queue is a Claude chat. Its queue order, holders and GO decisions exist only in its transcript.
- Holds (the bridge-launch pause, the user's "give me control of unity") are messages to every chat, and they
  rely on each chat honouring them. The 10-send cap paused messaging twice on 2026-11-04.
- GrandPlan's state is hand-appended lines in `artifacts/agent-bridge/GRANDPLAN-RESTART.md`.
- None of it can be driven by anything except Claude, so when Claude usage runs low, everything stops.

The fix is to move coordination state into files with one small CLI in front of them. Then any orchestrator,
Claude or DeepSeek, can drive it, and the bridge and Unity scripts can enforce it themselves.

## What gets built

### 1. `scripts/orch/orch.ps1`: one CLI over one state folder

Windows PowerShell 5.1 (no pwsh on this machine). State lives in `artifacts/orch/` (already gitignored).

| Command | Does |
|---|---|
| `orch queue book <id> -Owner <session> -Kind editor\|commit\|blender -Booking <file>` | Adds a booking; the booking file names the patch/run dirs, the exact steps and pass gates |
| `orch queue list` | The order, the current holder, what each booking waits on |
| `orch queue go <id>` / `release <id> -Result pass\|fail` / `cancel <id>` | Hands out and takes back the one editor slot |
| `orch hold set <name> -Reason ..` / `clear <name>` / `list` | Named holds: `bridge-launch`, `editor` (user control), `commits`, `blender` |
| `orch user say "<words>" -Answers <decision-id>` | Records the user's own words, verbatim, with time and chat. The only thing that opens a user-gated step |
| `orch decide add/list/answer` | The pending user-decision list (replaces the list in GRANDPLAN-RESTART.md) |
| `orch preflight` | The checks the Queue now does by hand: editor not playing/compiling, Boot open and clean, `last-job.txt` running=false, tilde roots 0, saves/paint hashes, dirty native assets listed |
| `orch log "<text>"` | Appends to the event log (replaces `Add-Content` on GRANDPLAN-RESTART.md) |
| `orch status` | Regenerates `artifacts/orch/STATUS.md`: holder, queue, holds, pending decisions, running bridge PIDs, recent commits |

Storage rules, all from things that bit us:

- `events.jsonl` is append-only and is the truth; `state.json` and `STATUS.md` are rebuilt from it.
- One writer at a time: a `CreateNew` lock file with PID and a stale-PID check, never a sleep loop.
- Every write is `FileStream.Flush($true)` then rename, because power cuts zeroed files written up to 29 min earlier.
- No delete commands. Cancel and release are events, not deletions.

### 2. Enforcement in the scripts that do the work

This is the real gain: holds and slots stop depending on chats obeying messages.

- `Invoke-DeepSeek.ps1` / `Invoke-DeepSeekBatch.ps1`: refuse to start while `hold bridge-launch` is set
  (new exit code 6, "held: <reason>"). `-AllowUnity` and `-AllowBlender` are refused unless `-Slot <id>`
  matches the current editor holder (Blender: unless the `blender` cap allows it).
- `scripts\Run-UnityJob.ps1` and a new `orch unity -- <args>` wrapper: refuse unless the caller's `-Slot`
  holds the GO, or the call is on a read-only allow-list (`status`, `list`).
- `hold editor` (the user's "give me control") refuses every editor-touching path above, for everyone.
- Commits: `orch commit -Paths <list>` checks the `commits` hold and that no editor slot is mid-run, checks the
  staged set equals the paths, then plain `git commit` with the trailer. Never push.

Claude chats can still call `unity` directly, so AGENTS.md gains one rule: editor calls go through `orch unity`.
Hard enforcement covers DeepSeek; Claude is covered by the rule plus `preflight` noticing.

### 3. Orchestrator mode: Claude or DeepSeek

`artifacts/orch/orchestrator.json` says who is orchestrating. It is switched only by the user:

```powershell
powershell -File A:\Zombera\scripts\orch\orch.ps1 mode deepseek   # when Claude usage is low
powershell -File A:\Zombera\scripts\orch\orch.ps1 mode claude     # hand back
```

Running it yourself in a terminal is your own words, so no relay is needed. Telling GrandPlan "swap to deepseek"
works too; GrandPlan runs it with your words recorded through `orch user say`.

**DeepSeek mode** is a loop script, `scripts/orch/Run-DeepSeekOrchestrator.ps1`, not a long chat:

1. Each tick (every 10 min, or as soon as a run or job finishes) it builds a small packet: `STATUS.md`, the events
   since the last tick, the finished run records, and a fixed rules file `scripts/orch/ORCHESTRATOR-RULES.md`
   (our hard rules: no saves, no deletes, no pushes, labs under A:\ZomberaTemp with absolute paths and -WorkDir,
   one Blender and none during play slots, garment Unity work needs your words, and so on).
2. One `Invoke-DeepSeek.ps1 -LabRoot A:\ZomberaTemp\orch-tick` call reads the packet and replies with JSON
   actions only, from a whitelist: `launch-brief`, `queue-book`, `queue-go`, `queue-release`, `decide-add`, `log`.
3. The loop validates every action against the rules and the state, and only then runs it through `orch` or the
   bridge. DeepSeek never gets a shell for orchestration, so it cannot improvise a delete, a save or a kill.
4. Editor slots in DeepSeek mode run only bookings that carry a finished runner and machine-checkable gates,
   like the runall kit. The loop executes the runner through `Run-UnityJob.ps1`, reads the gates, releases the
   slot, and reverts from the booking's backup on a fail. No hand-driven editor work.
5. Anything needing your words, a look verdict, or judgement the rules do not cover becomes `decide add` and
   waits. No commits in DeepSeek mode; verified work is queued as `commit-pending` for Claude to review.

**Handback** (`mode claude`): GrandPlan reads `STATUS.md` plus every event since the swap, reviews each
DeepSeek-mode action and diff, and commits what checks out.

Claude chats stay idle in DeepSeek mode. Each area's working state moves into `artifacts/orch/areas/<area>.md`, so
a chat or the DeepSeek loop can pick it up cold.

### 4. Fewer standing Claude chats (token saving)

With `orch preflight`, `orch queue go` and the holds scripted, the Unity Queue chat is no longer needed as a
standing chat; GrandPlan runs those commands. Sub-chats are opened per task and archived when it lands, instead of
60 long-lived chats re-reading their histories. Most of the weekly token count is likely that re-reading.

## Build order

Each phase is done by DeepSeek in a lab (`A:\ZomberaTemp\orch-lab`), tested offline, reviewed by GrandPlan, then
landed in a gap. No Unity is needed until phase 3.

1. **orch core**: state store, lock, queue/hold/decide/user/log/status, offline tests including a power-cut
   (truncated file) case and a two-writer race. About 1 bridge round.
2. **Enforcement**: the bridge refuses on holds and slots; `orch unity`; `orch commit`. Tests from the existing
   `Test-BridgeSafety.ps1` style, with a must-trip and a must-pass case per rule.
3. **Migration**: import the current queue (frozen runall-8, Traffic v21b retry, VFX P6 + UMA rebook, weapons
   slot48); `orch preflight` checked against the Queue chat's own checks on one real slot.
4. **DeepSeek loop in shadow mode**: it ticks and proposes actions alongside Claude for about a day, executes
   nothing, and its proposals are compared with what GrandPlan actually did.
5. **Live swap**: `mode deepseek` / `mode claude`, first used for one quiet afternoon.

## Claude-off mode: a DeepSeek fleet with DeepSeek managers (2026-11-05)

User: "the idea is to make a system that works when claude is out of credits replacing claude with 1-2 deepseek chats
that manage and others that do the work" (orch user.say seq 371). Built in the orch lab in this order:

- **T9f** correctness: liveness, tool classification, lab root from `$PSScriptRoot`, Running tab, Unity icon.
- **T9g** mailbox: `orch msg`, delivery by resuming the run's DeepSeek session, urgent stop+resume, run-to-run mail.
- **T11a** fleet: one separate git repo per area under `A:\ZomberaTemp\fleet\<area>`, file ownership
  (`owners.json`), a scheduler (`orch fleet`) with caps (10 workers, 3 test-heavy, RAM/CPU floors, one run per
  area, no overlapping ownership, editor jobs become bookings, one Blender), and area digests sent to dependent
  areas (`deps.json`) on finish.
- **T11b** managers: a router session (address `orchestrator`) resumed each tick with a <12 KB packet, replying
  only with whitelisted JSON actions validated in PowerShell; a reviewer session behind a fixed verifier
  (suites, ownership, stale-mirror reverts, meta GUIDs, forbidden words, 500 lines) that queues passes as
  `commit-pending` and never commits; user decisions answered by typing words on the localhost control page;
  `orch mode shadow` first, `deepseek` only after the user's own words; a handback file for Claude.

Limits that do not go away: one Unity editor slot (offline-first work scales, editor work queues), commits wait for
Claude review (decision 3 below) unless the user changes that, and every user-gated step still needs the user's words.

## Decisions for the user

1. In DeepSeek mode, may the loop give editor GOs to pre-scripted bookings (recommended), or only run labs?
2. Retire the Unity Queue chat once phase 3 works (recommended)?
3. Commits in DeepSeek mode: none, queued for Claude review (recommended), or scripted commits of gate-passed paths?

## Current freeze (2026-11-04)

The user said to stop everything else. runall-8's Run All job is finishing its current job and then freezing in
place, unsaved and unreverted (`artifacts/offline-world/runall-1/FROZEN.txt`). No other slot, booking or new
DeepSeek run is active. The freeze lifts on the user's word.
