# Modular Single-Level House Generator — Arch/Door Conflict Handoff

**Date:** 2026-11-10
**Last updated:** 2026-11-11 — missing wall (§3a-0 bug 1) and front-door-into-bathroom (§3a-0 bug 2)
both fixed and verified. Arch PLACEMENT was attempted and reverted (§9a) — do not reapply.
**Scope:** `Assets/Editor/ModularSingleLevelHouseGeneratorTool.*.cs`
**Status:** Both defects the user reported are fixed. §3a (rooms sealed by walls alone), §3b and §3c
remain open.

---

## 1. Read this first — how to work on this thing

### The user's eyes are the only reliable instrument

Every automated probe written for this task produced at least one **confident false positive**. The
loop that works is:

1. Generate **one** building (hard cap **10**, default **1**).
2. Hand the prefab to the user.
3. **Wait** for their visual read before changing anything.

Do not batch generations. Do not trust a probe over the user's report. Several hours were lost to
probes that agreed with each other and disagreed with the prefab.

### Probes that are sound

| Probe | Measures | Trust |
|---|---|---|
| `AgentScripts/ProbePieceSides.cs` | Names the two rooms each interior piece borders, by sampling ±1.2 m perpendicular to its long axis against shipped `RoomVolume` bounds | **Best signal available.** This is what caught the arch/door duplication. |
| `AgentScripts/ProbeSealedRooms.cs` | Sealed rooms + front-door hosting | Sound |
| `AgentScripts/ProbeRoomSeams.cs` | Dumps RoomVolumes + Wall/Internal pieces | Sound |

### Probes that are NOT sound — do not reuse

- **`ProbeSeamOverlap.cs`** — counts a wall *adjacent* to an arch as an overlap. Guaranteed
  false positives.
- **Renderer-bounds reads** (`ProbeArchGeometry.cs`) — **cannot distinguish an arch from a wall.**
  The arch kit mesh is authored at 0.03 units and scaled ×100, so its bounds are a full cell
  (3×3), identical to a wall panel's origin cell. Compare **mesh names**, never bounds. A
  conclusion of "the arch is a 3×3 panel" was drawn from this and was wrong.
- **`ProbeDoorRoom.cs`** — raw point-containment, ignores room decomposition.

### Build/verify recipe (the working one)

`unity recompile` **is unreliable** — it returns success before the build finishes and does not
report compile errors. Also, `AssetDatabase.Refresh(ForceUpdate|ForceSynchronousImport)` **alone
does not rebuild the assembly.** What works:

```powershell
# 1. Touch the source so the importer sees a change
(Get-Item $f).LastWriteTime = Get-Date
# 2. Force reimport
unity command run_script --file AgentScripts/ForceReimportAll.cs --project-path A:\Zombera
# 3. WAIT ~25-30 s for the build, then confirm Library/ScriptAssemblies/Zombera.Editor.dll mtime moved
```

### Verification traps

- **A generic method or type name IS present, but string literals are NOT reliably recoverable** from
  `Zombera.Editor.dll`. Searching the assembly for `[SpanDrop]` returns **false in both UTF-16 and
  UTF-8**, despite that code demonstrably having executed and printed. An earlier session note
  claiming "`.NET` string literals are stored as UTF-16, search that way" is **wrong for this
  assembly**. Do not use DLL string search to verify a build — it reported a good build as bad.
  Use the runtime log.

### Running a generation

`unity command run_script` has a **30 000 ms main-thread cap**. Generations exceed it, so the CLI
returns `400 Bad Request: Main thread operation timed out after 30000ms` **while the generation
continues in the background.** This is expected, not a failure. Then:

```powershell
$mark = (Get-Item $env:LOCALAPPDATA\Unity\Editor\Editor.log).Length
# ... run the generation ...
# wait, then seek to $mark and read the delta
```

Always record `$mark` **before** running, or you will read stale results. `Editor.log` is ~440 MB;
seek, never read it whole.

**The generation does not necessarily write the size you asked for.** Runs produce a *sweep* of
buildings. `artifacts/_last-prefab.txt` is **frequently stale** — cross-check with file mtimes:

