# Switching orch on (phase 3 migration)

Status: DRAFT by GrandPlan, 2026-11-04. Nothing here has been run. Orch phases 1-3 are committed
(`838f2c09e`, `b3abbd44c`, and the phase 3 `orch preflight` commit), but enforcement is OFF: it switches on the
moment `artifacts/orch/events.jsonl` exists. Creating that file is the switch, so it waits for the user.

## What changes at switch-on

- Every `Run-UnityJob.ps1` call must pass `-Slot <id>` naming the current holder, or it exits 6.
- Every bridge run with `-AllowUnity` must pass `-Slot <id>` the same way. `-AllowBlender` is refused under hold `blender`.
- Bridge runs are refused while hold `bridge-launch` is set.
- `orch status` becomes the queue: who holds the slot, what is booked, which holds are set, open decisions.
- Chats that call `unity command ...` directly are not blocked by the scripts. AGENTS.md needs one new rule (below),
  and `orch preflight` (phase 3) notices editor state that a slot left behind.

## Order of steps

1. Done: `orch preflight` landed (phase 3). Before the first real GO, record the Saves baseline once:
   `orch preflight baseline-saves -Actor grandplan` (it writes only `artifacts/orch/baselines/saves.json`).
2. Pick a gap: no slot running, no bridge run, and the frozen runall-8 resolved first (it is mid-slot; see below).
3. User says go, in their own words. GrandPlan records them: `orch user say -Words "<verbatim>" -Chat GrandPlan -Actor grandplan`.
   That first event creates `events.jsonl`, and enforcement is on from then.
4. Import the queue (commands below), then `orch status` and compare with the Queue chat's own list.
5. Add the AGENTS.md rule, and tell every slot chat (one line each) to pass `-Slot` from now on.
6. Run one real slot through `orch queue go` / `orch preflight` / `orch queue release`, with the Queue chat
   checking by hand in parallel. If both agree, the Queue chat can retire (plan decision 2).

## Queue import (state at the 12:49 freeze)

Booking files marked `?` are not known to GrandPlan; each owner names its own when it re-books.

```powershell
$o = 'A:\Zombera\scripts\orch\orch.ps1'
# runall-8 had its GO and is frozen mid-slot (Run All done; AfterBuild..Couch not run; World loaded, dirty, unsaved).
& $o queue book runall-8 -Owner "World Lab" -Kind editor -Booking 'A:\Zombera\artifacts\offline-world\runall-1\BOOKING-combined.md' -Note 'frozen after RunAll 12:57; restore UMA_Mesh_Hair_DoubleSided_Alpha.mat on resume' -Actor grandplan
& $o queue go runall-8 -Actor grandplan
& $o queue book vfx-p6-uma -Owner "VFX foundation + in-house effects" -Kind editor -Booking '?' -Note 'rebook after probe fix p6f; UMA half passed 6/6' -Actor grandplan
& $o queue book weapons-slot48 -Owner "Weapon Handling" -Kind editor -Booking '?' -Actor grandplan
& $o queue book traffic-v21b -Owner "Traffic Crowd" -Kind editor -Booking '?' -Note 'retry after the v21b revert' -Actor grandplan
```

## Open user decisions to import

Each becomes `orch decide add <id> -Question "..." -Actor grandplan`:

| id | question |
|---|---|
| plan-deepseek-gos | In DeepSeek mode, may the loop give editor GOs to pre-scripted bookings, or only run labs? |
| plan-retire-queue | Retire the Unity Queue chat once phase 3 works? |
| plan-deepseek-commits | Commits in DeepSeek mode: none, queued for Claude review, or scripted commits of gate-passed paths? |
| vfx-p5-water-look | Accept the vfx-p5 water look (sheet-p5.png)? |
| sealed-houses | What to do with the 4 sealed houses? |
| chest-garments | Sign-off on the 20 chest garments? |
| singlet-specks | Fix or accept the singlet specks? |
| white-shirt-hide | Keep the White_Shirt_M hide? |
| orphan-housechunks | Remove the orphan HouseChunks? |
| uma-face-decay | Use the UMA face decay overlays? |
| firearm-layer-check | Loosen FirearmLayerBuildCheck so finger-only layers after Firearm pass (owner Weapon Handling)? |

## AGENTS.md rule to add at switch-on

> Editor calls go through orch. `Run-UnityJob.ps1` and bridge runs with `-AllowUnity` pass `-Slot <id>` naming the
> booking `orch status` shows as holder; `orch unity -Slot <id> -UnityArgs ...` for any other `unity` call. Under
> hold `editor` (the user has Unity) nothing calls the editor. The user's own words are recorded with `orch user say`
> before any user-gated step.

## Known follow-ups (not blocking)

- The bridge's slot rule matches the job runner's name anywhere in a command, including a plain `git diff -- <path>`.
  It stopped a lab run on that false positive. Owner: the bridge chat. Narrow it to invocations, not path arguments.
- `Invoke-DeepSeek.ps1` is 581 lines, over the 500 limit (it was 567 before phase 2). Extract on its next change.
