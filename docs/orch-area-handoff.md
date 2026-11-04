# Area handoff files

Status: DRAFT template by GrandPlan, 2026-11-04, for the user to look at.

A standing chat can be archived only once its area's working state is written down, so a fresh chat (or the
DeepSeek loop) can pick the area up cold. That state lives in `artifacts/orch/areas/<area>.md`, one file per area,
kept short. The chat that owns the area writes it before it is archived and updates it when work lands.
Pending user decisions do not live in these files: they are `orch decide` entries, and the file only names their ids.

## Template

```markdown
# <Area> - handoff

Owner chat: <title> (archived <date> | active)   Updated: <date> by <who>

## What this area is
One or two sentences: the systems and folders it owns.

## Current state
- Landed: <commit sha> <one line>, most recent first, last 5 at most.
- In flight: <what is half done, where the work sits: lab path, branch, run dir, uncommitted paths>.
- Booked: <orch queue id> or none.

## Next step
The single next action and what proves it worked (the gate, test or number).

## Open decisions
<orch decide ids>, or none.

## Hard-won rules
Only the traps specific to this area that are not already in AGENTS.md or memory, each with the measurement that
proved it. Link the doc instead of repeating it.

## Where things are
Lab trees, kits, docs, scripts and artifacts this area uses (absolute paths).
```

## Example: orchestration (GrandPlan)

```markdown
# Orchestration - handoff

Owner chat: GrandPlan (active)   Updated: 2026-11-04 by GrandPlan

## What this area is
The orch CLI (scripts/orch), its enforcement in the bridge and Run-UnityJob, and the plan to move coordination
out of chats (docs/orchestration-cli-plan.md).

## Current state
- Landed: orch phase 3, `orch preflight` (offline checks + read-only EditorPreflight.cs; fails closed on an
  unhealthy store).
- Landed: b3abbd44c orch phase 2, enforcement (off until artifacts/orch/events.jsonl exists).
- Landed: 838f2c09e orch phase 1, store, queue, holds, decisions, user words.
- In flight: none.
- Booked: none.

## Next step
Wait for the user's switch-on (docs/orch-switch-on.md). The editor half of `orch preflight` has only run against a
stub; its first real run is inside the first slot after switch-on.

## Open decisions
plan-deepseek-gos, plan-retire-queue, plan-deepseek-commits.

## Hard-won rules
- A lab DeepSeek run must never name the Unity job runner in a shell command: the slot guard stops the run on the
  text (three stops on 2026-11-04). GrandPlan runs Unity-path tests itself, with unity off PATH.
- "No store" must print nothing: a stderr line breaks PowerShell 5.1 callers under ErrorActionPreference Stop with 2>&1.

## Where things are
A:\ZomberaTemp\orch-lab (lab repo), A:\Zombera\scripts\orch, A:\Zombera\docs\orchestration-cli-plan.md,
A:\Zombera\docs\orch-switch-on.md, A:\Zombera\artifacts\agent-bridge\GRANDPLAN-RESTART.md.
```