```powershell
Get-ChildItem "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete" -Recurse -Filter *.prefab |
  Where-Object { $_.LastWriteTime -gt (Get-Date).AddMinutes(-20) } | Sort-Object LastWriteTime
```

---

## 2. The bug that was fixed

### Root cause

Two passes, each locally correct, that together guaranteed a duplicate:

- **`BuildArchSpans`** built a span over a boundary and **deleted the doorway piece with it.**
- **`DropPiecesUnderArches`** then found the room sealed by that deletion and **put the door back.**

Result: arch and door both occupying one opening. The user reported it as *"an extra door and door
wall between hall and living room"*, and the user's own hand-corrected prefab pair proved it —
`Residential_1_Bedroom_3x3.prefab` (wrong, 12 pieces) vs `Residential_1_Bedroom_3x3 1.prefab`
(correct, 10 pieces). The difference was exactly `IntWall_Door_0_1` + `IntWall_DoorFrame_0_1`,
which sat on the same seam as `Arch_0_1_01_00`.

`ProbePieceSides` read it back directly:

```
DUPLICATE Kitchen|LivingRoom : frame, DOOR, ARCH, ARCH
DUPLICATE Dining|Kitchen     : frame, DOOR, ARCH
DUPLICATE Dining|Hallway     : frame, DOOR, ARCH
```

### The fix

The restore was never the bug — **deleting a room's only opening was.** So the decision moved
*before* the span exists: if the arch would take the opening a room depends on, **the arch gives
way.** One opening, one piece.

New in `ModularSingleLevelHouseGeneratorTool.Arches.cs`:

- **`IsCriticalDoorway(rooms, walls, run)`** — walks the pieces the span is about to replace; if any
  is a doorway whose removal seals a room, logs `[ArchDropped]`, calls
  `NoteRuleGaveWay("archKeptOutOfDoorway", …)`, and returns true.
- **`RoomWouldBeSealedAfterRun(walls, run, room)`** — evaluates sealing against the wall list **with
  the run removed**, which is the state the arch will actually create.
- `AppendSpan` gained an `out bool archDropped`. When true it returns **without creating the span**,
  and `AddContiguousSpans` skips recording the run as dropped — so the pieces stay in the list and
  `RestoreWallsNoSpanCovered` does not re-add them.

### The mistake made while fixing it, because it will be made again

The first version of `IsCriticalDoorway` called `RoomWouldBeSealed(walls, …)` with the run **still in
the list**. `RoomWouldBeSealed` returns `false` the moment it meets *any* doorway piece — and the
run's own door was sitting right there. So it asked the **pre-removal** state a question about the
**post-removal** state, answered "not sealed", and let the arch through every time. It was a no-op
that looked like a fix. The log caught it:

```
[AppendSpan] key=0->3 tiles=2 run0=3 runPositions=(4.5,0) (4.5,3)
[SpanDrop] RESTORED door 0->3 pos=(4.5,0) sealedA=True sealedB=True
```

**Verified firing after the correction:**

```
[ArchDropped] 0->3 pos=(0,7.5) wouldSeal=Kitchen sealedA=False sealedB=True
```

### What is unchanged and still does the safety net

`DropPiecesUnderArches` still restores a doorway when a room would otherwise be sealed. It is now
rare rather than routine. **It was not removed deliberately** — it is the backstop for the cases
`IsCriticalDoorway` does not model.

---

## 3. What is still broken

### 3a-0. ✅ FIXED 2026-11-11 — the missing wall, and the front door in the bathroom

Two independent bugs, both verified against generated prefabs. **Neither touches arch placement.**

**Bug 1 — `DropPiecesUnderArches` dropped pieces belonging to a different room pair.**
`IsInsideAnySpan` is handed only a `Vector3`, so it cannot tell which boundary a piece is on, and its
tolerances are wide enough to admit a piece on a NEIGHBOURING boundary. MEASURED on the shipped
`Residential_1_Bedroom_3x3` (two separate builds, identical signature):

```
[SpanMatch] piece=(4.5,3) span=(1.5,0) tiles=2 along=3 across=0.15 far=3 inside=True
[SpanMatch] piece=(4.5,0) span=(1.5,0) tiles=2 along=0 across=0.15 far=3 inside=True
```

Both pieces are Kitchen|Bedroom (pair `2|3`); the span that claimed them is LivingRoom|Kitchen
(pair `0|2`). One of the two is the **solid** wall — and this pass restores only DOORWAYS, so a wall
dropped by mistake is never put back. That is the `unplannedEdge … PRIVATE ROOM HAS AN OPEN SIDE` the
ledger was reporting, and the user's "missing wall for bedroom".

Fix: new `WallBelongsToAnySpan` settles the ROOM PAIR first — via `RoomsAcrossSegment`, the same grid
derivation `AppendSpan` uses — and only then applies the spatial test. `ArchSpan` gained
`IsRegrouped` so a span whose pair came from the grid override is exempt, since the key being
compared against is the one already known to be wrong. `IsInsideAnySpan` now takes a single span.

**Bug 2 — the front door opened into the Bathroom.** The perimeter walker places each wall's MIDPOINT
on a cell CENTRE, so the picker's half-cell step-inward lands exactly on `3k` — and `FloorToInt` on an
exact boundary is decided by float noise. MEASURED by replaying the rule over the perimeter:

```
seg 03 pos=(0,7.5)   floor -> cell (-1,2)   OFF THE GRID   round -> (0,2) Hallway
seg 04 pos=(3,7.5)   floor -> cell ( 0,2)                 round -> (1,2) BATHROOM
```

Because `FacingRoomType` decides ELIGIBILITY, the Bathroom's own north wall was offered as a legal
host for the front door, and the door opened into it. The ledger's `req2(frontDoor->hallway|livingroom)`
read **OK** the whole time, because `CellsFacingSegment` made the same mistake.

Fix: `FloorToInt` → `RoundToInt` in `FacingRoomType`, `CellsFacingSegment`, and both diagnostics
(`DescribeSegments`, `[IndexTrace] RING picked`). The two diagnostic copies matter: a diagnostic that
resolves a cell differently from the code it reports on sends the next reader to the wrong file.

**This was never a 3x3 quirk.** Replaying both forms over the perimeter of several grids:

| grid | segments | floor off-grid | floor ≠ round |
|---|---|---|---|
| 3x3 | 12 | 1 | 6 (50%) |
| 4x3 | 14 | 1 | 7 (50%) |
| 4x4 | 16 | 1 | 8 (50%) |
| 5x5 | 20 | 1 | 10 (50%) |
| 6x5 | 22 | 1 | 11 (50%) |
| 8x4 | 24 | 1 | 12 (50%) |

Half of every perimeter was mis-resolved.

**Evidence after both fixes** — `Residential_1_Bedroom_3x3_4.prefab`:

```
ledger: unplannedEdgeCount            <- ABSENT (was 1)
        pieceDroppedUnderArch subject=1 (was 2)
        frontDoorCells=(0,2)            <- Hallway
        [DoorPass] eligible … 3=(pos 0,7.5 in 0,-1 -> cell 0,2 Hallway)
        [IndexTrace] PICK PASS1 returned=3 ; RING picked seg=3 cell=(0,2)
prefab: Wall_L0_03_Door world=(0,7.45)
        step-in (1.25,6.63) -> 'Hallway'   (was -> 'Bathroom')
```

### 3a. Rooms sealed by walls alone — STILL OPEN

> A 2026-11-11 attempt blamed this on the two arch passes and was **reverted** after the user
> regenerated and reported the arches were shifted and worse. The reasoning is in §9a, marked
> refuted. **Nothing in this section is resolved.**

The post-fix run still logged two restores that produced **no** `[ArchDropped]`, because neither
seam carries an arch:

```
[SpanDrop] RESTORED door 0->1 pos=(4.5,0) sealedA=False sealedB=True
[SpanDrop] RESTORED door 1->4 pos=(7.5,3) sealedA=False sealedB=True
[SpanDrop] removed=4 restored=2 grid=4x4
```

An arch cannot have sealed these rooms — there is no arch on those edges. Some *other* pass leaves
a room with no opening, and `DropPiecesUnderArches` repairs it after the fact. **Root cause not
found.** Suspects, none confirmed: `EnsureEveryRoomHasAnOpening` / `OpenOneBoundary` (which re-adds
openings during planning and may be picking edges the arch pass later consumes), and
`AssignDoorwaysToBoundaries`' single-edge rule.

The user's own report on the shipped 3x3 — *"missing wall for bedroom"* — is the same class of
defect and is also **still open**. The ledger names it precisely:

```
unplannedEdge  Kitchen(1,1) | Bedroom(2,1)  alongZ   <== PRIVATE ROOM HAS AN OPEN SIDE
unplannedEdgeCount=1 (cell edges between rooms carrying no piece and no span)
```

Start from that line. Instrument **which pass** removes or never creates the piece; do not reason
from geometry first — that is what the reverted attempt did.

### 3b. A piece position that looks wrong — reported, NOT diagnosed

On the post-fix `4x4`:

```
Arch_0_1_00_00   LivingRoom|Hallway   pos=(4.45,-1.5)
IntWall_Door_0_1 LivingRoom|Hallway   pos=(4.45, 0)
```

A door at `z=0` (the footprint's outer edge) and an arch at `z=-1.5` (outside the footprint
entirely), on a grid that should span `z[0..12]`.

**Be careful here.** Single-tile and 2-tile span placement arithmetic was checked by hand twice and
found **correct**:

- single tile: `leftEdge = (4.5,6) - (0,1)*1.5 = (4.5,4.5)`; tile 0 at `(4.5,4.5)` covers
  `z[4.5..7.5]` — the right opening.
- `[AppendSpan] firstPos=(4.5,6)` agreed with `[PlaceArch] spanPos=(4.5,6)`.

So this observation **contradicts** that. It is reported as an **unverified observation, not a
finding** — the two facts may be unrelated. Start by dumping one span's `Position`, `Rotation`,
`Toward`, `Tiles` and the tile positions `PlaceArchSpan` computes.

### 3c. Arch attributed to a pair it does not sit between

The pre-fix 5x5 showed, on a boundary with no arch span planned for it:

```
Arch_1_4_03_00  side A=LivingRoom  side B=Kitchen  pos=(4.5,7.45)
```

`AppendSpan` already derives the pair from the grid via `RoomsAcrossSegment`, with a fallback to the
grouping key, and the `[ArchPair]` "regrouped" log **never fired** — so the derivation is not
disagreeing with the key. Something else attributes this span. **Not investigated.**

---

## 4. Terrain already covered — do not re-derive

Each of these was a real fix, verified at the time:

- **L-shaped rooms / volume swallowing** — fixed by `DecomposeRoom` → one `RoomVolume` per maximal
  rectangle. Verified 0 overlaps across many buildings.
- **Floor slabs keeping `Floor.prefab`'s own material** — fixed by deriving
  `BuildRoomFloorBounds` from `floorPlan.RoomAt`.
- **Front door into a Bathroom (6x4)** — the picker counted segments from `Plan.Width/Depth` while
  the wall builder used the floor-plan grid, so an index meant a *different cell*. Fixed via
  `GroundFloorGrid` + `BuildPerimeterSegmentsForDoors` taking explicit dims. Verified
  `doors=16 notHosting=0` in one batch.
- **Ledger `CellsFacingSegment` stepped a full `CellSize`** — reported `(1,2)` for a door actually on
  `(2,3)`, so a "must host front door" check passed while the door opened into a bathroom. Now steps
  a **half** cell.
- **`BuildArchSpans` removed walls by loop counter instead of recorded index.** It read `RemoveAt(i)`
  while walking `doomed` backwards — two different numbering schemes — so it recorded four walls as
  removed and deleted four *different* ones. On a 5x6 it ate the Bedroom's whole west side: the
  *"bedroom does not form an enclosed room"* report. Fixed by `doomed.Sort()` then reverse-remove by
  recorded index.
- **`DropPiecesUnderArches` matched nothing at all** (`removed=0` on every build) because it compared
  integer **cell edges**: a span's origin is often a cell *corner* where four cells meet, while a
  wall sits on a *seam* between two. No rounding made them agree. Fixed by matching **spatially**
  (`IsInsideAnySpan`). Now `removed=3..15` per build.
- **`FindBoundaryToReopen` inverted condition** — `blocked.Contains(edge)` → `!blocked.Contains(edge)`.

## 5. Hypotheses already tested and REFUTED — do not spend time on these

- **`RestoreWallsNoSpanCovered` restoring walls.** Proven innocent.
- **`TryWallCellPair` half-cell conversion.** Multiple conversions were tried; all merely moved which
  pieces failed to match. It is currently at `SnapToCellIndex(coord - CellSize*0.5f)`, which is
  in-bounds and self-consistent. Leave it.
- **Span attributed to the wrong room pair.** `[ArchPair]` regrouping never fired.
- **Arch placement arithmetic being wrong.** Verified correct twice by hand (see 3b).
- **A "final sweep" pass.** No effect.
- **`Application.TickSceneTracker` being Scene View overhead** (unrelated subsystem, but the same
  lesson): refuted by experiment — the cost did not go away with the Scene View closed.

---

## 6. Code map

### `ModularSingleLevelHouseGeneratorTool.Arches.cs`

| Symbol | Role |
|---|---|
| `WantsArch(a, b, roomSettings)` | First check is `Bedroom` → `false`. Then Bathroom/Stairwell/Garage. `IsOpenPlanCore` = LivingRoom\|Kitchen\|Dining. |
| `HasPrivateNeighbour(...)` | Snaps via `SnapToGridLine(seam)` + `SnapToCellCentre(along)`. |
| `RoomsAcrossSegment(wall, roomAt, width, depth)` | The room pair actually across the seam. Returns `(-1,-1)` on grid mismatch. |
| `BuildArchSpans(...)` | Groups walls by pair → `OrderAlongRun` → `AddContiguousSpans` → removes by **recorded** index. |
| `AddContiguousSpans(...)` | One span per contiguous run; skips a run whose arch was dropped. |
| `AppendSpan(...)` | **Derives the pair from the grid**, then `IsCriticalDoorway` gate, then creates the span. |
| **`IsCriticalDoorway(...)`** | **NEW.** Arch stands down rather than take a room's only door. |
| **`RoomWouldBeSealedAfterRun(...)`** | **NEW.** Sealing evaluated with the run removed. |
| `PlaceArchSpan` / `PlaceArchPiece` | `leftEdge = Position - run*(CellSize*0.5f)`; half-piece offset when `pivot != LeftEdge`. |

### `ModularSingleLevelHouseGeneratorTool.Planning.cs`

`PlanInteriorWalls` order — **this order matters and is load-bearing:**

```
AssignDoorwaysToBoundaries   (+ EnsureEveryRoomHasAnOpening)
NoteWallSegments
BuildArchSpans               (if openPlan)      <- now also decides NOT to build
RestoreWallsNoSpanCovered
DropPiecesUnderArches
EnsureEveryRoomIsReachable
RecordFloorPlan
```

| Symbol | Role |
|---|---|
| `TryWallCellPair(...)` | `SnapToCellIndex(pos - CellSize*0.5f)`; `a = alongX ? (ix, iz-1) : (ix-1, iz)`, `b = (ix, iz)`. |
| `CoveredCellEdges(spans)` | One entry per span tile. Cheap; the drop uses spatial matching instead. |
| `DropPiecesUnderArches(...)` | `IsInsideAnySpan` → drop → restore a **doorway** (never a wall) if a room would be sealed. |
| **`IsInsideAnySpan(pos, spans)`** | `alongTol = CellSize*0.35f`, `acrossTol = CellSize*0.25f`. Spatial, and it works. |
| `RoomWouldBeSealed(...)` | Returns `false` on any doorway / arch-covered edge / no bordering walls. **Note the doorway short-circuit — see §2 mistake.** |
| `EnsureEveryRoomHasAnOpening` / `OpenOneBoundary` | Re-adds an opening; rank 2 = both rooms `CanBeOpenPlan` → break immediately. |
| `AssignDoorwaysToBoundaries(...)` | Single-edge rule: `if (doorIdx >= 0 && segments.Count < 2) doorIdx = -1`. |

### Conventions

- `CellSize = 3f`, `WallHeight = 3f`.
- Cell `(ix,iz)` is centred on `(3ix + 1.5, 3iz + 1.5)`; spans `x[3ix..3ix+3]`, `z[3iz..3iz+3]`.
- **A seam piece sits on a cell boundary.** `SnapToCellIndex(coord - CellSize*0.5f)` names the
  low-side cell.
- `RoomRegion.Ix1` / `Iz1` are **EXCLUSIVE**.
- Arch kit in `Assets/02_Shared/Prefabs/Building/Building_Modular_Parts/`:
  `Standard_3m`/`Left`/`Right`/`Middle` span local `x[0..3]` (**LeftEdge pivot**);
  `Wall`/`Doorway` span `x[-1.5..1.5]` (**Centre pivot**).
- `ArchSpan` fields: `Position, Rotation, Toward, Tiles, RoomA, RoomB, Ordinal` — **no**
  `FirstX`/`FirstZ`/`Axis`/`TileCount`.
- Prefab YAML: interior pieces are nested `!u!1001` PrefabInstances; the name is in `m_Modifications`
  as **`value: Arch_...` / `value: IntWall_...`**, *not* `m_Name:`.
- `Environment.TickCount ^ DateTime.UtcNow.Ticks` seeds each generation when `UseFixedRandomSeed =
  false` — **buildings are not reproducible run-to-run.** A defect seen once may not recur.

---

## 7. Housekeeping — TEMPORARY DIAGNOSTICS STILL IN THE TREE

These were added for this investigation and **should be stripped** once the remaining defects are
closed. All are `Debug.Log` or logging helpers, so removal is low-risk and mechanical.

**Remove the logs:**

| Tag | Files / lines |
|---|---|
| `[ArchEnter]` | Arches.cs:192 |
| `[ArchPair]` | Arches.cs:402 |
| `[AppendSpan]` | Arches.cs:409 |
| `[PlaceArch]` | Arches.cs:653 |
| `[SpanMatch]` | Planning.cs:2416 |
| `[GridTrace]` | Planning.cs:386 |
| `[IndexTrace]` | Planning.cs:394, Generation.cs:561 |
| `[DoorPass]` | Generation.cs:492, 506, 514 |
| `[FinalDiag]` | Planning.cs:2108 |
| `[ReachDiag]` | Planning.cs:2550, 2571, 2587 |
| `[WallPairs]` | Planning.cs:2601 |
| `[PickerGrid]` | Generation.cs:700 |

**Remove the helpers** (once their last caller goes): `DescribeRun`, `DescribeSegments`, `TracePick`,
`DumpPickerGrid`, `DescribeFinalPlan`, `DescribeArchVsWalls`, `DescribeRooms`, `CountDoorwayWalls`,
`LogWallPairs`, `LogSealDiag`.

**KEEP — these are real, permanent observability for a real rule giving way:**

- `[ArchDropped]` (Arches.cs:470) + `NoteRuleGaveWay("archKeptOutOfDoorway", …)`
- `[SpanDrop]` (Planning.cs:2346, 2357) + `NoteRuleGaveWay("doorRestoredUnderArch", …)` and
  `NoteRuleGaveWay("pieceDroppedUnderArch", …)`

**Do not delete or move anything in `Assets/` except generated prefabs the user asks to clear.**
An earlier wildcard cleanup pass permanently deleted hand-corrected prefabs. In particular
**preserve `Assets/.../Residential/3x3/Residential_1_Bedroom_3x3 1.prefab`** — it is the user's
hand-corrected ground truth for what a correct 3x3 looks like.

---

## 8. Also unresolved

- **Ledger `pair=` room names disagree with the ledger's own `roomGrid`.** Deferred.
- **`AddBoundaryEdge` double-counts doors** in `Ledger.cs`. Known wrong.
- **`ResolveInteriorWallJoints`** in `Joints.cs` — commented out at its call site.
- **`AGENTS.md` §8** says `unity recompile` "polls to completion and reports compile errors in one
  call". **Measured false in this project** — it returns before the build finishes and reports no
  compile errors. Offered to correct; the user has not answered. Related: the §8-adjacent claim that
  `.NET` string literals are searchable as UTF-16 in the DLL is also false here (§1).

---

### 9a. ❌ REVERTED 2026-11-11 — do NOT reapply

**Both changes below were applied, then reverted on the user's instruction.** The user regenerated and
reported that the arch positions were **shifted and more incorrect** than before. The code is back to
its original state (`leftEdge = span.Position - run * (CellSize * 0.5f)`, and `IsInsideAnySpan`
restored). The section is kept only so the next session does not repeat the experiment.

| File | Change | State |
|---|---|---|
| `ModularSingleLevelHouseGeneratorTool.Arches.cs` | `PlaceArchSpan`: `leftEdge = span.Position` | **REVERTED** |
| `ModularSingleLevelHouseGeneratorTool.Planning.cs` | `DropPiecesUnderArches` via cell edges; `IsInsideAnySpan` deleted | **REVERTED** |

**What this means for the reasoning above, which is now known to be wrong or incomplete:**

- The claim that `span.Position` is the first tile's CENTRE and therefore needs no half-tile back-off
  is **not supported by the outcome**. The original half-tile back-off is what the user wants. The
  "hand-corrected 5x6" the original comment cites is the better authority, and the negative-coordinate
  observation in §3b is therefore **not** explained by this anchor.
- The ledger agreeing with itself (`archGeometry leftEdge=` equal to `first=`) proves nothing about
  whether the geometry is right — it only proves the ledger and the placer share a convention.
- `[SpanDrop] restored=` dropping to 0 and `unplannedEdge` disappearing looked like corroboration, but
  a change that moved geometry also changed which pieces fell inside the moved spans. **Agreement
  between the ledger and the pass is not evidence that either is correct.**

**The one durable finding, which is measurement rather than inference** — the kit pivots, taken from
the prefabs' own bounds. Keep this; it is not affected by the revert:

| Prefab | world bounds, local X | Pivot |
|---|---|---|
| `Arch_Kit_Standard_3m` / `_Left` / `_Right` / `_Middle` | `[0.000 .. 3.000]` | LeftEdge |
| `Wall` / `Doorway` | `[-1.500 .. 1.500]` | Centre |

**And one durable trap.** The CLI's 30 s cap is not a reliable signal: two `run_script` calls returned
`timed out after 30000ms` **and** `timed out after 5090ms` while the generation was either still
running or had already finished, and once the reply arrived mid domain-reload so the command never ran
at all. The ledger's **mtime** is the only honest completion signal — a stale ledger was twice misread
as a post-fix result.

## 9. Suggested next step

**Both reported defects are fixed (§3a-0).** The arch-placement experiment is reverted (§9a) and
should not be reapplied — the original half-tile anchor is what the user wants.

Next, in order:

1. **Regenerate a batch and look at it.** The fixed build is `Residential_1_Bedroom_3x3_4.prefab`.
2. **`req1(hallway>=2cells)=FAIL`** — this now fires on the fixed 3x3. It is a pre-existing data-quality
   rule, not a regression: the template assigns rooms by slot and the footprint can leave the Hallway a
   single cell. `frontDoorCells` is a Hallway cell either way, so `req2` still passes. Worth deciding
   whether to constrain the template or the rule.
3. **§3a** — rooms sealed by walls alone, the two `[SpanDrop] RESTORED` lines. Start from the ledger and
   instrument **which pass** leaves the room sealed. This is now the last known defect of that class.
4. **§3b** — the piece-position observation; its original evidence was the arch anchor (reverted), so
   re-check it against a current build before believing it.
5. **§3c** — the mis-attributed span. Still not investigated.
6. **§7 diagnostics** — unchanged. Nothing was stripped; `[SpanMatch]` is still present.

### Method note that cost the most time here

**Do not reconstruct the coordinate frame.** Two fixes in this file were found only after abandoning
that: the wall drop (`IsInsideAnySpan` cannot see a room pair) and the door host (a floor-vs-round
disagreement at an exact cell boundary). Both were settled by replaying the code's own arithmetic over
real values and reading `[DoorPass]` / `[SpanMatch]` for decision variables — never by converting a
prefab position back into a cell by hand. Hand conversions produced repeatedly wrong answers and
nearly buried both bugs.
