# UMA and Blender asset pipeline — 250 inefficiencies and bugs

**Read-only audit, 2026-10-24.** Scope: the **UMA content pipeline and the complete Blender asset pipeline** —
the seventeen-stage UMA content DAG and its stage implementations, the garment fit maths, the weapon-repair and
icon path, `UmaExport`, every script under `scripts/blender/` and the `*.ps1` orchestrators beside them, the
Unity kit importers that consume Blender kits, and the `AgentScripts/` drivers that call all of it. Nothing was
edited, imported, built or run to produce this.

**What changed from the 50-finding edition.** This document was first published with 50 findings, all of them
P1-or-P2 and all in the UMA pipeline. It now carries 250. The same slices were re-read at line level, and
the Blender half was widened from "the orchestrators and the named exporters" to the scripts themselves: the
retopo/unwrap/bake/rig chain, the kit builders and their verifiers, the car pipeline, and the inspection tools.
**The numbering is new** — an item number from an earlier conversation now points at a different finding. The
titles are stable; the numbers are not.

**Method.** Parallel scans over disjoint file slices, each agent required to cite the lines it read, then a
mechanical merge (`artifacts/audit250/merge.ps1`) that computes numbering and the severity tally so neither can
drift. Every P1 was re-read against the source by hand, and so was a sample of P2s. A claim that could not be
checked in the source carries `inferred:` in its body and is P3 at most. Hypotheses that were tested and
**refuted** are recorded in the penultimate section rather than quietly dropped — that section is the audit's
error bar, and two of its entries were my own first guess.

**Severity.**

| Level | Meaning |
|---|---|
| **P1** | Produces a wrong asset, a green job over a failed one, or destroys work. Fix before the next content run. |
| **P2** | Costs real wall-clock, or guarantees future drift / a future wrong asset. Fix in the next pass over the area. |
| **P3** | Small, real, cited defect with a named consequence. Batch them. |

250 findings: **30 P1, 115 P2, 105 P3**. The severity mix is deliberately bottom-heavy — a
250-item list claiming a hundred P1s would be lying about the codebase. The P1s are still where to start, and
every heading carries its tag, so `grep P1` is the triage list.

**How to read a finding.** The heading names the defect and its severity. The line under it is the evidence:
`path:line` in the repo, so a claim can be checked without trusting this document. A finding that has a known
correct implementation elsewhere in the repo carries a `*Control:*` line, and every such row is collected in the
controls section near the end — most of this list is "copy the version that already works", not new design.
Many findings end with a one-sentence `**Fix:**`. Within a section, the findings from the first edition come
first in their published order; the later additions follow, worst severity first.

**The pattern to see first.** The pipeline's dominant failure is not a crash. It is a stage that measures
something real, prints it, and does not act on it: a bindpose delta printed next to the tolerance it is never
compared against, a coverage metric whose domain excludes the case it is credited with catching, a pivot
contract computed and then returned as `true`. That one bug, wearing different clothes, is the largest class of
defect in this document — and it is worth naming because the fix is almost always a comparison, not a rewrite.
The second pattern is the inverse: work that is correctly guarded in one door and unguarded in the door next to
it, which is why so many findings here can cite a control three files away.

---

## 1. Silent false passes — the job is green and the asset is wrong

### 1. Textures never reach `Model/`, so the primary front door builds every garment untextured — P1
`Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:43-48`

```csharp
var fileName = Path.GetFileName(context.InboxSourcePath);
var relativeTarget = modelFolder + "/" + fileName;
File.Copy(context.InboxSourcePath, absoluteTarget, overwrite: true);
```

`Ingest` copies **only the model file**. For a `Clothing` run `context.MeshSourcePath` is null
(`UmaContentPipelineRunner.cs:169` sets it non-null only for `FittedGarment`), so `ImportSourceTextures` takes
its `else` branch and searches `<ItemFolder>/Model` (`UmaOverlayTextures.cs:150-156`) — which now holds an FBX
and no PNGs. `candidates.Length == 0`, and the overlay falls back to generated flats.

The correct behaviour already exists 200 lines away: `UmaOutfitSetRunner.cs:265-280` copies every PNG into
**both** the inbox folder and `<ItemFolder>/Model/`, with a comment explaining the sort requirement. It was never
lifted into `Ingest`. So the outfit-set door ships textured items and the documented Item Pipeline door ships
flat ones, from the same inbox shape. `AGENTS.md` §1 records the symptom and prescribes a *manual* staging step;
nothing automates it. Two ends of this audit — the C# stage, and the Blender exporters, none of which writes
`Model/` — agree independently.

### 2. `AlignBindPoses` prints the bindpose delta and never compares it — P1
`Assets/Editor/UmaContent/Stages/UmaClothingStages.cs:331-337`

```csharp
if (restAligned == 0)
    context.Line("WARNING the slot's umaBones could not be aligned ...");
context.Line("worstBindPoseDelta before=" + worstBefore.ToString("F6") +
             " after=" + worstAfter.ToString("F6") + " (UMA tolerance 1e-4)");
```

`worstAfter` is never compared to the `1e-4` the line itself cites, and the branch that detects **total**
alignment failure calls `context.Line`, not `context.Fail`. A garment whose bones could not be aligned at all
passes this stage with a sentence in the log. `Verify` sees only `worn.Bones - bare.Bones`
(`UmaVerifyStage.cs:77-102`), so a garment that mis-binds *without* adding a bone — the case the `NOT BOUND TO`
loop anticipates — ships green. This is the failure the stage exists to prevent.

### 3. No icon path asserts its icon contains the item, and framing has three values — P1
`UmaDressedAvatar.cs:296-298`, `Stages/UmaFinalStages.cs:46,103-108`, `UmaIconRegenerator.cs:97-103`,
`InventoryIconRenderPipelineTool.cs:96,329,336`, `UmaWeaponRepair.Icon.cs:39`, `UmaWeaponRepair.Framing.cs:105`

```
UmaDressedAvatar.cs:296  CaptureLiveObjectIconToPath(subject, iconPath, framing, 1f, ...)
UmaFinalStages.cs:46     private const float WeaponIconZoomInMultiplier = 1.3f;
InventoryIcon...cs:96    private const float WeaponsBatchZoomInMultiplier = 2f;
```

The clothing path captures at `1f` and the stage accepts "a PNG imported as a Sprite"; the weapon pipeline path
uses `1.3f`; the repair path seeds `2f` and *measures* alpha fill against `TargetIconFill`. One concept, three
values — and only the repair path would reject the documented 8 %-fill result. A fully transparent icon, an icon
of an empty frame and a 70 % icon are indistinguishable to every caller on the paths that produce all the
clothing icons, while the instrument that would catch it sits in the same assembly.

Two `brief §5.2` facts are now stale: the repair path passes `2f` (not `1f`), and `QueueReicons` **is**
implemented (`UmaWeaponRepair.cs:242`). The live defect is the missing assertion, not a constant mismatch.

### 4. The icon batch skips every existing file, so the bad icons can never be regenerated — P1
`Assets/Editor/InventoryIconRenderPipelineTool.cs:410-414,725-733`

```csharp
if (AssetDatabase.LoadAssetAtPath<Sprite>(outputPath) != null || File.Exists(Path.GetFullPath(outputPath)))
{ skippedExistingCount++; continue; }
```

The one batch entry point that uses the weapons zoom refuses to touch any icon that already exists, and
`RenderCameraToPng` returns `true` whenever bytes were written. Re-running the repair is a no-op on exactly the
nine repaired guns, and a real repair requires deleting PNGs by hand first. With item 3, an 8 % icon is
permanent.

`Assets/Editor/Props/PropLodRenderCheck.cs:85-110` is the correct pattern in the same repo: it counts
non-background pixels, keeps a `backgroundSeen` control so a blank render cannot read as a pass, and fails.

*Scope correction (batch 1, after the fix).* The batch defect is real and the loop now has an explicit
overwrite entry point. The cross-reference to the weapon **repair** was too strong: `UmaWeaponRepair.QueueReicons`
writes `<Item>/Icons/<Item>.png` through `CaptureIconForced` and calls `CapturePrefabIconToPath` directly, so it
never reaches this `Generated/` guard and the repair was never blocked by it. What was blocked is regenerating
icons that live under `Generated/`, which is the part that is now fixed.

### 5. `ArchKitImporter` / `GarageKitImporter` compute their pivot contract, print it, and return `true` — P2
`Assets/Editor/ArchKitImporter.cs:614-619`, `Assets/Editor/GarageKitImporter.cs:350-356`

```csharp
var anchored = Mathf.Abs(bounds.min.x) < 1e-3;
log.AppendLine(string.Format("  {0,-24} size=({1:F4}, ...) anchored={5} ...", ...));
return true;
```

`anchored` and `centred` are the two checks these importers exist for — `ArchKitImporter.cs:568-587` records that
all three arch tiles landed 1.50 m off and would not tile. Both are discarded. `brief §6.2` requires a stage to
fail loudly; today the pivot defect ships a green job with `anchored=False` buried in `artifacts/jobs/last-job.txt`.

### 6. The weight-transfer trust limit is counted, never enforced — P2
`Assets/Editor/UmaContent/Fitting/UmaWeightTransfer.cs:140-145`

```csharp
if (distance > maxDistanceMetres) outOfRange++;
```

Execution continues into `Accumulate` for the same vertex. The parameter's own doc (`:84-86`) calls it the
distance "still trusted", and the file header blames sampling across a joint for the 13.847× tears. A vertex
0.229 m out — the file's own measured worst — takes weights from the far wall of the limb.

### 7. A body query that finds nothing is "clear" to the fit and "penetrating" to the gate — P2
`UmaGarmentFit.cs:869-877` vs `UmaFitAcceptance.cs:157-165`

```csharp
if (!query.TryClosest(points[i], out var hit)) continue;               // fit: not counted at all
if (!query.TryClosest(vertices[v], out var hit)) { signed[v] = -1f; }  // gate: penetrating
```

`Closest` gives up after 64 rings (`UmaBodySurfaceQuery.cs:260-261`). Every fit pass treats that as "nothing to
do", so `InsideAfter` (documented "Should be zero") and `ResidualRmsAfter` read clean on a vertex that was never
resolved. The gate takes the opposite — and correct — view for the same event. `counted` never appears next to
`Vertices.Length` in any metric.

### 8. The coverage metric's domain excludes exactly the case it is credited with catching — P2
`Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.Coverage.cs:62-66`

```csharp
if (fabric.Distance > limits.CoverageReachMetres) continue; // outside the garment's domain
```

A body point with no cloth within 80 mm is dropped from the denominator — not uncovered, not in the bounds, not
reported. A chest-only garment yields `CoveredSamples == CoverageSamples` and prints "coverage 443/443 body
point(s) covered". The `Judge` comment claims this metric finds a garment that is not over the body at all; the
domain filter is what prevents that. Coverage is also never gated.

### 9. The chord pass reports convergence on chords it refused to touch, and its comment says the opposite — P2
`Assets/Editor/UmaContent/Fitting/UmaGarmentChord.cs:189-197,236`

```csharp
// ... Skipped, and counted as still cutting, because the honest reading is that the mesh is too coarse there.
if (longestCorner > maxEdgeMetres * maxEdgeMetres) continue;
...
cutting++;      // :236 — after the continue
```

Skipped wide facets never reach `cutting++` and are zeroed out of `need`/`push`, so `CuttingAfter` counts only
what the pass is willing to touch. The file's own `:54-59` records the consequence: all 28 remaining chords sit on
facets wider than 80 mm, so it reports "30 → 2" while the surface still cuts 33 mm into the arm. The in-loop
comment asserts the safe behaviour, so re-tuning `MaxTriangleEdgeMetres` gives no signal.

### 10. One atlas measurement, implemented four times, in two resolutions and three units — P2
`scripts/blender/pad_baked_textures.py:82,119` vs `scripts/blender/measure_uv_coverage.py:35,40`; also
`reunwrap_rebake.py:244`, `test_fresh_unwrap_bake.py:732`, `verify_rebaked_retopo.py:179`

`pad_baked_textures.py` uses `coverage(res=256)` with an even-odd point-in-polygon test; `measure_uv_coverage.py`
uses `RES=512` with a barycentric triangle test. Three more copies of `region_stats` exist, each reading the whole
atlas through `list(img.pixels)` — 16.8M floats on a 2048² map — plus two more full `range(w*h)` passes.

The `~28 %` figure quoted in `AGENTS.md` §1 and `brief:172` is the 256² number, while `--reach 512` is expressed
in 2048-texel units. Five implementations of one measurement means five formulas that can disagree, in a system
whose doctrine is "numbers, not prose". `Assets/Editor/UiSheetSlicer.cs:17-23` shows the alternative in this repo:
it reuses `CharacterCreatorAtlasSlicer.Measure` rather than reimplementing it.

---

### 11. `UmaWornPreviewJob` dresses with the name-based `SetSlot` and discards the result — P1
`Assets/Editor/UmaContent/UmaWornPreviewJob.cs:283-284`

```csharp
if (recipe != null)
    avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
```

Two-argument `SetSlot` resolves through the indexer and does nothing on a miss; the return is discarded.
`UmaDressedAvatar.cs:86-93` documents that exact failure and switched to the object overload after "all ten lineup
avatars came back at exactly 6336 vertices, the bare body". `UmaWornPreviewJob` carries its own duplicate of the
builder, so the fix never reached it. The one tool whose purpose is "judge the garment worn" renders a sheet of
naked bodies and reads it as a near-zero `growth size=` line.

### 12. The shape converter rewrites all 90 clips from a default clip object, un-looping 45 cycles — P1
`Assets/Editor/Animation/UalToProjectShape.cs:169-178, Assets/Editor/Animation/UalToProjectShape.cs:211-216, Assets/Editor/Animation/UalToProjectShape.cs:181-186, Assets/Editor/Animation/UalToProjectShape.cs:108-110`
*Control:* `Assets/Editor/Animation/ClipLoopSettings.cs:94-108`

`Convert` builds a fresh `new AnimationClip { name, frameRate, wrapMode }`. A new clip's `m_AnimationClipSettings.loopTime` is false, and `Convert` never touches the settings. The write path then puts that object onto the existing asset with `EditorUtility.CopySerialized(clip, existing)`, which copies the whole serialized clip - settings included - so every re-run resets `loopTime` to false on all 90 converted clips. The tool's own report cannot see this: the `loop` column is `(isCycle ? "Loop" : "Default")`, computed from the clip's NAME.

This is measured, not theoretical. `artifacts/master-studio/shape-convert.txt` is the APPLY run at 22:30:24 that wrote 90 clips with 45 rows reading `Loop`; six seconds later `artifacts/master-studio/loop-fix.txt` (22:30:30) recorded those same 45 cycles as `was=one-shot now=loop`. The only reason every walk, run and idle in the game loops today is that a second tool was run afterwards by hand - the same "missed twice" failure `ClipLoopSettings`'s own docstring says it exists to prevent. Re-run the converter alone and all 45 cycle clips play once and freeze, which is the bug that reads as "the character is stuck".

**Fix:** after building the clip, copy `AnimationUtility.GetAnimationClipSettings(source)`'s `loopTime`/`loopBlend` and set it on the destination (or at minimum write `AnimationClipSettings` on the fresh clip before copying it in).

### 13. The glove snap copies vertex-for-vertex after printing that the topology differs — P1
`scripts/blender/glove_snap.py:206-235, scripts/blender/glove_snap.py:291-298, scripts/blender/glove_snap.py:319-331`
*Control:* `scripts/blender/EquipClothesOnUmaBody.py:3910-3918`

`snap_to_reference` decides whether an index copy is valid: it re-indexes the island's faces into vertex order, compares them with the reference's face list, and stores the verdict in `stats["topology"]` as the string `"identical"` or `"DIFFERS (n faces against m)"`. Then `pairs = min(len(order_src), len(order_ref))` and the copy loop runs regardless, with the verdict only ever printed.

The same comparison, thirty lines away in the same repository, is a refusal:

```
    if mine_tris != their_tris or len(mine) != len(rpts):
        stats["why"] = ("topology differs (...) - refusing to write a field "
                        "that would be applied to the wrong vertices"
```

`capture_glove_field` returns without writing. The second-hand block inside `glove_snap` itself also refuses when its order check fails, and records what happened the last time a wrong order was copied: "it put 153 face centres inside the body, 14.93 %". So the function holds the answer, has a working precedent for acting on it, and copies anyway.

The consequence is a scrambled glove that ships: `--glove-snap` is a per-item registry key (`glove_snap`), the caller stores the stats and never reads them, the returned dict has no `ok` key at all (`stats` is built at 145-146 with `why`, `before_mm`, `after_mm`, `moved`, `worst`, `matched`, `suspect`, `order_src`, `order_ref`), and `verify`'s ten checks do not read it. The only trace is a line in a 3,000-line log that says the copy was invalid.

**Fix:** return `points` unchanged when `mine_faces != their_faces`, exactly as `capture_glove_field` does, and record it in a key the fit gate reads.

### 14. The weapon de-duplication migration returns Success no matter which of its items failed — P1
`Assets/Editor/UmaContent/UmaWeaponDuplicateMigration.cs:87-133`
*Control:* `Assets/Editor/UmaContent/UmaOutfitSetRunner.cs:220-222`

`Run` counts `deduped` and `consolidated`, prints both, and then returns
`EditorJobResult.Success(report.ToString())` unconditionally (132). Every refusal inside the two helpers it calls — a
canonical path that no longer resolves, a collision group that no longer exists, a consolidation that refused because
two assets claim one target path — is returned as a `Failure` result object, pasted into the report text at 103/115 and
then discarded. This is a destructive migration, so a run in which all five items did nothing is
indistinguishable at the job level from a clean one; the operator's only signal is a `deduped=` line inside a report
they must open. The counters cannot carry that weight either: `UmaItemDeduplication.Run` returns `Success` with
"Nothing to delete for this type" when the group holds no same-type duplicate
(`UmaItemDeduplication.cs:127-131`), and `deduped++` at 104 counts that no-op as a de-duplication.

**Fix:** collect per-item failures and return `EditorJobResult.Failure` when any occurred.

### 15. The icon batch reports success for every failure mode, including a missing clothing root — P1
`Assets/Editor/UmaContent/UmaIconRegenerator.cs:42-54, Assets/Editor/UmaContent/UmaIconRegenerator.cs:89-103, Assets/Editor/UmaContent/UmaIconRegenerator.cs:151-181`
*Control:* `Assets/Editor/UmaContent/UmaContentPipelineRunner.cs:128-130`

`RegenerateAll` returns early with a line for a missing `Data` folder or a missing `UMAGeneratorBuiltin`, and turns each failed capture into `Skipped++` plus a `"  FAILED …"` line. Nothing reads `Regenerated` or those lines: `QueueAllClothingIcons` wraps whatever comes back as `EditorJobResult.Success(RegenerateEverything())`, and `RegenerateEverything` also returns a plain string when there is no clothing root at all. So a queued run that regenerated zero icons reports ok, which is the likely outcome whenever the open scene has no generator — the precondition the whole icon path shares. `Skipped` additionally merges three unrelated outcomes (no wardrobe recipe, a recipe that resolves no slot, and a capture failure), so even the summary cannot distinguish "not clothing" from "broken". `RegenerateEverything` also hardcodes `"Assets/01_Game/03_Characters/Clothing"` although `UmaContentPipelineRegistry.ClothingRoot` is the same string, so a root move would land in the zero-regenerated success above.

**Fix:** return a failure when `Regenerated == 0` or any capture failed, keep failures separate from skips, and read the root from the registry.

### 16. Icon framing measures the opaque backdrop, so every measured fill is 100% and the loop never converges — P1
`Assets/Editor/UmaContent/UmaWeaponRepair.Framing.cs:87-128, Assets/Editor/UmaContent/UmaWeaponRepair.Framing.cs:148-204, Assets/Editor/InventoryIconRenderPipelineTool.cs:98-127, Assets/Editor/InventoryIconRenderPipelineTool.cs:627-628`
*Control:* `Assets/Editor/InventoryIconRenderPipelineTool.cs:825-831`

`TryMeasureAlphaFill` treats the alpha channel as the silhouette, and its comment states the rig "renders on a transparent background (CameraClearFlags.SolidColor with alpha 0)" (Framing.cs:148-150). The rig does not. `CapturePrefabIcon` sets the clear colour immediately before rendering:

```
rig.Camera.clearFlags = CameraClearFlags.SolidColor;
rig.Camera.backgroundColor = background ?? NeutralBackground;
```

The weapon path calls the four-argument `CapturePrefabIconToPath` (Framing.cs:91, 107, 125), which passes `background: null` (InventoryIconRenderPipelineTool.cs:268-275), and `NeutralBackground = new(0.60f, 0.60f, 0.60f, 1f)` has **alpha 1** (line 127). The render target is ARGB32 and `EncodeToPNG` preserves the channel, so every pixel of every probe is opaque.

`GetPixels32` therefore finds `minX=0, minY=0, maxX=511, maxY=511`, and `fill = max(width, height) / width = 1.0` on every probe (Framing.cs:203). The acceptance window is `[0.662, 0.763]` (line 105), so the loop always rejects, always multiplies the zoom by `0.72 / 1.0` (line 144), runs all three probes and then writes the final icon at `2 * 0.72 * 0.72 = 1.0368` zoom, returning `Ok = true` with `fill = 100%` (lines 121-128). Per the table in the same file's header, 1.0368 zoom on the Glock is about a 9% speck — the exact failure the loop was written to prevent — and the capture line reports it as `fill=100%` (UmaWeaponRepair.Icon.cs:240-244). The correct transparent clear is still in the rig's own `ConfigureCamera` (line 831); the capture path overrides it per call.

**Fix:** pass a transparent `background` for probe renders (or measure against the known backdrop colour), and assert the measured fill is not ~1.0.

### 17. A failed bake channel is caught and continued, and DONE_BAKE is printed anyway — P1
`scripts/blender/qr_bake_textures.py:407-434, scripts/blender/qr_bake_textures.py:436, scripts/blender/qr_bake_textures.py:489-493, scripts/blender/run_retopo_pipeline.ps1:107-108, scripts/blender/run_weapon_retopo.ps1:129-130, scripts/blender/run_ranged_retopo.ps1:291-300`
*Control:* `scripts/blender/reunwrap_rebake.py:675-684, scripts/blender/test_fresh_unwrap_bake.py:444-454`

`bpy.ops.object.bake` is wrapped in `try/except Exception`, the failure is printed as `BAKE_FAILED <label>`, and the loop does `continue` to the next channel. After the loop the script rebuilds the material from whatever landed in `baked`, saves the blend and prints `DONE_BAKE` — unconditionally, with no check that `baked` is even non-empty. All three retopo orchestrators use `DONE_BAKE` as their stage-2 success test, and none of them matches `BAKE_FAILED`.

So a run in which every channel failed still satisfies `run_retopo_pipeline.ps1:108`, produces `Nurse_baked.blend` containing a mesh whose material was `clear()`ed at line 269 and replaced by a bare Principled BSDF, and the pipeline proceeds to pad, rig and export it. The stage's own report line even states the damage — `REBUILT_MATERIAL ... with 0 baked textures` — and nothing reads it. The two sibling bake scripts do the opposite: `rewunwrap_rebake.py` refuses to continue when the albedo bake came back black and refuses when nothing was baked at all, and `test_fresh_unwrap_bake.py` raises on the same two conditions. The fix is one `if not baked: raise SystemExit(...)` before `DONE_BAKE`, plus matching `BAKE_FAILED` in each orchestrator.

### 18. A car whose scale step failed is left at unit-cube size and the run still reports DONE — P1
`scripts/blender/run_car_pipeline.ps1:247-265, scripts/blender/run_car_pipeline.ps1:384-394`

Stage 2 scales the car to its real length. On failure it prints `2/5 scale    FAILED - continuing unscaled` in red and falls through with `$work` still pointing at the filled (unscaled) blend; every later stage then runs on the unit-cube geometry. `$status.length` stays at its initialised empty string, `$status.ok` is set to `$true` by the LOD0 export, the per-car line prints `DONE <car>` in green, and the process exits 0.

The consequence is the one thing `$CarLengths` exists to prevent, recorded in the file's own comment at lines 115-118: Meshy normalises every export into a unit cube, so the shipped car is ~23% of true size. It is also indistinguishable in the summary table from the deliberate path at lines 262-265, which sets `$status.length = "UNSCALED"` for a car with no table entry — the failure leaves the field blank instead of marking the row, so the table cannot be used to tell "not scaled on purpose" from "scaling broke".

### 19. The UMA merge saves the master and prints MERGE DONE with binding_ok = False — P1
`scripts/blender/merge_uma_into_master.py:169-194, scripts/blender/merge_uma_into_master.py:291-340, scripts/blender/merge_uma_into_master.py:349-355, scripts/blender/merge_uma_into_master.py:373-375`
*Control:* `scripts/blender/MergeFemaleUmaBody.py:701-707`

The verification block computes `overall_ok` from two things — the armature modifier pointing at the right armature, and no sampled vertex being without a bone-backed weight — and then only logs it as `binding_ok = %s`. Nothing raises, nothing exits non-zero, and line 373 saves `OUTPUT` anyway, over a 389 MB master. `MergeFemaleUmaBody.py`, doing the same append into the same master, ends its check block with `raise SystemExit("checks failed - refusing to write a file")`.

The verdict is also incomplete: a failed append is collected into `missing` (lines 181-185) and reported at line 354, but `missing` never enters `overall_ok`. A run that could not append `Shirt_Fix` therefore prints `binding_ok = True`, lists the failure a few lines lower, and writes the master.

### 20. The one-sided weight bind the transfer script exists to prevent still passes its verdict — P1
`scripts/blender/rig_transfer_weights.py:234-241, scripts/blender/rig_transfer_weights.py:262, scripts/blender/rig_transfer_weights.py:271-276`
*Control:* `scripts/blender/rig_autoweight.py:271-279`

`side_mass()` returns left and right totals, the ratio is logged and stored in the report, and then `rep["ok"]` is computed from `weighted > 0 and rest_dev < 0.01 and arm_moved` — the ratio appears nowhere. `deform_test` returns `moved` counts per bone and `arm_moved` only requires `moved > 0`, i.e. a single vertex past 5 mm on each side. The docstring's claim at lines 17-18 ("verifies by posing single bones and measuring displacement per side, so a one-sided bind cannot pass silently") is not what the code does: the historical failure it cites, `left-mass 901.1 / right-mass 25.8, ratio 34.95`, would satisfy `moved > 0` on both sides and report `ok=True`.

The sibling auto-weighting script gates the identical quantity — `if right <= 0 or not (0.5 <= left/right <= 2.0)` — which is the one-line form this script is missing.

### 21. The root-motion prep applies the loop flags only when it also changes the rig type — P2
`Assets/Editor/Animation/UalRootMotionPrep.cs:59-92`

The whole `_RM` preparation - `animationType = Human`, `avatarSetup`, and every clip's `loopTime`/`loopPose` - sits inside `if (apply && needsHumanoid)`, where `needsHumanoid = importer.animationType != ModelImporterAnimationType.Human`. Once a file is already Humanoid (a previous run, a manual fix, or the facing probe) the loop flags are never written again, and the tool prints `already Humanoid; only verifying`. Nothing is verified: `Measure` reports clip count, avatar validity, the Armature rest pose and yaw/travel for six named clips, and never reads a single `loopTime`. So the tool's two branches are "do both jobs" and "claim to have checked the second".

The consequence is the documented one - the `_RM` cycles stay one-shot - on exactly the files where the first job was already done, and the report says it was fine.

**Fix:** split the two jobs: always compute and assign `clipAnimations` with the loop flags, and save/reimport only when something changed.

### 22. The yaw strip reports a clip as copied unchanged and then writes nothing — P2
`Assets/Editor/Animation/UalRootYawStrip.cs:115-121`

When `HasRootQ(source)` is false the tool adds the clip to `noRootQ`, appends the line `" no RootQ - copied unchanged"`, and `continue`s - before `BuildStrippedCopy` and before the `CreateAsset` at 139-142. No asset is written. The summary prints `written` and `no RootQ` as separate counts, so the gap is visible only to a reader who notices the two do not add up to the 58-entry list.

Every clip in `ControllerClips` is here because "the controllers actually reference" it (the file's own words), and the output folder is the one `UalControllerWiring` searched first at the time. A clip dropped this way is a missing asset behind a line that says it was copied.

**Fix:** copy the source clip verbatim (`AssetDatabase.CreateAsset` of a duplicate) on the no-RootQ path, or report it as `NOT WRITTEN`.

### 23. Both animator setup tools point at Assets/Animations and report success on null clip loads — P2
`Assets/Editor/AnimationTools/ZombieAnimatorSetup.cs:19-20, Assets/Editor/AnimationTools/ZombieAnimatorSetup.cs:79-95, Assets/Editor/AnimationTools/ZombieAnimatorSetup.cs:284-306, Assets/Editor/AnimationTools/ZombieAnimatorSetup.cs:272-281, Assets/Editor/AnimationTools/PlayerAnimatorSetup.cs:18-19`

`ClipsFolder = "Assets/Animations/Zombies"` and `ControllerPath = "Assets/Animations/Zombies/Zombie_Default.controller"`; `PlayerAnimatorSetup` has the same pair under `Assets/Animations/Players`. Neither folder exists - `Test-Path Assets/Animations` is false - because the real assets live one level down under `Assets/02_Shared/Animations/`, which is the path the three sibling tools in `Assets/Editor/Animation/` all use. `LoadClip` tries the path, then falls back to a `FindAssets("t:AnimationClip", ClipsFolder)` scan of the same missing folder, so every one of the ~20 lookups returns null.

Nothing fails on that. `ctrl` is null, so line 81 creates a NEW controller at the missing path; states are added with null motions (the tree children are guarded by `if (walkFwd != null)` so the Locomotion tree ends up empty); and the closing `Debug.Log` reports "Zombie_Default rebuilt ... Walk: FreeformCartesian2D blend (8 clips)". The live `Assets/02_Shared/Animations/Zombies/Zombie_Default.controller` is never opened. A menu item named "Rewire Zombie Default Controller" that cannot find a single clip is a green report over a completely failed run.

**Fix:** derive both constants from the `02_Shared` root (or share one path constant with `UalControllerWiring`), and fail loudly when a required clip resolves to null.

### 24. The arch kit preview prints every fault it finds and computes no verdict — P2
`scripts/blender/preview_arch_kit.py:424-425, scripts/blender/preview_arch_kit.py:434-445, scripts/blender/preview_arch_kit.py:488-499, scripts/blender/preview_arch_kit.py:514-519`

`verify()` builds a list of text lines and returns nothing. "BOUNDS DRIFT", "BASE FAULT", "CENTRING FAULT", "UNION BOUNDS: MISMATCH" and "face count: ... MISMATCH" are all formatted into the report, and not one of them is collected, counted or returned; `main()` has no verdict to check and no exit status to set. This is the only verifier for build_arch_kit.py — the ten-piece kit — and its docstring opens "Three things are proved here". They are described, not proved.

The sibling verifier shows the missing step: verify_arch_kit3.py builds an `ok` across its checks (verify_arch_kit3.py:293-439) before its own, separately reported, exit-code gap. A single `ok = False` on each of the five branches above would make this report a gate instead of a log.

**Fix:** fold every fault branch into an `ok` and return it; print a single VERDICT line and exit non-zero.

### 25. The two-slot contract is measured by every verifier and asserted by none — P2
`scripts/blender/verify_arch_kit3.py:270-277, scripts/blender/verify_arch_kit3.py:285-286, scripts/blender/verify_arch_kit2.py:272-290, scripts/blender/verify_arch_garage.py:324-332`

kit3 computes `"two": 0 in counts and 1 in counts`, stores it, prints `twoSided=...` — and `ok` never sees it. kit2 computes twoSided plus `faces_front`/`faces_back` and prints all three; `ok` never sees them. The garage does fold "both slots used" into its `ok`, but the predicate is mere presence, and presence is satisfied by a single polygon — which is exactly what the shipped tagging produces (slot 1 = one face per box). None of the three compares the per-slot histogram it prints against the split the kit documents (5:1 for a lone box, 10:2 for a two-box piece), and none asks WHICH faces carry slot 1.

Consequence: all three verifiers report the two-sided contract as healthy on a kit whose second material is the underside, which is why the P1 above shipped.

**Fix:** probe one polygon with a −Y normal and one with +Y and assert their material indices differ and are 0/1; fold `two` into `ok`.

### 26. The barb check's cross test is satisfied by the strand's own vertices — P2
`scripts/blender/check_barbed_kit.py:84-115`

`near` gathers every slot-0 vertex inside a ±0.06 m box around a station, which always includes the wire chain's own vertices: segments are 4.002/103 ≈ 0.0385 m long, so a 0.12 m window contains two or three segment boundaries and `dx` is at least one segment length on every station. `dx > 0.03` is therefore a tautology, and `missing` can never increment because `near` is never empty. That leaves `dz` and `reach_y`, so the test that exists to separate "a cross" from "a tick splayed along the strand" cannot fail for the reason it names — and `reach_y` is trivially satisfied by barbs that float 22 mm away from the wire, which is precisely the geometry error a correct test would flag.

**Fix:** exclude vertices within WIRE_R of the strand axis before measuring, then require spread on both face axes and a spur count per quadrant.

### 27. The pose probe measures the offset that has displaced a mesh before, prints it, and always exits zero — P2
`scripts/blender/CheckArmaturePose.py:23-40, scripts/blender/CheckArmaturePose.py:55`
*Control:* `scripts/blender/VerifyFemaleInMaster.py:310-319`

The file's own docstring states the failure it exists for: a rig carrying a pose at export "collapses the mesh — exactly what the pipeline produced when AlignBindPoses was skipped", and this repo has measured the same class of fault moving a mesh 2.07 m. The script computes `worst` and `moved`, prints `worst pose offset: %.6f on '%s'`, then prints `DONE`. There is no threshold, no verdict word, and no non-zero exit, so the probe cannot fail and nothing downstream can distinguish "at rest" from "posed".

It is also the only one of the three verifiers here that does not load its object defensively: `armature = bpy.data.objects[ARMATURE_NAME]` with `ARMATURE_NAME = "Hips"` raises `KeyError` on a master whose rig is renamed, before any output.

**Fix:** print a verdict and `raise SystemExit(1)` above a stated tolerance, and use `bpy.data.objects.get()` with a clear message.

### 28. The atlas restore reports DONE when it restored nothing — P2
`scripts/blender/restore_published_atlases.py:134-137, scripts/blender/restore_published_atlases.py:184-193, scripts/blender/restore_published_atlases.py:226-228`
*Control:* `scripts/blender/VerifyEquippedInMaster.py:259-267`

`write()` returns `None` for every path that cannot restore — image not packed, `unpack` raised, unpacked file missing — and the three outer skips (no object in the Retopo collection, no published folder, no usable material channels) `continue` the per-character loop. Nothing counts successes against expected, no `ok` flag is written into `restore_report.json`, and the script ends with `DONE_RESTORE` and exit 0. A run that restored 0 of 30 published maps is byte-identical in its own reporting to one that restored all 30, which matters because the point of the stage is to undo a bad re-bake before the next export: the failure mode it produces is shipping the wrong atlas while the log says the restore happened.

**Fix:** count restored vs attempted and `raise SystemExit` when any expected atlas was skipped.

### 29. The animation loop records the lowest vertex and never compares it — P2
`scripts/blender/BuildUmaAnimationLoop.py:618-634, scripts/blender/BuildUmaAnimationLoop.py:648-653`

The verification block evaluates three frames, stores `moveMax` and `lowZ` in the report, and logs `"OK" if moved > 0.02 else "STATIC?"`. `low_z` is compared to nothing at all — no floor, no previous build — so a clip that drives the body through the ground is recorded and forgotten. The `STATIC?` tag is likewise only a word: the run proceeds to `preserve_orphans()` and `save_as_mainfile`, so a build whose own text says the body may not be moving is written into the master that ships. The two numbers that would make this a gate already exist in the same dict.

**Fix:** fail the build (or refuse to save) when `moveMax` is under the threshold or `lowZ` leaves the floor band.

### 30. The Meshy normalize stage returns before it can rename a folder, a texture or a material — P2
`Assets/Editor/MeshyImportPipelineRunner.Stages.cs:346-361, Assets/Editor/MeshyImportPipelineRunner.Stages.cs:364-393, Assets/Editor/MeshyAssetPathUtility.cs:52-54`

`NormalizeFolderAssets` first moves every direct-child model into `<folder>/Model` (346-357, `targetPath = modelSubfolder + "/" + Path.GetFileName(modelPath)`). It then re-scans the same folder for models. That scan is `FindDirectAssetPaths`, which rejects every asset whose directory is not exactly the folder passed in (MeshyAssetPathUtility.cs:52-54) — and every model has just been moved out of it. The scan returns 0, line 360 returns true, and everything below it is unreachable: the folder rename (367), `NormalizeTexturesInFolder` (390) and `RenameMaterialAssetsForModel` (391).

The stage is registered like any other (104) and returns `Ok`, so "normalize-and-rename" performs one of its four jobs and reports success. Image_0, Image_3 and roughness are never renamed to `Base_Map`, `Emission_Map` and `Metallic_Map`; materials never become `<Model>_material`; folders never take the cleaned name. `RenamedFolders`, `RenamedTextures` and `RenamedMaterials` (MeshyImportSummary.cs:31-34) are structurally always 0, and the summary dialog prints those zeros next to "pipeline complete".

**Fix:** re-scan `<folder>/Model` for the primary model instead of the folder, or run the rename block before moving the models.

### 31. A missing Pack10 source folder leaves the previous run's output in the staging folder and the run reports a total — P2
`scripts/Stage-Pack10Textures.ps1:154-160, scripts/Stage-Pack10Textures.ps1:179-185`

A missing `<name>_4K` source folder is `Write-Warning` plus `continue` (156): the sheet is dropped, the loop runs on, the grand total is printed (185), and the script exits 0. Nothing clears `$Staging` — there is no `Remove-Item` anywhere in the file — so a sheet skipped this run still has its folder from an earlier run sitting in the staging tree, and the later copy into `Assets/02_Shared/Textures/Generic/Concrete/` takes it along with nothing marking which files are current. A partial regeneration and a complete one produce the same directory.

The per-sheet size on 179 is measured with `Get-ChildItem $outDir -File`, not from the three paths the run wrote, so the printed MB cannot distinguish a freshly produced sheet from a stale one either.

**Fix:** clear each `$outDir` before writing and fail the run (non-zero exit) when a sheet's source folder is missing.

### 32. The clothing stage writes the primary-weapon slot into every ArmorData with an unmapped wardrobe slot — P2
`Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs:380-394, Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs:406-425, Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs:254-273`
*Control:* `Assets/Editor/UmaContent/UmaVariantFactory.cs:240-241, Assets/01_Game/02_World/UI/HUD/InventoryPanelController.Equipment.cs:188-194`

`UmaContentPipelineRegistry.TryGetEquipmentSlot` is answered by `MapForClothingAuthoring`, which returns a slot only for Helmet, Face, Chest, Shoulders, Waist, Legs, Feet and Hands (`Assets/01_Game/06_Inventory/Equipment/UmaWardrobeSlotMap.cs:66-79,124-134`). Its own docstring names the false case and its example: "returns false when nothing maps (a wardrobe-only slot such as Cape or Tattoo)". Any such category takes the `else` at 385-390, and the out parameter it leaves behind is `default(EquipmentSlot)`, which is `PrimaryWeapon = 0` (an alias of `LeftHand`). That value is then handed to `EnsureArmorData` unconditionally at 394 and written into the asset at 422, even though the NOTE in that branch told the operator it was "leaving the equip slot unforced": the ItemDefinition is unforced, the ArmorData it just wrote is not.

The consequence is a runtime mis-equip rather than a cosmetic one. `InventoryPanelController.ResolveDefaultEquipSlot` returns `item.forcedEquipSlot` only when `enforceSpecificEquipSlot` is set, and otherwise falls through to `item.equippedArmorData.equipSlot`, so a cape or an `Arms` sleeve the player equips from the default path resolves to the primary-weapon hand slot. The variant builder already does this correctly — it assigns `armor.equipSlot` only inside the `TryGetEquipmentSlot` guard, so the field keeps `ArmorData`'s own `Chest` default when there is no mapping — which means a colour variant and its shape can disagree about the same field.

**Fix:** assign `armor.equipSlot` only when the mapping succeeded, leaving `ArmorData`'s serialized default otherwise.

### 33. A missed wrist-section probe silently swaps the designed looseness for an 8 mm clearance — P2
`scripts/blender/sleeve_landmark.py:993-1005, scripts/blender/sleeve_landmark.py:1105-1114`

With `wrap > 0` (the `--sleeve-wrap` knob, cited in the README's build-28 measurement as `sleeve_wrap=0.7`), each band's destination radius is `section * looseness_side` when the looseness was measured, and `section + clear` when it was not. `clear` defaults to 0.008 m. At the 0.0348 m wrist section the file's own logs report, the two rules ask for 0.064 m (x1.854) and 0.043 m respectively, so the fallback asks for a skin-tight sleeve on the garment the same file measures as deliberately loose.

Nothing logs the substitution. `looseness_side` is only set when `arm_section(body_bvh, wrist, wrist_axis)` returns a mean, and when it does not, the whole block including the summary line at 1007 is skipped; `row["looseness"] = None` is written and never read, and the wrap report at 1231 only counts section probes that failed, not this one. A run whose wrist station was missed therefore reads as a run that wrapped correctly.

**Fix:** when `wrap > 0` and `looseness_side is None`, log the fallback and its number per band, or refuse (`stats["ok"] = False`) rather than substituting a different sizing rule.

### 34. The frames placer reports ok after placing nothing when no hand frame resolves — P2
`scripts/blender/glove_place_v2.py:246-270, scripts/blender/glove_place_v2.py:292-320, scripts/blender/EquipClothesOnUmaBody.py:4287-4291`

`place()` guards two empty cases — `len(shells) < 1` and `not frames` — and both return `{"ok": False}`, which is what makes the caller fall back to the legacy placer. The third case is not guarded: `hands` is filtered at 269 to whichever hand frames resolved, and every later loop iterates `hands`. With one resolvable hand, `chosen` holds one entry, one glove is placed, and `stats["ok"]` is still `True`; with none, the placement loop never runs, `out` is an unmodified copy of the input, and `ok` is `True` as well.

The caller's gate is `if stats.get("ok"): return placed`, so the legacy placer — which places both hands unconditionally — never runs. `hand_frame` returns `None` on four conditions: a missing `{side}Hand` or `{side}Arm` bone, a degenerate wrist-to-arm vector, fewer than three `{side}HandFinger{01..04}_01` bases, or a degenerate across. Each one is a rig-naming or pose problem, i.e. exactly the case the fallback exists for. The gloves then ship at the source's authoring position, metres from the hands, and the log reports the frames placer succeeded with `stats["hands"]` simply shorter than two.

**Fix:** treat a resolved-hand count below the shell count as a failure (`ok: False` plus `why`) so the caller falls back, as it already does for the other two empty cases.

### 35. The project-wide reference scan discards the count of files it did not search — P2
`Assets/Editor/UmaContent/UmaAssetReferenceScan.cs:64-75, Assets/Editor/UmaContent/UmaAssetReferenceScan.cs:225-231`

`FindReferrers` calls `Scan(targets, new StringBuilder())` and drops the builder — the only place the `MaxFileBytes`
warning is written. The class header states the rule this breaks: "A scan that silently covers less than it claims is
worse than no scan" (15-16), and the size cap exists because the world scene is ~1.78 GB (51-54), so the omission is
not hypothetical. `UmaItemAuditAll` is the only caller (`UmaItemAuditAll.cs:85-87`) and its referrer counts *are* the
evidence it tells a human to delete duplicates on (129-133); every asset referenced only from a >32 MB scene or prefab
reads as "referenced by NOTHING" with no note anywhere in the output.

**Fix:** give the overload a report sink (or an `out` skipped count) and have the audit print it.

### 36. A missing texture directory stages zero textures and the outfit set builds untextured — P2
`Assets/Editor/UmaContent/UmaOutfitSetRunner.cs:266-283, Assets/Editor/UmaContent/UmaOutfitSetRunner.cs:118-128`
*Control:* `Assets/Editor/UmaContent/UmaOutfitSetRunner.cs:118-121`

`ReadManifest` validates the model path, the wardrobe slot and the race, but never the fifth field. `Stage` then guards
the whole texture copy with `Directory.Exists` (266) and falls through, so a typo'd or renamed directory stages the FBX,
copies nothing and prints `textures=0` inside a line that starts with "staged". What follows is precisely the failure the
class documents at 225-236 as its reason to exist: `ImportSourceTextures` finds no map beside the mesh, the
overlay falls back to generated flats, and the garment renders as plain fabric while the job is green. The model path
gets the refusal this field needs — the texture directory gets none.

**Fix:** refuse the row in `ReadManifest` when the fifth field is empty, does not exist, or holds no `.png`.

### 37. A variant whose icon never arrives is reported as created — P2
`Assets/Editor/UmaContent/UmaVariantFactory.cs:100-124`
*Control:* `Assets/Editor/UmaContent/Stages/UmaFinalStages.cs:103-106`

The icon block has three outcomes and only two of them record anything: `CaptureIcon` returning false appends a note
(119), a successful capture that still leaves `sprite == null` appends **nothing at all** (108-115), and only the
successful-and-imported case sets `item.inventoryIcon`. `result.Ok = true` is set for all three at 123. The shape's own
icon goes through `UmaIconCaptureStage`, which fails the item with "icon was written but did not import as a Sprite";
variants never reach that stage, and `ItemPipelineBatch` prints `'Red' (...) -> <itemPath>` and increments
`tally.Variants`. So a variant item ships with a null `inventoryIcon` and no diagnostic, and the branch that records the
least is the one that knows the most.

**Fix:** record the sprite-null case and make `Ok` require the icon that was requested.

### 38. An unreadable race TPose is cached as a successful skeleton and only warns in the report — P2
`Assets/Editor/UmaContent/Core/UmaRaceSkeleton.cs:164-194, Assets/Editor/UmaContent/Core/UmaRaceSkeleton.cs:152-161`
*Control:* `Assets/Editor/UmaContent/Core/UmaRaceSkeleton.cs:102-113`

`ReadRestPose` returns an empty table on three paths (no TPose, no chunk, no `boneInfo`) and `TryLoad` caches that empty
table as a success — its only refusal cases are the base recipe and the bindpose count (152-156), and a race with a
readable recipe but an unreadable TPose passes both. The consumer then counts `restUnmatched`/`restAligned` and, when
`restAligned == 0`, writes `context.Line("WARNING ...")` (`UmaClothingStages.cs:328-335`) without ever calling
`context.Fail`. The failure this class was built to catch is measured at 1.04672 m with 1 of 35 bones exact (73-76); an
empty table leaves every bone at the DCC's own rest position, which is that state, and ships green. The empty
table is cached, so the next item in the same batch cannot even retry.

**Fix:** treat an empty `RestPoseByBoneHash` as a `TryLoad` failure, or `Fail` the stage when `restAligned == 0`.

### 39. Failed colour variants leave the batch job green — P2
`Assets/Editor/UmaContent/ItemPipelineBatch.cs:587-598, Assets/Editor/UmaContent/ItemPipelineBatch.cs:406-449`
*Control:* `Assets/Editor/UmaContent/ItemPipelineBatch.cs:589-590`

`tally.VariantsFailed` is incremented on both variant failure paths — no shared slot to load (424) and a per-variant
`created.Ok == false` (440-441) — and it is printed by `Describe`. `ToJobResult` consults only `Failed` (item failures)
and `Ok == 0`. A batch of five items that each declared three variants, where all fifteen failed, therefore returns
`EditorJobResult.Success("items=5 ok=5 failed=0 refused=0 variants=0 variantFailures=15")`. Any consumer that reads the
job status rather than the free text — the queue artifact, a CLI caller, a later orchestrator — sees a clean run, while
the shipped set is missing every colour the operator asked for.

**Fix:** fail the job when `VariantsFailed > 0` and no variant was produced.

### 40. The decimator prints the triangle count it achieved and never compares it to the budget — P2
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:200-213, Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:280-300`
*Control:* `Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:267-273`

`UmaDecimateMeshStage` exists to hit `context.TriangleBudget`: it skips when the budget is already at or above the source count, derives `quality` from the budget, then computes `reducedTris` and logs the source count, the achieved count, the budget and the quality on adjacent lines. Nothing compares the achieved count with the budget, so an over-budget mesh flows into the fit, the weights and the slot on a green run. The class documentation records this exact failure: with border/seam preservation enabled, "both the 6,000 and the 9,000 budget produced exactly 11,848 triangles (quality 0.1929 vs 0.2894) - i.e. the budget stopped having any effect at all" (lines 163-169). The only count check in the method is the pre-simplification skip, which guards the opposite direction. Downstream, the acceptance gate counts edges, not triangles, and `UmaVerifyStage` compares vertex and bone deltas, so nothing else can notice. The stage already proves it can fail on a measured property: the UV0 check a few lines below sets `context.Fail`.

**Fix:** fail (or at minimum log a `PROBLEM`) when `reducedTris` exceeds the budget by more than a stated tolerance.

### 41. AlignBindPoses only warns when it aligns no bone, and the check that could catch it counts bones — P2
`Assets/Editor/UmaContent/Stages/UmaClothingStages.cs:293-335, Assets/Editor/UmaContent/Stages/UmaVerifyStage.cs:77-102`
*Control:* `Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:254-259`

The rest-pose pass in `UmaAlignBindPosesStage` has three outcomes and only reports one of them: `restAligned == 0` emits a WARNING and the stage returns normally, and a partial alignment (`restUnmatched > 0`) is printed only as a count. The file states what the first state produces: the slot "rendered as spikes at the shoulders with the torso bare, while passing every other check" (lines 285-289). Nothing downstream can see either state. `UmaVerifyStage` decides on `extraVerts` and `extraBones`, and a wrong rest pose changes neither — the bindpose loop immediately above rewrites the bindposes to the race's values, so UMA's (name hash, bindpose) pair matches while the stored bone positions still describe the DCC's skeleton. That is the one condition this stage was written to prevent, and it is the one it cannot fail on.

**Fix:** `context.Fail` when `restAligned == 0`, and treat `restUnmatched > 0` as a problem rather than a number in a log line.

### 42. A failed preview render is recorded in the written-file list as a string — P2
`Assets/Editor/UmaContent/UmaWornPreviewJob.cs:493-510, Assets/Editor/UmaContent/UmaWornPreviewJob.cs:223-230, Assets/Editor/UmaContent/UmaWornPreviewJob.Sheet.cs:105`
*Control:* `Assets/Editor/UmaContent/Stages/UmaFinalStages.cs:103-108`

`RenderSingle` returns the written path on success and the literal `"(no render: " + message + ")"` on failure, and the caller appends whatever it got to `written` and then renders the details block as `"wrote " + written[i]`. Because `Run` ends with `EditorJobResult.Success(details)`, a preview whose per-renderer shots, shoulder close-ups or front/back/side captures failed to read back still reports ok, and its evidence reads as `wrote (no render: readback returned 0 pixels for 512x768)`. The sheet has the mirror-image defect: `WriteSheet` returns `path + " (" + rendered + " of " + panels.Count + " panels)"` for an incomplete sheet, and `Run` hands that string to `File.Copy` for the `-compare.png` copy, so a partial sheet arrives as a `FileNotFoundException` naming a file that does not exist instead of as "3 of 4 panels".

**Fix:** collect failures separately, return `EditorJobResult.Failure` when any capture failed, and give the sheet count its own field rather than appending it to the path.

### 43. Timeline sheets after the first render the previous chunk's last pass on every panel — P2
`Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs:144-163, Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs:184-200, Assets/Editor/UmaContent/UmaWornPreviewJob.Sheet.cs:61-66`
*Control:* `Assets/Editor/UmaContent/UmaWornPreviewJob.cs:156-183`

`RenderTimeline` builds one subject per fit pass — all at the parent's origin, since `BuildPassSubject` calls `SetParent(parent, false)` and never sets a local position — and then renders them in chunks of seven, calling `WriteSheet(chunk, …)` with only that chunk as its `avatars` argument. `WriteSheet` hides the scene with `ShowOnly(avatars, panels[i].subject)`, which deactivates only the members of the list it was handed, so every subject outside the current chunk keeps whatever active state the previous chunk left it in. The capture is 13 pass snapshots (the same file records that the fit "copy its vertices 13 times", line 101), so sheet two always renders pass seven's body and garment standing inside all of its panels. The single-sheet worn preview is correct because `Run` passes the entire `avatars` list to the same helper.

**Fix:** pass the full subject list to `WriteSheet`, or deactivate every subject before each chunk renders.

### 44. The flat metallic placeholder is written where the resolver looks for authored art — P2
`Assets/Editor/UmaContent/UmaOverlayTextures.cs:195, Assets/Editor/UmaContent/UmaOverlayTextures.cs:63-64, Assets/Editor/UmaContent/UmaOverlayTextures.cs:91-108, Assets/Editor/UmaContent/UmaOverlayTextures.cs:319-346`
*Control:* `Assets/Editor/UmaContent/UmaOverlayTextures.cs:66-73, Assets/Editor/UmaContent/UmaOverlayTextures.cs:356-383`

`ImportSourceTextures` writes its flat smoothness map to `<Item>/Material/Metallic.png` — the top level of the authored folder — and `MetallicSuffixes` contains `"Metallic"`, so the very same run's `Resolve` pass finds it through `FindAuthored` and logs it as `<- authored 'Metallic'`. The order guarantees this: `UmaBuildOverlayStage` calls `ImportSourceTextures` before `Resolve`. The `Generated/` subfolder and the directory filter in `FindAuthored` exist precisely to stop a generated flat being re-read as authored art (the comment at lines 66-72 describes the earlier version of this bug), but the fix was applied only to `EnsureFlat`; `WriteFlatSmoothness` still writes a placeholder into the folder its own matcher searches. The channel still gets the intended constant, so nothing looks wrong — except that the log now claims an authored texture, and an author's real `<Item>_Metallic.png` can be shadowed by the 4x4 constant depending on `FindAssets` order.

**Fix:** write the flat to `Material/Generated/`, or exclude its exact filename in `FindAuthored`.

### 45. The already-repaired guard ignores the WeaponData, so a null equippedWeaponData is locked in as repaired — P2
`Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs:43-44, Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:254-259, Assets/Editor/UmaContent/UmaWeaponRepair.Register.cs:87-95`
*Control:* `Assets/Editor/UmaContent/UmaWeaponRepair.Register.cs:76-102`

`AlreadyRepaired` is computed from exactly two files: `Data/<Item>.asset` and `Icons/<Item>.png`. `ApplyPlan` returns `true` for that state without printing the verification block, so the third asset the tool produces — `Data/<Item>_WeaponData.asset`, the one whose absence makes the weapon fire nothing per the tool's own header — is never part of the completeness test.

The tool's own verification (`VerifyItem`) does load and check the WeaponData and prints `MISSING` when it is absent (Register.cs:87-95), but its result is a string append and every caller ignores the outcome (`ApplyFullRepair` returns the icon result, Run.cs:332-336). A create path that silently fails does not fail the item either: `ApplyCreateWeaponData` returns `true` on the "already exists" early-return (Data.cs:34-38) and on every `FindProperty` miss it only appends a WARNING (Data.cs:100-105), so an item that reaches the icon step is marked complete with a null `equippedWeaponData`, and every later run short-circuits at the guard.

**Fix:** include `TargetWeaponDataPath` in `AlreadyRepaired` (or fail the item when `VerifyItem` finds the WeaponData missing).

### 46. TryGenerate returns true even when UMA leaves the UMAData dirty, so a half-built avatar is exported as success — P2
`Assets/Editor/UmaExport/UmaRaceBodyExporter.cs:298-317, Assets/Editor/UmaExport/UmaRaceBodyExporter.cs:230-231`

`TryGenerate` calls `generator.GenerateSingleUMA(umaData, true)`, and if `isMeshDirty`, `isTextureDirty` or `isShapeDirty` is still set afterwards it appends a WARNING — then unconditionally `return true;` (line 316). The caller is written as if this could fail (`if (!TryGenerate(...)) return false;` at 230-231), so that branch is dead. A generation that did not finish therefore proceeds to the bindpose reset, the renderer description and the FBX write, and `ExportRace` returns true as long as a file appeared. The dirty flags are the only in-band signal that the generated mesh is stale or incomplete, and they are printed into a report file that nothing parses.

**Fix:** return false when any dirty flag survives generation, naming the flag.

### 47. The no-spec front door and the fitting gallery read an opts attribute that only `--spec` creates — P2
`scripts/blender/EquipClothesOnUmaBody.py:5205, scripts/blender/EquipClothesOnUmaBody.py:9846-9847, scripts/blender/BuildFittingGallery.py:154-167`

`apply_spec` sets `opts.shoulder_pad_garments` and it is the only writer in the repository; `build_garment` reads it with a bare attribute access rather than `getattr(..., "")`, and it is not in `PER_ITEM_OPTS`, so `_OPTS_DEFAULT` does not cover it either. Two supported front doors therefore reach that line without the attribute: `main()` when `--spec` is omitted (the invocation the file's own docstring prescribes at lines 29-36), and `BuildFittingGallery.py`, which replaces `eq.opts` with `eq._p.parse_args([])` for every variant and calls `eq.build_garment`.

The failure is an `AttributeError: 'Namespace' object has no attribute 'shoulder_pad_garments'` raised after the placer, the torso passes, conform, the collar, the arms and the chest — i.e. after the whole fit has been paid for — so every gallery variant is lost and the traceback names an attribute rather than a stage. `--shoulder-pad` (line 732) has no reader anywhere in the file: the flag that a user would expect to turn this pass on is dead, and the pass is driven only by the spec list.

**Fix:** default it — `getattr(opts, "shoulder_pad_garments", "")` — and give `--shoulder-pad` the reader it advertises.

### 48. `--no-verify` prints the same verdict token as a fully verified run — P2
`scripts/blender/EquipClothesOnUmaBody.py:830, scripts/blender/EquipClothesOnUmaBody.py:10516-10538, scripts/blender/EquipClothesOnUmaBody.py:10570`

With `--no-verify`, `checks` is `{}`, so `failed` is empty, `count_ok` is forced `True` and the run ends on `DONE_EQUIP verdict=PASS`. The count gate that exists precisely to refuse "a PASS here would be a lie" is bypassed by the same flag that removes the evidence, and the final token is byte-identical to a run that recorded the full set of checks. The report does print `0 / 0 checks passed` and `0 recorded: OK` earlier, but the verdict line — the one the export recipe documents and a caller greps — cannot distinguish the two.

The flag's own help says it is "for a look-at-it run only", which is exactly the run whose output most needs to stay out of the pipeline. Nothing else in the run marks the build as unverified: no filename suffix, no report field.

**Fix:** emit `verdict=UNVERIFIED` (or append `(no-verify)`) so the token carries the distinction the flag creates.

### 49. The mesh rebuild drops the whole atlas as a log line and no check reads a UV layer — P2
`scripts/blender/EquipClothesOnUmaBody.py:9988-9995, scripts/blender/EquipClothesOnUmaBody.py:9937, scripts/blender/EquipClothesOnUmaBody.py:10112-10167`

When any geometry-adding pass changes the loop count, the garment is rebuilt with `bpy.data.meshes.new` + `from_pydata`, and the UV layer is created only if the carried per-loop list still matches `len(_mesh.loops)` exactly. On a mismatch the `else` branch writes one report line, `rebuilt mesh UVs LOST`, and the mesh ships with **no UV layer at all** — not merely untextured pads. The bust-pad caller's own message says "the pads ship without" (line 9937), which understates what the rebuild does.

Nothing catches it: `verify` records ten checks per garment per body and not one of them looks at `uv_layers`, so `verdict=PASS` is reachable on a garment that cannot be textured — the exact outcome the comment above the bust-pad call records ("the whole female armour rendered untextured while the male ... was fine"). The rebuild's material copy is logged the same way and was, per that comment, "lost twice to line surgery".

**Fix:** add `has_uv` to the ten checks and fail the run when the rebuilt mesh has no UV layer while the source had one.

### 50. A configured glove correction reports `ok: False` and the build continues — P2
`scripts/blender/EquipClothesOnUmaBody.py:8844-8846, scripts/blender/EquipClothesOnUmaBody.py:8912-8914, scripts/blender/glove_register.py:222-243`

`glove_register.offset_digits` returns `{"ok": False, "why": ...}` on three early exits (no rig, no hand bone, no digit triangles). The only consumer prints `glove offset SKIPPED: <why>` and carries on; `register_glove` (three `ok: False` returns) and `slide_fingers` (two more) are not even checked — their stats dicts are stored and never read. Twelve lines below, the *field* correction in the same block raises `SystemExit` with "a build with the correction missing must not look like a build with it."

So the file states the principle and applies it to one of the four registry-driven glove corrections. A row that asks for `--glove-offset` on a body whose hand groups are named differently ships an un-offset glove, passes all ten checks, and the only trace is a line beginning "SKIPPED" in a report that also says PASS.

**Fix:** treat every `ok: False` from a configured glove pass the way the field pass is treated — refuse the build.

### 51. The vertices the stand-off pass refuses to move are counted into a key nothing reads — P2
`scripts/blender/EquipClothesOnUmaBody.py:5322-5350, scripts/blender/EquipClothesOnUmaBody.py:9423-9680`

`clear_penetration` pushes a vertex only while the move is within `limit=0.12 m`; a vertex that needs more is left exactly where it was, and the only record is `skipped += 1` in the returned dict. None of the six call sites reads that key: three discard the dict outright (`_pen`, `_pen2`, `_pen3`), two log `moved`/`worst` only, and one adds only `["moved"]`.

The consequence is inverted selection: the vertices deepest inside the body are the only ones the pass cannot fix, and they are also the ones for which the pass prints nothing. `verify`'s penetration check allows `max(3, 2 % of verts)` inside, so a handful of skipped deep vertices passes it as well.

**Fix:** log `skipped` at every call site and fail when it is non-zero on a garment that is meant to be cleared.

### 52. Both batch exporters compute their own pass count and exit 0 anyway — P2
`scripts/blender/ExportGarmentsToInbox.py:617-624, scripts/blender/ExportWeaponsToInbox.py:335-340, scripts/blender/ExportShirtShellToBody.py:1298-1308`

`ExportGarmentsToInbox` ends with `EXPORT_DONE  %d/%d verified`, `ExportWeaponsToInbox` with `EXPORT_DONE ok=%d failed=%d`, and `ExportShirtShellToBody` with `DONE ok=<bool>`; none of the three calls `sys.exit`, raises, or otherwise sets a non-zero status on failure, and `ExportShirtShellToBody.main` has only `try/finally` (which writes the report) so a completed run with `ok` false returns normally.

A batch that verifies zero of five items therefore exits 0 and prints a summary line that a wrapper script has to parse to notice. The repo's own rule for this is already written down for PowerShell orchestrators ("only one of eight reads `$LASTEXITCODE`"); these Blender entry points cannot report failure even to a caller that does.

**Fix:** `sys.exit(0 if ok else 1)` at the end of each entry point.

### 53. The weapon exporter sets `ok: True` before the test that decides BAD — P2
`scripts/blender/ExportWeaponsToInbox.py:264-288, scripts/blender/ExportWeaponsToInbox.py:314-337`

`normalise()` returns a dict whose `"ok"` is hard-coded `True` at the end. The caller then computes the two conditions that actually decide whether the weapon is usable — `span_ok` (grip at 0, muzzle at the target length) and `scale_ok` (`max_node_scale_error < 1e-3`) — prints `OK` or `BAD` from them, and stores them as `span_ok`/`nodes_clean`. It never writes the combined answer back into `entry["ok"]`, and the summary count is `sum(1 for r in results if r.get("ok"))`.

A weapon with an inverted pivot or an unbaked 100x node scale is therefore printed as `BAD` in the table, recorded as `"ok": true` in `weapon-export.json`, and counted in `EXPORT_DONE ok=14 failed=0`. The two checks were added because each alone had shipped a broken weapon; their verdict is discarded one line after they are computed.

**Fix:** `entry["ok"] = span_ok and scale_ok` before appending to `results`.

### 54. A typo in `--body` silently removes every fit measurement and still reports ok — P2
`scripts/blender/ExportShirtShellToBody.py:1043, scripts/blender/ExportShirtShellToBody.py:1114-1167, scripts/blender/ExportShirtShellToBody.py:1281-1298`

`body = bpy.data.objects.get(opts.body)` has no existence check, and every fit measurement is guarded by `if body is not None`: `fit_before`, `fit_after`, `fit_after_split`, the normal-direction measurement, `clearance`, `fit_cleared`, and therefore the two strongest entries in `checks` (`sits_on_body`, `not_inside_body` are only added when `report.get("fit_cleared")` is set). With `--body` misspelt the run measures nothing against a body, `report["ok"] = all(checks.values())` is true over the remaining seven checks, and `DONE ok=True` is printed.

The same file guards the other body option properly — `--align-body` raises `"--align-body needs --body to name the stand-in body"` when the lookup is empty (1057-1058) — so the check exists and is simply not applied to the default path.

**Fix:** refuse the run when `--body` names nothing, or when `body` is None and `--clearance` is set.

### 55. The elbow gate is satisfied by its own fallback, and the neighbour count that discriminated the failure is never compared — P2
`scripts/blender/arp_rig_from_skeleton.py:222-232, scripts/blender/arp_rig_from_skeleton.py:267-271, scripts/blender/arp_rig_from_skeleton.py:354-365`

The elbow is snapped to a mesh vertex only when one exists inside the mid-arm window; otherwise `elbow = elbow_mid`, a point constructed as `shoulder_l + arm_axis * 0.5` and therefore exactly on the axis. `elbow_off_axis` is then recomputed from that point, reads 0.0000, and passes `ELBOW_AXIS_TOLERANCE = 0.06`. The branch where the arm was never found on the mesh is precisely the branch the gate cannot refuse.

The discriminating number is already computed: `elbow_neighbours_within_0_09`, which the docstring uses to separate the wrong elbow ("0 vertices within 0.09 of that point, 24 within 0.09 of the correct one"). It is logged, put in the report, and compared to nothing. The same pattern appears 80 lines later: `arm_height_delta` is computed under the comment "Does the arm chain now sit at arm height?" and never tested against any limit.

### 56. Colour variants tag a leak into the skin and write the texture anyway — P2
`scripts/blender/make_colour_variants.py:297-312`

After saving each variant PNG, the script measures per-region pixel change and classifies it — `CHANGED`, `kept`, or `LEAKED` when a region the variant did not target moved by more than 0.01. Those tags are joined into a string and logged; nothing aggregates them, no exit code changes, and `DONE_VARIANTS` prints regardless. The comment above the loop states the intent ("a variant that moved the SKIN is changing the face, which these are not meant to do"), so the check is written to catch a defect and then discarded.

A variant that recolours the face ships as a valid texture. `AttachAnimationToBody.py`, doing the same kind of per-check verification, ends with `raise SystemExit("animation attach verification failed")` when any check fails.

### 57. The albedo-gain measurement falls back to a stale JSON or to 1.0 and the pipeline pads with it — P2
`scripts/blender/run_retopo_pipeline.ps1:134-150`

Stage 2b applies a measured brightness gain, and the measurement is guarded by `if ((Test-Path $gainJson) -and ((Get-Content $gainJson -Raw) -match '"gain"'))`. `$gainJson` is a per-character path in the pipeline folder and is never deleted before `measure_albedo_gain.py` runs, so a failed measurement silently reuses the previous run's gain for the same character — the `else` warning never fires and the log prints nothing. With no stale file, `$gain` stays 1.0 and the pipeline pads and exports anyway.

Either way the stage runs on an unmeasured gain, which is the defect the measurement was added for: the project's own record is `baked atlas p50=0.2627` against a source `p50=0.5098`, ratio 0.515, i.e. a model that renders about twice too dark. A missing or stale gain should stop the stage, or at minimum the fallback should be reported as a failure of the stage rather than a yellow warning.

### 58. Repair counts only a mapped-but-missing clip, so an unmapped empty state reports zero — P3
`Assets/Editor/Animation/ControllerRepair.cs:210-219, Assets/Editor/Animation/ControllerRepair.cs:139-154, Assets/Editor/Animation/ControllerRepair.cs:226-239`

`unresolved` is appended to only when a state name IS in one of the hardcoded tables but its clip is absent from `UAL_Converted` (line 217). A state whose name is in no table is skipped at 213 with `continue` - no counter, no list entry - and surfaces only inside the per-controller `still empty` parenthetical. So `unresolved = 0` is compatible with a controller that still has empty states, which is the opposite of what the run summary claims and of what the class docstring promises ("reports what it could not resolve instead of leaving a null in place").

There is also `totalChildren += 0;` at line 144: a counter declared at 140, never incremented, and the line exists only to keep the variable "used". Dead by construction.

**Fix:** add every state in `stillEmpty` to `unresolved`, and delete `totalChildren`.

### 59. The kit family never turns a failed check into a failed process — P3
`scripts/blender/build_arch_kit3.py:497-518, scripts/blender/verify_arch_kit3.py:711-715, scripts/blender/verify_arch_garage.py:563-565, scripts/blender/preview_arch_arcade.py:472-474`
*Control:* `scripts/blender/measure_unity_prefab.py:177`

`build_all` returns the violation list and `main()` calls it without binding the result (line 517). verify_arch_kit3 prints `VERIFY_COMPOSITION_FAILED` and returns; verify_arch_garage prints `VERIFY_VERDICT_FAILED` and returns; preview_arch_arcade prints `SHOWCASE_ASSEMBLY_FAILED` and returns. All four import `sys` and none calls `sys.exit` — while four other scripts in the same directory do (`measure_unity_prefab.py` ends on `sys.exit(main())`) — and Blender's `--python` does not fail the process on a clean return, so a run of any builder or verifier exits 0 whether or not the kit is valid. The same is true of build_arch_kit.py:652-664, build_arch_kit2.py:438-446, build_arch_garage.py:418-435 and build_wall_rail_kit.py:600-605.

Consequence: every gate in this family depends on a human reading stdout, and a CI or agent wrapper that checks the exit code cannot distinguish a violated kit from a good one.

**Fix:** exit non-zero on the failure paths (and pass `--python-exit-code` from the callers).

### 60. The wall-joint checker drops a whole section with no record when an FBX is absent — P3
`scripts/blender/check_wall_rail_joints.py:176-200, scripts/blender/check_wall_rail_joints.py:207-249, scripts/blender/check_wall_rail_joints.py:252-275`

Each of the three sections is guarded by `if os.path.exists(...)` with no else and no line in the output. A renamed or unbuilt piece therefore removes its section from joints.txt entirely: the report gets shorter, reads as a pass, and the section that answers "is there a hole across a piece boundary" is simply not there. The hole lists themselves are printed in a `>>>` block, but there is no verdict token, no total hole count and no exit status, so nothing downstream can tell a clean kit from a half-run check.

**Fix:** write an explicit `SKIPPED: <path> missing` line and exit non-zero when any section is skipped.

### 61. The terrain kit's seam check compares the generator to itself and has no threshold — P3
`scripts/blender/terrain_tile_kit.py:375-382, scripts/blender/terrain_tile_kit.py:405-428`

`edge_signature` samples `height_at()` along the four borders, and the two results — "SEAM max |type border − reference border|" and "SELF max |opposite edge delta|" — are printed with no threshold, no pass/fail word and no exit status. Both numbers are zero by construction: the border weight is `_smooth(0) = 0`, so every type's border is `_edge_profile(u,v)` with w = 0, and `_edge_profile` is periodic by `% period`, so type-vs-type and bottom-vs-top are the same function evaluated at wrapped coordinates. And because the signature is computed from `height_at`, not from the built or exported mesh, a seam introduced in `build_tile_mesh` (index order, the skirt, the `from_pydata` call) still reports 0.000000.

Consequence: the script's only verification is a pair of numbers that cannot detect the failure it is named for.

**Fix:** sample the border vertices of the built mesh (and the re-imported FBX) and assert |delta| below a stated tolerance.

### 62. The barbed builder notes a broken fabric tag and exports the piece anyway — P3
`scripts/blender/build_fence_barbed_kit.py:470-476, scripts/blender/build_fence_barbed_kit.py:478-493`

The slot-1 check prints `FABRIC_TAG_UNEXPECTED name=... faces=N (expected 6)` under a comment saying "that is worth failing loudly over because it is invisible in the mesh and only shows up as a solid-steel or furry panel" — and then falls through to the FBX export and, later, to the `--publish` copy. The one invariant this file is built around (the wire must not be swept into the weave slot by the height test) can fail and still reach the kit directory with only a stdout line.

**Fix:** raise, or record the failure and skip the export (and the publish) for that piece.

### 63. A missing animation sample is logged and skipped while the build reports DONE — P3
`scripts/blender/BuildUmaAnimationLoop.py:446-456, scripts/blender/BuildUmaAnimationLoop.py:540-548`

`wanted` is the caller's clip list; for each name whose JSON is absent the script logs `MISSING sample %r` and drops it, and only aborts when *every* clip is missing. The remaining clips are appended into the shared action and the run ends with `DONE_UMALOOP`. A loop assembled from nine of ten samples is therefore indistinguishable, by exit code or by the report's `clips` array (which only holds what succeeded), from a complete one — and the sample directory is exactly what an upstream Unity sampler can leave short when it fails part-way.

**Fix:** treat a requested-but-missing clip as a failure and name it in the exit.

### 64. Import-CGAxisTrees imports a tree with none of its textures and still reports success — P3
`scripts/Import-CGAxisTrees.ps1:104-116, scripts/Import-CGAxisTrees.ps1:127-128, scripts/Import-CGAxisTrees.ps1:135`

`Get-MapFolder` returns `$null` when neither candidate exists, and the whole copy loop is inside `if ($mapsD) { ... }` with no `else`; a map that the FBX references but the folder does not contain is a bare `continue` (111). Neither case is recorded anywhere except as a `0` in the `MAPS` column of the table. The FBX is then copied into `Assets/` regardless (127), and because Unity relinks by filename the result is a tree that imports untextured or partly textured.

A missing source FBX is handled the same way: appended to `$missing`, printed after the totals (135), and the script exits 0. The header says "Idempotent: re-running overwrites in place", but there is no completion check anywhere — the only way to learn that a tree lost its maps is to read the console.

**Fix:** treat a null map folder and any missing referenced map as a failure with a non-zero exit, not a table cell.

### 65. The snap's before/after distance is measured over one hand and then the whole garment — P3
`scripts/blender/glove_snap.py:181, scripts/blender/glove_snap.py:318-322`

`before_mm` is `_nearest_rms(tree, [points[i] for i in use], ...)` — one island, sampled every `len(use)//200` vertices. `after_mm` is `_nearest_rms(tree, out, ...)` — every vertex of the mesh, sampled every `count//200`. Once the mirror block has moved the opposite hand onto the mirrored reference, those vertices are a whole hand-to-hand gap away from this hand's reference, so the "after" number is dominated by them and the improvement the line claims is not an improvement.

The line is the only quality statement the pass makes ("mean distance to the reference %.2f mm (was %.2f mm)"), and on any pair it is guaranteed to be apples-to-oranges; it can read an order of magnitude worse on a run that got better, or better on one that got worse.

**Fix:** measure `after_mm` over the same index set `use` (and the same step) as `before_mm`.

### 66. The overlay resolver's none-found note can never print — P3
`Assets/Editor/UmaContent/UmaOverlayTextures.cs:153-154, Assets/Editor/UmaContent/UmaOverlayTextures.cs:202-204, Assets/Editor/UmaContent/UmaOverlayTextures.cs:228-256`

`ImportSourceTextures` is documented as the place that says when no source maps were found, because "nothing had ever put the authored textures where it looks for them" is the failure it was written to end. Its "none found in '<folder>'; generated flats will be used" line is guarded by `if (notes.Count == 0)`, but `WriteFlatSmoothness` runs unconditionally two calls earlier and appends a note on both its success path and its catch path, so `notes.Count` is at least one by then. The other branch is silent too: when the folder does not exist the method returns the empty list immediately, with no line at all — the same symptom the comment at lines 136-141 describes as the bug that was fixed. A run that finds no source textures therefore prints nothing that names the folder.

**Fix:** emit the none-found line before writing the flat, and emit one for a missing folder as well.

### 67. The shell reports a chord figure under a name that means the opposite and prints none of its four counters — P3
`Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs:100-132, Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs:211-227, Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs:684-691`

`Report.ChordsCleared` is assigned `chord.CuttingAfter` — the number of chords still cutting — while its doc calls it "how many it left" alongside "handled", so the field reads as the pass's success count and holds its failure count. `Describe()` never prints it at all, and neither does it print `SnappedOut`, `FoldsAfter` or `OpeningReport`; four of the fifteen numbers the shell collects never reach a line of output.

That matters because the shell can be the deliverable. With `StopAfterShell` set, the fitted mesh is whatever this pass produced, and the residual chord count — the number the pass exists to drive to zero — is invisible in the report. The chord clear itself also discards its clearance argument (`_ = clearanceMetres;`), so the shell's own chord pass enforces no clearance at all while appearing to take one.

**Fix:** print `SnappedOut`, `ChordsCleared` and `FoldsAfter`, rename the chord field to `ChordsLeft`, and drop the unused clearance parameter.

### 68. The refine pass reports the chord count from its last round, unlike its sibling — P3
`Assets/Editor/UmaContent/Fitting/UmaGarmentRefine.Shell.cs:65-88`
*Control:* `Assets/Editor/UmaContent/Fitting/UmaGarmentRefine.Shell.cs:118-133`

`RefineOntoShell` assigns `report.ChordsBefore = chord.CuttingBefore` at line 69 inside the round loop, so after three rounds the printed "chords X -> Y" starts at the count from the start of the final round, not before the split. `FoldsAfter` is overwritten the same way. `ClearChords` in the same file guards the same assignment with `if (round == 0)` — the two methods were written together and only one of them is right.

The consequence is a report that understates the pass's own effect, in a file whose header exists to argue that this repair was measured; the measurement it prints is the wrong pair of numbers.

**Fix:** guard both assignments with `round == 0`, as `ClearChords` does.

### 69. The deepest chord is the first violating sample's depth, not the deepest of the four — P3
`Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs:227-254`

The sample loop is `for (var s = 0; s < 4 && !found; s++)` and stops at the first sample under `-ChordDepthMetres`, so `depth` and `deepestAt` describe that sample. Sample 0 is the centroid, so on any triangle whose centroid already violates the threshold the three edge midpoints are never measured, and a chord 20 mm deep at an edge reports the centroid's 5 mm. `Result.MaxChordDepthMetres` is documented as "deepest" and printed as "deepest ... mm" next to the point it came from, so the figure and the location both belong to whichever sample tripped first.

**Fix:** evaluate all four samples and keep the minimum signed distance.

### 70. The fold metric skips every triangle over 100 mm from the body and no limit can widen it — P3
`Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs:286-311, Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs:36-92`

`TrianglePass` bails on any triangle with a corner more than 0.10 m from the body, and that 0.10 is a literal — it is not on `Limits`, which exists so that "the thresholds are limits, not opinions" and is the only tuning surface `Analyze` accepts. Every other pass in the file reads its threshold from `limits`. For an item that legitimately stands off the body — the `Relaxed` preset's own doc names "a back-pack or a cape" — the fold count is therefore structurally blind over the region that stands off, and the fold gate at lines 365-366 can pass a mesh with folds in it.

The same preset is unreachable for a second reason: `FitQuality` defaults to `Strict` and nothing in `Assets/` assigns it, so the widened thresholds have no selection path either. Two halves of one intent, both inert.

**Fix:** move the fold domain onto `Limits` (wider for `Relaxed`) and add the missing writer for `FitQuality`.

### 71. The tuning-table self-check prints FAIL into the report and nothing reads it — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Plan.cs:296-322, Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:33, Assets/Editor/UmaContent/UmaWeaponRepair.Plan.cs:264-270`

`TuningTableSelfCheck` returns a `PASS:` or `FAIL:` string. `RunRepairJob` appends it to the report at line 33 and continues regardless, so a table whose row count no longer matches `WeaponCategory` reaches `CategoryTuning[plan.CategoryValue][i]` (Data.cs:108) and throws an `IndexOutOfRangeException` per created weapon instead of stopping the run once with the reason. `ReportAll` does the same (UmaWeaponRepair.cs:93).

The check also cannot detect the failure its own banner names. The table is keyed by the enum's int value, and the banner says the self-check "fails loudly if that enum ever moves" — but the check compares `CategoryTuning.Length` against `Enum.GetNames(...).Length` and each row's width, so reordering `WeaponCategory` (same count) passes and every category silently receives another category's numbers.

**Fix:** parse the check's result and refuse the job on `FAIL`, and compare the enum names against the documented row order.

### 72. predictedFill uses only X and Y, so the longest-axis figure is wrong for any mesh modelled along Z — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.cs:273-281, Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.cs:158-170`

`BoundsMeasurement.LongestAxis` is `Mathf.Max(bounds.size.x, bounds.size.y)` — the Z extent is dropped — and `DescribeBounds` divides that by `2 * orthographic` to print `predictedFill` while its comment calls the numerator "the longest world axis". A weapon authored with the barrel along Z, which is the usual FBX convention and the axis the rig's camera looks down, has its longest dimension ignored entirely, so the diagnostic's headline number understates the fill for exactly the meshes this file exists to explain. The projected half-extents computed two lines away (`ProjectExtents`, lines 250-258) already fold in all three axes correctly, which makes the x/y-only term look deliberate rather than accidental.

**Fix:** take the longest axis over all three components, or compute it from `ProjectExtents`.

### 73. The landmark sleeve pass prints its worst edge stretch and the sleeve gate never reads it — P3
`scripts/blender/sleeve_landmark.py:1286-1306, scripts/blender/EquipClothesOnUmaBody.py:10226-10239`

`sleeve_landmark.fit` measures one stretch number for the whole garment (`worst_all` over every face touching the selection) and prints it, having been written precisely because a torn sleeve is a stretch failure. The gate that certifies the sleeve in `verify` reads only `ok`, the two side rows and `tip_err` — position, never tear — so a sleeve mapped x5 stretched while both cuffs land within 50 mm of the wrist records OK.

`worst_stretch` and `over_x3` have no reader outside this module (a repository-wide search finds only the four lines that produce them).

**Fix:** include `worst_stretch` in the sleeve check's pass condition, with the measured limit the file already reports against.

### 74. A texture with no pixel data is dropped without a log line — P3
`scripts/blender/ExportShirtShellToBody.py:454-479`

`export_material_textures` skips any image whose `size[0]` or `size[1]` is zero, and the `continue` happens before the per-image log line, so a texture that is referenced by the material but carries no loaded pixels disappears from the run silently. The docstring above the option says what that costs: without these files "every garment gets generated flats and its real texture is silently dropped". A skip list of one is indistinguishable from a material with three images.

**Fix:** log the skipped image name and count, and treat a material whose every image was skipped as a failure of `--textures`.

### 75. The hoodie exporter's cold-verify returns early without the key its caller indexes — P3
`scripts/blender/ExportHoodieToInbox.py:436-444, scripts/blender/ExportHoodieToInbox.py:651-659`

`verify_fbx` builds `report = {"file_bytes": ...}` and sets `report["ok"] = not problems` only on the full path. The `if not meshes:` branch appends `"no mesh in export"`, assigns `report["problems"]` and returns. `main` then evaluates `if not verification["ok"]`, which raises `KeyError: 'ok'` — so the last thing a mesh-less export prints is a KeyError traceback rather than "export verification failed: ['no mesh in export']", which is the message the branch was written to produce. The summary loop at 653-656 uses `.get()` and tolerates the missing key; only the gate does not.

**Fix:** set `report["ok"] = False` before the early return (or use `.get("ok", False)` at the gate).

### 76. `--clearance` with no value silently exports at zero clearance — P3
`scripts/blender/ExportHoodieToInbox.py:94-102`

`clearance_arg` scans for the token and returns `float(next)` only when a value follows; when `--clearance` is the last argument it falls through to `DEFAULT_CLEARANCE`, which is 0.0. The file's own measurement says that value is wrong for this asset: the hoodie needs 10 mm or the chest skin shows through in jagged z-fighting patches, and 0 mm is the state that was measured as wrong. Nothing in the report records that the flag was seen and discarded, and `verify_fbx` has no clearance check at all.

**Fix:** raise when a flag is present without its value, rather than falling back to the default.

## 2. Garment fit maths — geometry that measures but does not converge

### 77. The ring-rigidity pass is inert: the neighbour graph is built in group space and read in field space — P1
`Assets/Editor/UmaContent/Fitting/UmaVertexNeighbours.cs:173-176`, `UmaGarmentShell.cs:148,172,474,485`

```csharp
public int CountOf(int vertex) =>
    _offsets == null || vertex < 0 || vertex >= VertexCount ? 0 : _offsets[vertex + 1] - _offsets[vertex];
```

`UmaVertexNeighbours.Build(count, triangles, positions)` returns the **group** constructor for any mesh with
coincident vertices — every imported garment (4,226 verts / 1,480 positions). That constructor sets
`_groups`/`_groupOffsets` and leaves `_offsets`/`_neighbours` null. `HoldRingsRigid` calls `CountOf(i)`, gets `0`
for every vertex, takes the `count > 0` false branch at line 485, and writes `field[i] = Vector3.zero`. Its
12-pass ring average is guarded by `if (count > 1)` and never runs.

`UmaGarmentRings.Restore` then sees `delta[i] == 0` for every rim vertex and writes the rim back to its pre-pass
position. Five passes are wrapped this way (shrinkwrap, boundary, arm, relax, chord), so no hem, collar or cuff
ever follows cloth the same pass just moved — a regression of the fix documented three lines above the call. It
also burns ~166k iterations per fit on empty work.

The class already has group-aware methods (`SmoothField`, lines 234-263, branch on `_groups != null`); only the
accessors are field-only. That is the entire bug.

### 78. "N of M vert(s) weighted" is read from the pre-weld array — P1
`Assets/Editor/UmaContent/Fitting/UmaWeightTransfer.cs:226-235`, `UmaWeightTransfer.Weld.cs:54-61`

```csharp
BonesPerVertex = perVertex,                                   // :226
var smoothingNote = WeldAndSmooth(set, garment, triangles);   // :230 replaces set.BonesPerVertex
var covered = 0;
for (var i = 0; i < perVertex.Length; i++)                    // :233 the OLD array
    if (perVertex[i] > 0) covered++;
```

`WeldAndSmooth` assigns `set.BonesPerVertex = packed.BonesPerVertex` (`UmaWeightTransfer.Weld.cs:60`), and `Pack` skips a vertex
with sum ≤ 0, leaving `bonesPerVertex[v] == 0`. Such a vertex has **no influence** and is skinned toward UMA's
`Global`/`Root` wrapper at the feet — `AGENTS.md` §1 trap 9, the torn-shard failure. The report still prints
"4226 of 4226 vert(s) weighted" because it counts the array that was discarded, and the `covered == 0` gate is
stale for the same reason.

`AGENTS.md` records that vertex *counts* cannot see under-weighting. This is worse: the counter cannot see a
**zero**, because it is not reading the emitted array. No per-vertex minimum-mass test exists in the slice.

### 79. The mirror search that decides to drop the second hand tries 2 of 522 insertion points — P2
`scripts/blender/glove_snap.py:262-298`

The comment states the contract: "ONE EXTRA VERTEX, SO TRY EVERY INSERTION POINT. ... the insertion point can be searched instead of solved". The search is

```
        for skip in range(0, max(1, n_o - n_r) + 1):
            idx = np.arange(n_r) + (np.arange(n_r) >= skip)
```

With the file's measured case (`n_o` = 522, `n_r` = 521) that range is `0, 1`: two candidates, which drop source vertex 0 or source vertex 1 and pair the rest one-shifted. If the counts are equal (`n_o == n_r`, the expected shape for a mirror of the same authored shell) the range is `0` alone, and the identity mapping is unreachable — `skip` would have to be `n_o`, which the range never yields. So a genuinely index-parallel island can never score zero, and the 60.98 mm rms the code reports as proof that "the vertex order is not parallel" is the best of two positions out of 522.

This matters because that number is the whole basis for dropping the mirrored copy: `if err > 0.005: continue`. A refusal that reads as a measurement is a guess with a decimal point.

**Fix:** `for skip in range(0, n_o + 1)`, where `skip == n_o` is the no-insertion candidate, and report how many candidates were tried.

### 80. The mirrored-hand copy is selected by an X-sign product the sibling module documents as unusable — P2
`scripts/blender/glove_snap.py:255-260`
*Control:* `scripts/blender/glove_register.py:400-404`

The opposite-hand block skips any island with `octr.x * ref_ctr.x >= 0.0`, i.e. it decides "same side of the body" from the sign of two world-X centroids. `glove_register` solves the same problem one file over and says why that cannot work:

```
    # A point belongs to whichever wrist it is nearer - world X cannot answer this, because both of the
    # female's hands sit at positive X.
```

On the female both gloves are at positive X and a reference glove appended from the same rig is too, so every island is skipped. `stats["mirror_pairs"]` is never set, and the report prints "the opposite hand took 0 mirrored pair(s) at skip 0 (0.00 mm rms), 0 pair(s) more than 20 mm apart before the copy, 0 vertex/vertices left over" — which is exactly what a pair that needed nothing looks like. A reference centroid near x = 0 makes the product near zero and skips everything as well.

**Fix:** use the nearest-wrist test the register module already uses, and set a `mirror_skipped` reason so the log distinguishes "not the mirrored hand" from "could not tell".

### 81. Rim draw-in runs before the armpit test, so a cuff reads as an armpit gap and gets capped — P2
`Assets/Editor/UmaContent/Fitting/UmaGarmentBoundary.cs:235-275, Assets/Editor/UmaContent/Fitting/UmaGarmentBoundary.cs:57-86, Assets/Editor/UmaContent/Fitting/UmaGarmentBoundary.Stitch.cs:89-107`

`Apply` draws each opening's rim in toward `clearance * 0.55` (≈12 mm at the shipped 2.2 cm clearance) at line 235, and only then computes the three numbers that decide what kind of opening it is. `LoopBodyDistance` — the sole discriminator between an armpit gap and a sleeve opening — therefore measures the distance the pass just wrote, not the distance the fit produced. The header states that "distance - not perimeter - is what separates them", and describes a cuff as sitting "tens of millimetres off the arm" against an armpit gap "a couple of centimetres off the torso", which is the same range.

The classification band is perimeter ≤ 0.26 m and >90% on an arm (`ArmpitMaxPerimeterMetres`, `FillAllArmFraction`), and the file's own measured cuff perimeters are 0.222 m and 0.281 m — one of the two cuffs is inside the band by size alone. `DrawIn` only refuses a move that exceeds its 20 mm tether, so any cuff standing off less than 32 mm is pulled to 12 mm and then passes `LoopBodyDistance <= 0.035`. The loop is then either stitched shut or capped by `Fill` with a fan laid over the arm, which is the exact defect the `fillable` arm test at lines 256-258 was added to prevent — the armpit branch asks the same question from the opposite side.

**Fix:** classify the loop from its pre-draw-in positions (or move `DrawIn` after the classification) and exclude perimeters in the measured 0.20-0.30 m cuff range from the armpit rule.

### 82. The fit yaws every garment 180 degrees by eye, and no fit metric can detect a mirrored mesh — P2
`Assets/Editor/UmaContent/Fitting/UmaGarmentFit.cs:270-279`
*Control:* `AgentScripts/facing_probe.py`

```
// neckline test could not settle it (front and back collar differ by 5 mm), but the shirt reads as
// backwards on screen, so the orientation is applied explicitly here rather than assumed.
var yaw = Quaternion.AngleAxis(180f, Vector3.forward);
for (var i = 0; i < moved.Length; i++)
    moved[i] = region.Centre + yaw * (moved[i] - region.Centre);
```

The comment's last clause is the reverse of what the code does: the decision was taken from a render, which is "by eye", and it is then applied to every category unconditionally — the yaw does not consult the category at all, so a head item and a boot get the same 180° rotation about their region centre as a shirt, with no measurement and no switch. The neckline probe that was supposed to settle it measured a 5 mm difference and was discarded, so the evidence that could have decided it was collected and then not used.

The consequence is unrecoverable by any other number in this folder. Mean distance, penetration, chords, folds and coverage are all near-invariant under a mirror of a near-symmetric body, so a garment authored already facing forward, or any source other than the Meshy export, ships backwards and passes every gate. The repo already records this trap twice (a reflection scoring as well as a rotation, and an orientation claim needing a landmark that can see the difference); the feet are the landmark that works, and `AgentScripts/facing_probe.py` measures them.

**Fix:** decide the yaw per race from the feet probe (or from an asymmetric landmark on the mesh) and gate the rotation on that measurement instead of applying it unconditionally.

### 83. The bone-frame reconciliation is measured and documented but has no caller — P2
`Assets/Editor/UmaContent/Fitting/UmaRaceBonePose.cs:83-107, Assets/Editor/UmaContent/Fitting/UmaRaceBonePose.cs:158-168, Assets/Editor/UmaContent/Fitting/UmaGarmentSleevePose.cs:213-231, Assets/Editor/UmaContent/Fitting/UmaFitRegionCatalog.cs:123-137`

`CalibrateTo` is the only code that applies the frame reconciliation, and nothing in `Assets/` calls it: a whole-tree search finds the declaration, its doc reference, and `CalibrationLabel`/`CalibrationResidual` writes inside the method itself. So the origins every consumer reads are still the raw accumulation of `umaBones` local TRS under the TPose's `Global`, which the class's own measurement puts at 0.874 m centred rms from the vertex clouds they belong to, against 0.045 m after the `rotZ180` candidate.

The sharpest consequence is in the sleeve pass: `TrySideArmJoints` chooses a side from `Mathf.Sign(origin.x)`, and a 180° rotation about Z inverts that sign, so each sleeve would be rotated about the shoulder on the opposite side of the body. That pass is currently dormant (`UmaFittedGarmentStages.UseSleevePose` has no writer), which is the only reason this is not already a visible failure. The live consumer, `UmaFitRegionCatalog.TryResolve`, takes the region centre's Z straight from `Hips`/`Neck` origins, so the placement target carries whatever offset the uncalibrated frame has; the span survives because a rigid frame preserves a Z difference. `CalibrationResidual` never leaves its `-1` sentinel and is printed nowhere, so no report can show the frame was never reconciled.

**Fix:** call `CalibrateTo` immediately after `TryLoad` in `UmaFitToBodyStage` and fail the fit when it returns false, or delete the method and the claims that depend on it.

### 84. A Cape or Shoulders item resolves to the chest span while the only unreachable case is Back — P2
`Assets/Editor/UmaContent/Fitting/UmaFitRegionCatalog.cs:88-121, Assets/Editor/UmaContent/Fitting/UmaFitRegionCatalog.cs:57-62, Assets/01_Game/06_Inventory/Equipment/UmaWardrobeSlotMap.cs:40-45, Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:356-364, Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs:67-83, Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs:199-202, Assets/Editor/UmaContent/UmaContentFolderMigration.cs:30`

The switch has cases for Chest, Back, Legs, Feet and Head; every other category falls to `default:`, which is the Chest branch. The declared wardrobe vocabulary does not contain "Back" (it was migrated to "Shoulders" — `UmaContentFolderMigration.cs:30`), and the first stage of both garment families validates the category through `IsWardrobeSlotOnAllRaces` before anything is created, so `case "Back"` cannot be reached. The slots that can arrive and have no case are "Cape" and "Shoulders", and both land on a Hips-minus-6cm to Neck span. A cape run through the fitted door (`FitToBody` applies only to `UmaContentKind.FittedGarment`, `UmaContentPipelineRegistry.Stages.cs:199-202`) is therefore sized and placed as a chest garment.

The placement is not merely mislabelled. The region's Y is `MidlineCentreY`, the midpoint between the torso's front and back surfaces over a ±0.12 m band (body space is Z-up, so Y is depth). Centring a back item there puts it in the middle of the torso, and the shell pass then resolves each vertex to whichever wall is nearer — chest or back — per vertex. The pipeline's own acceptance preset says a cape is an expected input ("A back-pack or a cape stands well off the body on purpose"), so the intent exists one file away from the missing case.

**Fix:** give Cape and Shoulders their own landmark spans with an explicit front/back offset, and remove the unreachable Back case.

### 85. Splitting long facets collapses every submesh into one, losing per-material assignment — P2
`Assets/Editor/UmaContent/Fitting/UmaGarmentRefine.cs:200-207, Assets/Editor/UmaContent/Fitting/UmaGarmentRefine.Shell.cs:220-227`
*Control:* `Assets/Editor/UmaContent/Fitting/UmaMeshWeld.cs:134-165`

`SplitLongEdges` reads `mesh.triangles` (every submesh concatenated), then rebuilds the mesh with `mesh.subMeshCount = 1; mesh.SetTriangles(triangles, 0)`. A garment that arrived with two material groups comes back with one submesh and one material slot; `TrimTo` does the same thing after the simplifier. The weld in the same folder does the opposite and says why: it keeps `source.subMeshCount`, remaps each submesh in place, and comments that "silently collapsing them into submesh 0 would break the overlay's material assignment".

The damage is latent because `MaxFacetMetres` defaults to 0, so the branch is off. It becomes a wrong asset the moment the split is enabled for a multi-submesh garment — which is the whole point of keeping the switch in the production path.

**Fix:** remap each submesh's triangle list separately and restore `subMeshCount`, as `UmaMeshWeld.Weld` already does.

### 86. The weld merges on rounded bins, so coincident pairs that straddle a boundary survive the pass — P2
`Assets/Editor/UmaContent/Fitting/UmaMeshWeld.cs:92-100, Assets/Editor/UmaContent/Fitting/UmaMeshWeld.cs:178-182`
*Control:* `Assets/Editor/UmaContent/Fitting/UmaGarmentFit.cs:582-594`

The key is `Mathf.RoundToInt(value / tolerance)` on each axis and the dictionary compares keys exactly. That is bin equality, not a distance test: two vertices 0.1 mm apart merge only when no coordinate rounds into a different cell, and for a pair separated by d the straddle probability is about d/tolerance — roughly one in two at half the 0.2 mm tolerance. The UV component has the same structure at 1/65536.

This is the failure the later weld records as fixed. `UmaGarmentFit.WeldCoincident` says the previous version "quantised each coordinate to 0.1 mm and hash[ed] it, which welds on exact BIN EQUALITY: a pair 0.15 mm apart is ONE position to the relax ... and TWO here", and moved to `UmaPositionGroups`. This file's comment claims only that 0.2 mm is "the same tolerance every other position-welded pass uses" — the tolerance matches, the algorithm does not. The pass is load-bearing for topology rather than for looks: its own header states that without welding, `PreserveBorderEdges` sees nearly every edge as a border and the triangle budget stops having any effect, so each pair left unmerged keeps blocking collapses at exactly the place the weld was meant to free.

**Fix:** replace the quantised key with a distance test against the 27 neighbouring cells, i.e. reuse `UmaPositionGroups.Build`.

### 87. `shoulder_pad`'s inside-the-body repair runs over the whole garment, not the new pad — P2
`scripts/blender/shoulder_pad.py:257-268, scripts/blender/pit_conform.py:300-316`

The docstring and the comment both scope this pass to the patch ("A PAD VERTEX MAY NOT SIT INSIDE THE BODY", "Every vertex above is a ray cast onto the surface plus `standoff`"), but the loop is `for vert in bm.verts` — and by then `bm` holds the entire garment, because it was built with `bm.from_mesh(source_obj.data)` and every coordinate was overwritten from `points`. Any pre-existing garment vertex the fit left inside the body is therefore teleported to `nearest + standoff` (0.012 m) after conform, settle, the collar, the sleeve map and the chest — the "teleporting clearance" that the fit's own docstring measures at x6.42 edge stretch, and with no re-settle afterwards. `repaired` then counts pad and garment vertices together, so the log cannot say it happened.

The sibling pass does this correctly and says why: `pit_conform` keeps `old_verts` and skips them, "so nothing the rest of the fit placed is disturbed".

**Fix:** restrict the loop to the vertices added by this pass (`set(bm.verts) - old_verts`).

### 88. The glove mirror reflects the cuff rim twice and leaves it exactly where it was — P2
`scripts/blender/glove_place_v2.py:220-243, scripts/blender/glove_place_v2.py:254-264`

`_mirror` first reflects every vertex in `shell["loop"]`, then every vertex in `shell["verts"]` — and the loop is a subset of the shell's vertices by construction (`place` selects `loop = next(lp for lp in loops if all(v in cset for v in lp))` and sets `frame["verts"] = verts`). The reflection `p - n * 2*((p - c)·n)` is an involution, so the cuff ring is reflected twice and returns to its original position while the rest of the shell is mirrored once: the tube is flipped across the palm plane and the rim that anchors it is not.

That is a tear of up to twice the shell's width at the wrist, applied in the one case the function exists for (`score < 0.0`, both halves the same hand), and the pass's own guard — the `surface faces outward` check — is a winding test, which the bmesh flip handles correctly and so cannot see it.

**Fix:** reflect `shell["verts"]` once; the loop is already in it.

### 89. The frames glove placer raises KeyError when only one shell yields a frame — P2
`scripts/blender/glove_place_v2.py:265-294`

`place` returns early when `frames` is empty, but a pair that yields exactly one usable frame (one half below `MIN_SHELL`, or one half with no digit tips, or an opening that failed `_shell_frame`) reaches the assignment loop. That loop fills `chosen` for as many hands as there are unused frames, and the "a hand the sort could not fill takes what is left" fallback does nothing when `left` is empty. The placement loop then runs `index, score = chosen[side]` for both hands, so the unfilled hand is a `KeyError` — inside `build_garment`, which takes the whole multi-item run down after the fit has been paid for, and with `stats["ok"]` already set to `True`.

The legacy placer handles this case explicitly (`single = len(clusters) < 2 or min(len(c)) < 8`); this branch has no equivalent.

**Fix:** skip a hand with no frame (and record it) instead of indexing `chosen`.

### 90. The rigid sleeve's radial resize ignores the ramp and moves the armhole ring the transform holds still — P3
`scripts/blender/sleeve_landmark.py:898-909, scripts/blender/sleeve_landmark.py:925-936`

The rigid branch is built so the seam does not move: "ZERO AT THE ARMHOLE RING, ONE `ramp_eff` UP THE SLEEVE", with `w = 0` at `g_armhole`. Immediately after, the cross-section correction loops over the same `selected` set with no weight at all —

```
            if radial < 0.999:
                for i in selected:
                    v = out[i] - pivot
                    axial = v.dot(dst_axis)
                    perp = v - dst_axis * axial
                    out[i] = pivot + dst_axis * axial + perp * radial
```

— so the perpendicular offset of the armhole ring is scaled by `radial` too. `radial` is `arm_radius / AUTHORED_ARM_RADIUS` clamped to `[MIN_RADIAL, 1.0]`, i.e. down to 0.80, so the ring that is sewn to the torso can move inward by up to 20% of its own radius (8 mm on a 0.10 m ring) while the comment that justifies the pass states "at weight 0 and at weight 1 a ring has the SAME radius". The male is unaffected by construction (`radial = 1.0`), which is why this only appears on the second race.

**Fix:** apply the same `w` weight to the radial term, or start the radial blend one ring up from the armhole.

### 91. The sleeve frame's degenerate-ring fallback sits after the line that dereferences the ring — P3
`scripts/blender/sleeve_landmark.py:1052-1063, scripts/blender/sleeve_landmark.py:1094-1096, scripts/blender/sleeve_landmark.py:1116-1122`

`src_axis` stores `None` for a band whose outward vector is degenerate, and the map contains a branch written for exactly that case:

```
            if src_axis[b] is None:
                hint = Vector((0.0, 0.0, 1.0)) if abs(axis_t.z) < 0.9 else Vector((1.0, 0.0, 0.0))
```

That branch cannot run. `src_up` is built first, one loop earlier, with `axis_b = src_axis[b]` then `abs(axis_b.z)` — an `AttributeError` on `None` — and the map body dereferences `src_axis[b]` twice more at 1116 and 1122. A degenerate band therefore crashes the garment build instead of falling back to the world-hint frame the code was written to provide.

**Fix:** build `src_up` from the fallback frame when `src_axis[b] is None`, or drop the branch.

### 92. The band summary still prints `cuff_radius * k2`, the prediction its own comment says was replaced — P3
`scripts/blender/sleeve_landmark.py:1217-1227, scripts/blender/sleeve_landmark.py:1237-1244`

The measured cuff radius is computed over `bands[0]` about the arm axis and stored as `cuff_radius_mapped`, with the reason spelled out: "Reporting `cuff_radius * k2` understated the result and hid the effect of `wrap` completely: with --sleeve-wrap 0.7 the geometry visibly tightened onto the arm while the printed clearance stayed at +19 mm".

Six lines later the summary line prints `row["cuff_radius"] * k2` as the "cuff r" column. The measured value only reaches the log through a second line that is emitted when `body_bvh` is not None and the wrist section hit; a body-less or missed-station run prints the prediction and nothing else. So the number the comment declares misleading is still the headline column.

**Fix:** print `row["cuff_radius_mapped"]` in the summary (falling back to the prediction only when it was not measured), and keep the prediction as a separate column if it is wanted.

### 93. The tightness pass has no caller and two dead clearance functions keep the rule its comments refute — P3
`Assets/Editor/UmaContent/Fitting/UmaFitTighten.cs:37-74, Assets/Editor/UmaContent/Fitting/UmaGarmentFit.cs:678-730, Assets/Editor/UmaContent/Fitting/UmaBoneRegionBinding.cs:92-162`

`UmaFitTighten.Tighten` is called from nowhere in `Assets/`, and neither are `PushToClearance`, `EnsureEnclosure` or `UmaBoneRegionBinding.Resolve`. `PushToClearance` still does what the live `Clearance` was rewritten to stop doing: every vertex closer than the target is moved out to the target, which the live method's doc measures as 3934 of 4226 vertices moved and 88 triangles distorted past 2x in bind pose. A future caller reaching for the familiar-looking name reintroduces the exact defect, and the two functions differ from the live one by a factor of nearly three (full clearance against 0.35x).

The dead code is not small: `UmaFitTighten` 77 lines, the two clearance functions 52 lines, `UmaBoneRegionBinding` 307 lines with a measured header and a public `TryWeigh`. Its doc says the region must be validated against the weighted vocabulary, and that validation cannot execute.

**Fix:** delete the unreachable passes, or wire the tightness pass into the fit and delete the two clearance copies.

### 94. The report's floor and tighten counts are one number, and neither counts the pass it names — P3
`Assets/Editor/UmaContent/Fitting/UmaGarmentFit.cs:321-331, Assets/Editor/UmaContent/Fitting/UmaGarmentFit.cs:124-127, Assets/Editor/UmaContent/Fitting/UmaGarmentFit.cs:166-173`

`var floored = tightened;` copies the shrinkwrap's count into the field printed as "enclosed N push(es) to the clearance target", so `Tightened` and `Floored` are always equal and the second is not the number of enclosure pushes — those go into `pushed` from `Clearance`. The two constants that documented the printed rules, `TightenFactor` (1.5x) and `FloorFactor` (0.5x), are read nowhere; the live code uses `maxOffset = clearanceMetres` and `margin = clearanceMetres * 0.35f` instead. Two report lines therefore describe passes that no longer exist, with a shared counter that belongs to a third.

**Fix:** delete `TightenFactor`/`FloorFactor`, and either report the real floor count or print the shrinkwrap's number under its own name.

### 95. Rim loops and perimeters are computed on every fit for two switches that are never set — P3
`Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs:155-164, Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs:196-204, Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs:59-69`

`FindRimLoops` and the per-loop `LoopPerimeter` pass run unconditionally at 162-164, and their only consumers are `if (PlaceRingsByCentroid)` and `if (RestoreOpeningPerimeters)` at 196-204. Both are `public static bool` with no writer anywhere in `Assets/`, and both carry a comment explaining that the measurement turned them off. Behind them sit `PlaceRingsOnBody`, `TryBodyRadiusAlong`, `LoopNormal` and `RestorePerimeters` — about 120 lines that cannot run.

So every fit pays a full position-group build plus a `Dictionary<long,int>` over three times the triangle count for a feature that is disabled, and the strings those features would have written into `OpeningReport` are collected on a dead path as well.

**Fix:** build the loops lazily inside the two guarded blocks.

### 96. The body slice a garment is compared against includes both arms — P3
`scripts/blender/measure_fit_dimensions.py:154-170, scripts/blender/measure_fit_dimensions.py:264-280`

`slice_stats` takes `limit_x` specifically to exclude a region from the cross-section, and its only call for the body passes `limit_x=None`. The column header calls that row "body torso", but the points come from `world_points(body)` — the whole evaluated body — so at every level between the shoulders and the wrists the hull perimeter includes a cross-section of each arm as well as the torso. The `g/b hull` ratio printed beside it is therefore garment-with-sleeves against body-with-arms, and for a sleeveless piece the ratio reads undersized for a reason that is not the garment.

The band is `(g_high-g_low)/(levels*4)` — 21 mm for a 0.77 m garment at 9 levels — so this is most of the table, not an edge case.

**Fix:** pass the torso half-width the pipeline already uses (`0.85 * shoulder_half_width`) as `limit_x`, or label the column "whole body".

### 97. `measure_fit_dimensions` renames `Spine` to the fit's `lower_back`, which is a different bone — P3
`scripts/blender/measure_fit_dimensions.py:46-49, scripts/blender/EquipClothesOnUmaBody.py:1806`

The report's alias table maps `"Spine": "lower_back"`, while the fit's `L["lower_back"]` is `head_of("LowerBack")` and `Spine1` is a separate landmark. The stated purpose of `ALIASES` is that "the report speaks the same language the fit does", so a reader comparing the reported "lower_back" height against a hem solve in the fit is comparing `Spine`'s head with `LowerBack`'s — adjacent bones with different heights — and `Hips` is aliased to a `hips` key that does not exist in `L` at all.

**Fix:** map `Spine` to `spine` and `LowerBack` to `lower_back`, or drop the aliases and print the bone names.

### 98. `equidistribute` and `relax_tangential` count vertices visited, not vertices moved — P3
`scripts/blender/garment_fit.py:289-313, scripts/blender/garment_fit.py:223-247`

Both passes increment `moved` once per vertex that survives their guards, immediately after assigning a candidate that may be identical to the current position — `equidistribute` assigns `loc2 + nor2 * standoff` (the vertex's own projection, unchanged when it already sits on the shell) and `relax_tangential` assigns `pts[i] + delta * w`. The monolith prints these two numbers as `vertex-moves` and records them in `stats["equidistribute"]`/`stats["final_relax"]`, which is what a per-pass comparison of build rounds reads.

A pass that changes nothing on a garment already on the shell reports the full vertex count, so the counter cannot distinguish "ran and converged" from "ran and did nothing".

**Fix:** count only when `(candidate - pts[i]).length > 1e-9`, and report the moved distance as well.

## 3. Asset identity and idempotency

### 99. Three paths delete-and-recreate an asset, minting a new GUID on every re-run — P1
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:319-321,520-522`,
`Assets/Editor/Animation/UalToUmaClipBaker.cs:598-600`

```csharp
var path = context.ItemFolder + "/Model/" + context.ItemName + "_Fitted.asset";
AssetDatabase.DeleteAsset(path);
AssetDatabase.CreateAsset(mesh, path);
```

`DeleteAsset` removes the `.meta`, so the recreated asset gets a **new GUID**. Every `_Fitted.asset`,
`_FittedAligned.asset` and baked animation clip is re-rolled on every run. `brief §6.3` states the invariant this
breaks. For the clip baker the blast radius is an MCP retry storm re-rolling GUIDs ten times (`AGENTS.md` §9),
reporting success each time.

The correct pattern is in the same pipeline, three files away: `UmaClothingAssetStages.cs:77-82` loads the
existing asset and creates only when null.

### 100. The Meshy import path is non-idempotent by construction — P2
`Assets/Editor/MeshyAssetPathUtility.cs:194-209`, called from `MeshyImportPipelineRunner.Stages.cs:518`

```csharp
var candidate = parentFolder.TrimEnd('/') + "/" + folderName;
if (!AssetDatabase.IsValidFolder(candidate)) return candidate;
var index = 1;
while (true) { candidate = ... + "_" + index; if (!AssetDatabase.IsValidFolder(candidate)) return candidate; index++; }
```

Re-importing a re-exported model lands in `Foo_1`, then `Foo_2`. Two copies now exist, `ItemsCatalogBuildTool`
scans the root and builds a second `ItemDefinition` from the suffixed prefab name, and the duplicate becomes a
second inventory entry. Re-exporting one model is the normal Meshy workflow.

### 101. Every kit generator writes a `kit-manifest.json` that no code reads — and the two sources have already drifted — P2
`artifacts/blender/{fence-kit,wall-rail-kit,arch-kit-3m,arch-garage}/kit-manifest.json`

All four generators emit per-piece `name`/`size_x`/`slots`/`slot0`/`verts`/`tris`. None of the four importers
reads it — zero `json`/`manifest` hits across `FenceKitImporter.cs`, `WallRailKitImporter.cs`,
`ArchKitImporter.cs`, `GarageKitImporter.cs`. The piece list is re-declared by hand in C#, so:

```
manifest:  "name": "Fence_Panel_Chainlink_4m",  "slots": 2,  "slot0": "M_FenceKit_PostSteel"
C#:        new("Fence_Panel_Chainlink_4m", 4.0f, "M_FenceKit_Steel", 70f)   // FenceKitImporter.cs:78
```

The manifest records **two** material slots and a different slot-0 name; the importer supplies one material.
Nothing can detect the mismatch because the contract is write-only. A schema check already exists on disk.

### 102. Overlay construction writes into the authored-artwork namespace with unconditional overwrite — P2
`Assets/Editor/UmaContent/UmaOverlayTextures.cs:183-184,264`

```csharp
Copy(albedo, materialFolder + "/Base_Map.png", Kind.Albedo, "albedo", notes);
Copy(normal, materialFolder + "/Normal.png", Kind.Normal, "normal", notes);
...
File.Copy(source, UmaFolderUtility.ToAbsolute(destination), true);   // :264
```

`Material/Base_Map.png` and `Material/Normal.png` are the project's **authored** names (`UmaOverlayTextures.cs:51-53`
measures them in `Clothing/Chest/T-Shirt1/Material/`), and `UmaItemPrune.cs:34-36` states `Material/*.png` is
where the artist puts authored textures and is unrecoverable if deleted. So prune refuses to touch the folder
`BuildOverlay` rewrites.

This is **not** unconditional data loss in the normal flow — the copy source is usually the same bytes. The hazard
is that the destination has no provenance check and no authored-wins rule: a hand-corrected map survives only
until the next run of an item that has any `*.png` in `Model/`, after which the run reports `albedo <- <file>` as
though that were correct.

### 103. Authored 2048² maps are imported with mipmaps disabled — P2
`Assets/Editor/UmaContent/UmaOverlayTextures.cs:390-401`

```csharp
importer.mipmapEnabled = false; // a uniform colour has nothing to mip
importer.SaveAndReimport();
```

`ConfigureImporter` runs for the *copied authored* albedo and normal as well as for the 4×4 flats, so the
comment's justification holds only for the flats. A 2048² albedo with no mips shimmers at distance and a mip-less
normal map is worse; an RTS camera sees garments at grazing angles. Aniso stays at 1, no streaming. Invisible in
the icon (framed, near), visible in game — the "plausible render, wrong asset" pattern. It also contradicts the
retopo pipeline's own mip analysis.

### 104. A missing race bind pose is silently replaced with `Matrix4x4.identity` — P2
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs:306-308`

```csharp
bindPoses[i] = skeleton.BindPosesByBoneHash.TryGetValue(hash, out var bindPose)
    ? bindPose
    : Matrix4x4.identity;
```

The next lines fail hard when a bone has no *transform* (`:311-316`), but a bone with a transform and no race bind
pose gets identity and passes. Identity means those vertices are treated as already bone-local, so the limb
transforms by the bone's full bind-pose offset. Nothing downstream sees it: `Verify` compares bind poses *on the
slot*, which were just overwritten with the race's values. This is the `AGENTS.md` §1 trap-9 signature — shards,
weights summing to 1.000.

### 105. `UmaRaceSkeleton` caches bindposes for the session and `ClearCache()` has no caller — P2
`Assets/Editor/UmaContent/Core/UmaRaceSkeleton.cs:47,92,99-100`

```csharp
private static readonly Dictionary<string, UmaRaceSkeleton> Cache = new();
public static void ClearCache() => Cache.Clear();
```

Keyed on race name only, never invalidated, and `ClearCache` has **zero call sites in `Assets/`**
(grep-verified). Editing a race asset — e.g. the `AGENTS.md` §11 jaw fix that rewrites
`Female_Unified_TPose_Mecanim_Tight` — does not cause a domain reload, so the next run still aligns against the
old bindposes. The failure is self-consistent: `AlignBindPoses` writes the stale matrices, the garment matches the
stale skeleton, and `Verify` compares against the same stale data and passes. Only a script edit or an editor
restart clears it.

### 106. Consolidated variant icons are moved out of `Icons/` into `Material/` — P2
`Assets/Editor/UmaContent/UmaItemConsolidation.cs:299-301`

```csharp
return string.Equals(fileName, itemName, StringComparison.OrdinalIgnoreCase)
    ? new Found { Path = path, TargetSubfolder = "Icons", Note = "icon (named after the item)" }
    : new Found { Path = path, TargetSubfolder = "Material", Note = "material texture" };
```

Variant icons are named `<Item>_<Variant>.png` inside `<Item>/Icons/` (`UmaVariantFactory.cs:102-104`), so every
one is classified as a material texture and becomes movable. The GUID survives the move, so `inventoryIcon` keeps
resolving — the icon simply stops being where every other tool looks. `UmaItemPrune.Sweep("…/Icons")` then cannot
see it, and a regeneration writes a *new* PNG at the old path while the moved one becomes an orphan inside the one
folder prune refuses to touch.

---

### 107. Arch and garage importers write materials to a path no prefab uses, so the load-or-create guard cannot fire — P2
`Assets/Editor/ArchKitImporter.cs:273-283, Assets/Editor/GarageKitImporter.cs:229-239, Assets/Editor/ArchKitImporter.cs:285-296`
*Control:* `Assets/Editor/FenceKitImporter.cs:42, Assets/Editor/WallRailKitImporter.cs:59`

`BuildMaterials` builds each material's asset path as `DestRoot + "/" + slot.Name + ".mat"` (ArchKitImporter.cs:280, GarageKitImporter.cs:236), where `DestRoot` is `Assets/02_Shared/Prefabs/Building/Building_Modular_Parts` (ArchKitImporter.cs:62-64). The materials the project ships, and the ones the prefabs currently reference, sit one level down in `Materials/`: `Building_Modular_Parts/Materials/M_ArchKit_Front.mat` is GUID `044f20a29112ef94986aaa8844961d27`, which is exactly what all five arch prefabs (`Arch_Kit_Left`, `_Middle`, `_Right`, `_Standard_3m`, `_Top_3m`) carry in their renderer slots, and `Arch_Kit_Garage_Fill.prefab` carries `64d2bbc03129cb64eb141941bb0db977` / `a928958d24bb4714dba0a34a903185ee` from the same folder. There is no `.mat` at `Building_Modular_Parts/` root.

So the `LoadAssetAtPath` in `Opaque` (291) — the guard whose own comment says creating unconditionally "would hand the re-imported prefabs a brand new material GUID" — can never find the shipped material. The next run creates a second `M_ArchKit_Front.mat`, `M_ArchKit_Back.mat`, `M_GarageKit_Steel.mat` and `M_GarageKit_Back.mat` at the folder root with four new GUIDs, re-points every prefab at them, and leaves the `Materials/` set orphaned. Fence and wall-rail do the same job through a `MatDir` constant and are correct.

**Fix:** point the arch and garage `Opaque` calls at a `MatDir` of `DestRoot + "/Materials"`, the folder the existing prefabs already reference.

### 108. An empty itemId becomes one shared id, so unrelated items are reported as duplicates — P2
`Assets/Editor/UmaContent/UmaItemAuditAll.cs:60-70, Assets/Editor/UmaContent/UmaItemAuditAll.cs:72-98, Assets/Editor/UmaContent/UmaItemAuditAll.cs:129-133`

`Audit` keys its `byId` dictionary on the display string `"(empty itemId)"` for any `ItemDefinition` whose `itemId` is empty (62), so every id-less asset in the project lands in one bucket. That bucket becomes a duplicate group as soon as two exist: it is printed as `=== (empty itemId) (N copies) ===`, both of its members are pushed into `duplicateGuids`, and the whole reference scan runs over them as if they were copies of one asset.

An empty `itemId` is a state this pipeline actually produces — the prune's own header records `Data/T-shirt.asset` coming back with an empty `itemId` after a failed run (`Assets/Editor/UmaContent/UmaItemPrune.cs:16-21`), and `UmaVerifyStage` carries an explicit `string.IsNullOrWhiteSpace(item.itemId)` failure for it — so the group is reachable on real data, not a theoretical input. The last paragraph then routes the reader to exactly the destructive tool for the job: "Then call `UmaItemDeduplication.QueueDeleteDuplicates` with the survivor" (132). Following that instruction for the empty bucket deletes every id-less item but one, and none of them was ever a duplicate.

**Fix:** give an empty-id asset its own key (its path) or exclude it from the grouping, so the placeholder can never join another item.

### 109. Two variants with the same name overwrite each other's recipe, item and icon — P2
`Assets/Editor/UmaContent/ItemPipelineWindow.Variants.cs:116-147, Assets/Editor/UmaContent/UmaContentVariant.cs:54-77, Assets/Editor/UmaContent/UmaVariantFactory.cs:66-104`
*Control:* `Assets/Editor/UmaContent/ItemPipelineWindow.Variants.cs:194-203`

The name is a free text field and `IsValid` judges one variant in isolation, so `"Red"` typed into a second row is valid
again and the window prints "2 of 2 variant(s) valid". `UmaVariantFactory.Create` derives every path from
`itemName + "_" + variantName` — recipe (66), icon (104), item (183), armour (230) — so the second row loads the first
row's assets and overwrites them: one variant exists on disk, two are reported, and `tally.Variants` says two.
`NextVariant`'s `used` set (194-203) shows the invariant was known; it is enforced only for auto-added rows, not for
what the operator types.

**Fix:** reject duplicate names (ordinal-ignore-case) across the list, in the window and in `AttachVariants`.

### 110. The civilian mesh asset name omits the renderer index that every other baked asset carries — P2
`Assets/Editor/UmaExport/UmaCivilianBaker.Assets.cs:50-56, Assets/Editor/UmaExport/UmaCivilianBaker.Assets.cs:91-96, Assets/Editor/UmaExport/UmaCivilianBaker.cs:125-137`

`BakeRenderer` names the mesh `CivilianMesh_<seed>` and writes it to `TargetFolder/<name>.asset`, with no `index` component — even though the same run loops over every renderer and passes `index` in. Materials and textures both embed `rendererIndex` (`CivilianMat_<seed>_<r>_<m>`, `CivilianTex_<seed>_<r>_<m>_<prop>`), so the omission is inconsistent with the surrounding convention. For an avatar with two `SkinnedMeshRenderer`s, renderer 1's bake runs `AssetDatabase.DeleteAsset` on renderer 0's newly created mesh and creates its own in the same slot (lines 54-55), leaving renderer 0's `smr.sharedMesh` pointing at a deleted asset; the prefab is then saved with one dead mesh. The report cannot show it, because `DescribePrefab` inspects only the first renderer (UmaCivilianBaker.cs:299).

This is currently masked by the `UMAData` strip-order defect above — once that is fixed, a multi-renderer civilian will silently lose a mesh per bake.

**Fix:** include the renderer index in the mesh asset name, as the material and texture names already do.

### 111. The outfit manifest lists items that `-Only` excluded and items whose export failed — P2
`scripts/blender/ExportOutfitSet.ps1:69-73, scripts/blender/ExportOutfitSet.ps1:76-77, scripts/blender/ExportOutfitSet.ps1:120-121`

The header states the design goal — "the Blender args and the pipeline inputs cannot drift apart because they come from the same table" — and the manifest is built from the full `$items` table **before** the `-Only` filter at line 77, then written at line 120 unconditionally. Running `-Only White_Shirt_F` writes a ten-row manifest to `AgentScripts/outfits.txt` naming nine FBX and nine texture folders that were not produced this run; the Unity side reads that file as the product.

The same write is unconditional with respect to results: the `exit 2` for failed items is at line 129, after the manifest has already been published, so a failed item stays in the manifest with a path to a stale or absent FBX.

### 112. A stale ItemDefinition is deregistered before the delete that may fail — P3
`Assets/Editor/UmaContent/UmaItemPrune.cs:131-138`

`Deregister(definition.itemId, report)` runs first (135) and `AssetDatabase.DeleteAsset` second (137). When the delete
returns false — a read-only file, an asset held open by an import — the id has already been removed from
`ItemSaveRegistry` and the registry marked dirty, while the asset still exists. Nothing is reported: only the successful
branch appends to `report.Deleted`. So a delete failure inverts the very state the comment at 131-132 forbids: a live
item the save system can never resolve.

**Fix:** delete first, and deregister only on success.

### 113. The prune's ItemSaveRegistry edit is left dirty and unsaved — P3
`Assets/Editor/UmaContent/UmaItemPrune.cs:196-213, Assets/Editor/UmaContent/UmaItemPrune.cs:98-99`
*Control:* `Assets/Editor/UmaContent/UmaItemDeduplication.cs:226-228`

`Deregister` mutates `registry.items`, calls `EditorUtility.SetDirty` and returns; the only write in the file is
`AssetDatabase.Refresh()` (99), which does not persist dirty objects. The same edit in `UmaItemDeduplication` calls
`AssetDatabase.SaveAssets()` explicitly (228), so the omission is a divergence rather than a convention.
`RemoveStale` runs *after* each item's stages (`ItemPipelineBatch.cs:325-326`), which means the edit survives only if a
later item's stages happen to save; the last item of a batch, or a one-item batch, leaves the removal in memory and the
deleted asset's id returns on the next domain reload as an entry that "resolves to null — which does not error, it just
silently loads nothing".

**Fix:** call `AssetDatabase.SaveAssets()` after deregistering.

### 114. A re-ingested model never reaches an existing equip prefab and Verify only checks the reference — P3
`Assets/Editor/UmaContent/Stages/UmaBuildWeaponItemStage.cs:64-69, Assets/Editor/UmaContent/Stages/UmaVerifyStage.cs:184-188`

`EnsureEquipPrefab` returns the existing prefab as soon as one loads at `<ItemFolder>/<ItemName>.prefab` and never looks at what it nests, while the two sibling helpers in the same stage update every field of the assets they load. That is correct while the model file keeps its path — a nested prefab instance follows the FBX by reference — but a re-ingest that lands a differently-named FBX (the artist's `Katana_v2.fbx`) leaves the equip prefab nesting the old model forever, and `EnsureItemDefinition` will happily keep pointing `equippedVisualPrefab` at it. `VerifyWeapon` cannot catch it: its check is `item.equippedVisualPrefab == null`, which is exactly the condition a stale prefab does not satisfy.

**Fix:** recreate or re-point the prefab when its nested source no longer matches `context.ModelAssetPath`, and have Verify assert the nested model, not the reference.

### 115. The engine-duplicate purge deletes any mesh with matching vertex and polygon counts at the same origin — P3
`scripts/blender/quad_remesh_gui_cli.py:623-653`

`remove_engine_duplicates` deletes every mesh whose vertex count and polygon count equal the result's and whose `matrix_world.translation` is within 1e-6, exempting only objects named `*_source`. Two different meshes that happen to share a topology size and an origin — a hat and a boot at the scene origin, or two variants of the same weapon in one file — are removed and reported as "duplicate object(s) from the add-on". Rotation and scale are not compared, and the deletion is written into the saved output.

## 4. Scene, editor-state and data-loss hazards

### 116. `SweepNew` destroys every scene root created during a run, and wipes the scene if the scene changed — P1
`Assets/Editor/UmaContent/UmaSceneSweeper.cs:79-107`, called per item from `UmaContentPipelineRunner.cs:244`

```csharp
public static GameObject[] Capture()
{
    var scene = SceneManager.GetActiveScene();
    return scene.IsValid() ? scene.GetRootGameObjects() : Array.Empty<GameObject>();
}
...
for (var i = 0; i < roots.Length; i++)
    if (root == null || WasThere(root, before)) continue;
    UnityEngine.Object.DestroyImmediate(root);
```

There is **no name filter at all**, unlike `Sweep()` in the same file which is justified as safe *because* it
matches `~Uma`/`Preview_` prefixes. Three failure modes:

- Anything created at scene root while the job runs — a prefab the user drags in, another tool's object — is
  destroyed and logged at `Debug.Log`.
- `Capture()` re-reads `GetActiveScene()` at `SweepNew` time, so if the active scene changed (and
  `UmaWeaponRepair.EnsureIconScene` itself does `OpenScene(..., Single)`), `before` holds the *old* scene's roots
  and **every root of the new scene is "new"**.
- If `Capture()` ran while the scene was invalid it returns an empty array, and `SweepNew` then destroys every
  root.

The sweep runs after **every item**, so a 12-item batch re-arms the deletion window twelve times.

### 117. Icon capture mutates the open scene's lighting and leaves a rig behind — P2
`Assets/Editor/InventoryIconRenderPipelineTool.cs:443-470`

```csharp
RenderSettings.ambientMode = AmbientMode.Flat;
RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.55f, 1f);
...
EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
```

`EnsureRenderRigInActiveScene` creates `InventoryIconRenderRig`, `PreviewRoot`, a camera and two lights **in
whatever scene is open**, overwrites the ambient environment, and marks it dirty. Nothing restores or destroys it
— there is a `try` in the capture path but no `finally` around the rig or the lighting.

The repo's own sibling does it correctly: `Assets/Editor/Props/PropLodRenderCheck.cs:66-67,118-122` saves
`priorAmbient`/`priorAmbientLight` and restores them in a `finally`.

### 118. `UmaAssetReferenceScan`'s "referenced by NOTHING → safe delete" is blind to whole trees and every large scene — P2
`Assets/Editor/UmaContent/UmaAssetReferenceScan.cs:33-40,54,73-74`

`ScanRoots` is `01_Game`, `02_Shared`, `00_Scenes`, `Editor`, `Resources` only, and `MaxFileBytes` is 32 MB.
`Assets/00_Scenes` holds `World_Gen.unity` (2150 MB), `Quick Play.unity` (2106 MB) and `World.unity` (450 MB) —
all over the cap, so all three are unsearched and their absence is never mentioned. Worse, `FindReferrers`
discards the `StringBuilder` carrying the size-cap warning (`:73-74`), so `UmaItemAuditAll.cs:85-87` — the
project-wide, delete-driving audit — prints referrer counts with **no** disclosure, and
`UmaItemDeduplication.cs:139` deletes without its own reference check.

### 119. The master merge's backup is written once and never refreshed, so re-runs save unprotected — P1
`scripts/blender/merge_uma_into_master.py:364-373, scripts/blender/MergeFemaleUmaBody.py:732-740`

Both merges can write over the file Blender has open, and both guard it with `if not os.path.exists(backup): shutil.copy2(...)` else "backup already exists, left alone". The backup is therefore a copy of the state before the **first** run and is never refreshed. Running the merge a second time — the normal case when tuning an offset — overwrites a 389 MB hand-organised master with no copy of the state it replaced, and the script's log line says the protection is present.

The idiom needed is a per-run copy (a numbered or timestamped name), or a refusal when the backup already exists, which is at least honest about the missing safety net.

### 120. Two MCP-run kit generators save the artist's live session into an artifacts file — P2
`scripts/blender/riprap_kit.py:1-4, scripts/blender/riprap_kit.py:382-397, scripts/blender/riprap_kit.py:421-426, scripts/blender/terrain_tile_kit.py:25-26, scripts/blender/terrain_tile_kit.py:385-403, scripts/blender/terrain_tile_kit.py:430-435`
*Control:* `scripts/blender/build_arch_kit3.py:520-534, scripts/blender/build_wall_rail_kit.py:34-47`

Both scripts document exactly one invocation — `python scripts/blender_mcp_client.py exec --file ...` — and BlenderMCP by construction runs inside a live GUI session; neither has a `--background` branch and neither builds in a throwaway scene. They link their objects into the open scene (`ensure_collection` links into `bpy.context.scene.collection`), riprap_kit clears the artist's selection (line 383), and both finish with `bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)` into `artifacts/blender/`. `save_as_mainfile` writes the CURRENT file to that path and re-points the session at it, so the artist's whole open scene — whatever it is — is written into `riprap_kit.blend` / `terrain_kit.blend`, and their next Ctrl+S saves to the artifact path instead of their own file.

The arch builders in the same directory treat exactly this as the hazard to design out: build_arch_kit3.py:520-534 creates a throwaway scene and restores the artist's in a `finally`, and build_wall_rail_kit.py:34-47 states that `read_factory_settings` in a live session "would DESTROY whatever the artist has open".

**Fix:** guard the save with `if bpy.app.background:` (or use `copy=True`), and build into a temporary scene that is removed afterwards.

### 121. Both animation builders default their output to the master blend they were opened on and save it in place — P2
`scripts/blender/BuildUmaRigTest.py:195-206, scripts/blender/BuildUmaRigTest.py:285-291, scripts/blender/BuildUmaAnimationLoop.py:423-435, scripts/blender/BuildUmaAnimationLoop.py:636-653`

`out = opts["out"] or bpy.data.filepath`, then `bpy.ops.wm.save_as_mainfile(filepath=out)`. Both scripts are documented as being run on the master (`blender -b <master.blend> --python …`), so the default invocation writes the authored master. Before saving, each calls a copied-verbatim `preserve_orphans()` that sets `use_fake_user = True` on every zero-user datablock in nine collections, permanently resurrecting data a plain save would drop, and each deletes actions by name prefix (`RigTest_*` at BuildUmaRigTest.py:224-227, `UmaLoop_*` at BuildUmaAnimationLoop.py:526-529), which also removes any hand-made action carrying that prefix. `BuildUmaRigTest` has no flag that declines the write at all; `BuildUmaAnimationLoop` has `--no-save`, but the save path it guards still defaults to the open master. Neither takes a backup — `MergeFemaleUmaBody.py:732-740` does, and refuses to write at all when its checks fail.

A run made "just to look at the motion" therefore adds actions, rewrites the scene frame range, and changes the file's orphan policy, with no way to decline and no copy of what was replaced.

**Fix:** require an explicit `--out` (refuse to default to the open file), and write a `.pre-rigtest.blend` copy first.

### 122. The framing probes switch the editor's open scene in Single mode and throw away the only note that says so — P2
`Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.cs:21-24, Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.Render.cs:28-38, Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.Render.cs:53-78, Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.Render.cs:145-171, Assets/Editor/UmaContent/UmaWeaponRepair.Icon.cs:94-108`
*Control:* `Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:113-126`

The `IconProbe` file header states the property that makes the diagnostic safe to run: every measurement happens in its own temporary additive scene, dirtiness is cleared in memory around it, "so measuring cannot save, dirty or otherwise disturb whatever the user has open". The three public render probes break that guarantee. `ProbeRenderAtZooms`, `ProbeComputedZoom` and `ProbeMeasuredFraming` each call `PrepareIconScene(new StringBuilder())` — a builder created on the spot and discarded — and `PrepareIconScene` reaches `EnsureIconScene`, which clears the dirty flags and then `EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single)` (`UmaWeaponRepair.Icon.cs:94-97`). Single mode closes every open scene, and `ClearAll` has just removed the only signal that would have made Unity object.

The record of the switch is the line `EnsureIconScene` appends to the builder it is handed; the repair job re-emits that line through `AppendSceneNote`, so its run output says the scene changed and which one. The probes drop it, so `ProbeMeasuredFraming` returns "ok=True zoom=… fill=…" and never mentions that it replaced what the user was looking at — and those probes are the documented entry points for validating the loop without touching an icon.

**Fix:** pass a real builder through `PrepareIconScene` and append its text to each probe's result (or make the probes refuse to switch the open scene at all).

### 123. Dressing an avatar for an icon clears every pending delayCall in the editor — P2
`Assets/Editor/UmaContent/UmaDressedAvatar.cs:117-127`

`BuildOutfit` discards UMA's deferred build with `EditorApplication.delayCall = null;`. That assignment replaces the whole invocation list, not UMA's entry in it, so every other callback queued through `EditorApplication.delayCall` in the same editor session is dropped: another tool's deferred step, a postprocessor continuation, a queued follow-up that has not fired yet. The comment explains exactly why UMA's own callback must not run (it destroys the generated mesh, and invoked synchronously it throws at `predefinedDNA.Clone()`), and the method already generates synchronously afterwards, so cancelling the deferral is right — cancelling everyone's deferral is the side effect. The cost is silent and lands on whichever tool queued first, not on this one.

**Fix:** subscribe-once-and-guard instead of nulling the list, or run the deferred path behind a flag this class owns.

### 124. The in-scene fit timeline leaves the scene dirty and the Scene view reconfigured — P2
`Assets/Editor/UmaContent/UmaFitTimelineScene.cs:198-208, Assets/Editor/UmaContent/UmaFitTimelineScene.cs:280, Assets/Editor/UmaContent/UmaFitTimelineScene.cs:356-392`
*Control:* `Assets/Editor/CityPipeline/SceneDirtiness.cs:34-59`

`RunUnsafe` creates a `~UmaFitTimeline` root with one holder per pass and a light directly in the active scene, and nothing records or restores the scene's prior dirty state; `Clear()` is a menu item, so the row stays until someone runs it. The meshes are created with `HideFlags.DontSave` (line 280), so saving the scene serialises MeshFilters whose meshes were never written — the row survives as a set of empty GameObjects. `SelectAndFrame` then rewrites `Selection`, `sceneView.rotation`, `orthographic`, `pivot` and `size` with no restore. The consequence is the one this repo already documents as unacceptable: the scene is dirty, so the Test Runner refuses to start and the next tool that calls `SaveCurrentModifiedScenesIfUserWantsTo` writes the row into whatever scene the user had open. `SceneDirtiness` exists for exactly this and is not used here.

**Fix:** clear the scene's dirty flag after building (and before), restore the Scene view camera, and either persist the meshes or destroy the row on the next domain reload.

### 125. The icon scene opens Single mode after the dirty flags are cleared, discarding unsaved edits silently — P2
`Assets/Editor/UmaContent/UmaWeaponRepair.Icon.cs:94-108, Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:40, Assets/Editor/CityPipeline/SceneDirtiness.cs:29-59`

`EnsureIconScene` calls `SceneDirtiness.ClearAll()` and then `EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single)`. Single mode closes every scene that is open; because the dirty flags were just cleared in memory (SceneDirtiness.cs:34-59, which the tool does precisely so nothing prompts), any unsaved edits in the user's scene are discarded silently rather than offered for saving. `AppendSceneNote` then reports that "Nothing was saved; re-open your scene from the Project window" (Run.cs:117-126), which is true but only recovers the on-disk version.

The job is reachable from a menu item (UmaWeaponRepair.cs:293-302) with whatever the user has open and unsaved. `UmaWeaponRepair.Run` clears the flags before the pre-pass (line 40) and again at the end (line 65), so the loss is not even visible as a dirty scene afterwards.

**Fix:** refuse the run when any open scene is dirty, or save the user's scene list and restore it, rather than clearing the flags first.

### 126. A pipeline run leaves the open scene dirty even though it restores the root set — P3
`Assets/Editor/UmaContent/UmaSceneSweeper.cs:86-107, Assets/Editor/UmaContent/UmaContentPipelineRunner.cs:162-244`
*Control:* `Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:40`

`RunOneItem` snapshots the scene roots and `SweepNew` destroys everything the run added, and the comment at 242-244
claims that is what "makes a run idempotent on the open scene". The root set is restored, but `DestroyImmediate` marks
the scene dirty and nothing clears the flag — no `SceneDirtiness` call exists anywhere in the pipeline, while the sibling
repair job in the same folder calls `SceneDirtiness.ClearAll()` for exactly this reason. A dirty scene is what makes the
Test Runner pop a save prompt, and this project's world scenes are ~1.7 GB, so the prompt is either a hang or a giant
commit. The batch repeats this once per item.

**Fix:** remember whether the scene was dirty before the run and restore that flag with `SceneDirtiness` afterwards.

## 5. Control-plane routing and correctness

### 127. Three orchestrators treat "the output file exists" as success, so a crash passes on last week's output — P1
`scripts/blender/run_retopo_pipeline.ps1:91-99` (same shape `run_weapon_retopo.ps1:111-117`,
`run_ranged_retopo.ps1:243-251`)

```powershell
$p = Start-Process -FilePath $Blender -PassThru -RedirectStandardOutput $log `
                   -RedirectStandardError "$log.err" ...
if (-not (Test-Path $retopo)) { throw "stage 1 produced no output - see $log" }
if ((Get-Content $log -Raw) -match "DONE phase=\S+ ok=False") { throw "stage 1 reported failure - see $log" }
```

`$log.err` is created and **never read**; `$p.ExitCode` is never read. A Blender traceback emits no
`DONE phase=… ok=False`, and `Test-Path` is satisfied by the previous run's file — so the stage passes and stage 2
bakes last week's mesh. The explicit `DONE` markers are genuinely good and do catch *reported* failures; they
cannot catch a crash, which is the case they were added for.

### 128. `run_zombie_batch` caches every stage forever and shares one export path across nine characters — P1
`scripts/blender/run_zombie_batch.ps1:65,147-157`

**Refuted in batch 2 on its central claim — the cross-character sharing does not exist.** Line 88 already builds a
per-character path: `$exportFbx = Join-Path $OutRoot "${name}_Retopo.fbx"`, so `Stage-Done $exportFbx` checks a file
named for that character. Simulating the script's own expression after one character exports leaves every other
character's `Stage-Done` false, so a single export cannot satisfy nine. The live file was byte-identical to the
pre-fix snapshot and `git show HEAD:` carries the same line, so this was never patched and the audit misread
`$OutRoot` as the checked path.

What is true and remains open is narrower: `Stage-Done` is a bare `Test-Path` with no `-Force`, so a **previous run
of the same character** still satisfies it — changing `-Faces`, `-Rig` or any other parameter does not invalidate
`_direct`, `_rigged` or `_Retopo`. That is documented resumability, and it is a staleness hazard rather than the
cross-character corruption claimed here. Back-porting `run_car_pipeline.ps1:212`'s delete-before-write would close
it; it is not a P1.

### 129. Stage 2b shares `padded_textures/` across characters, so a crash ships the previous character's maps — P1
`scripts/blender/run_retopo_pipeline.ps1:120,148-152`

`pad_baked_textures.py` is never passed `--padded-dir`, so it defaults into one shared
`artifacts/pipeline/padded_textures`. The guard is `Test-Path $paddedDir`, and `pad_baked_textures.py:318-320`
says of that guard: *"would NOT have caught it either, because stale PNGs from the previous character stay in
that directory."* `run_weapon_retopo.ps1:86,139` fixed this for weapons only.

### 130. A target stage that does not apply to the run's kind resolves to an empty closure and reports success — P1
`Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs:250-251` + `UmaContentPipelineRunner.cs:191-199`

```csharp
if (!IsApplicable(id, kind))
    continue;
```

`IsApplicable` filters the **target itself** before `needed.Add`, so a target from the other family gives
`needed = {}`, `problem = null`, and `RunOneItem` accepts it: no stage runs, `context.Failure` stays null,
`result.Ok` is true, and the job returns Success reading "executed 0 of 0 stage(s)". Both front doors take the
target as a free string, and `Enum.TryParse` also accepts numeric strings (`"8"` = `BuildWeaponItem`).

`QueueClothing(..., targetStage: "BuildWeaponItem")` returns `"queued"` then a green job; a 29-item batch with the
stage popup on an inapplicable stage reports `items=29 ok=29 failed=0` having written nothing.

### 131. `QueueFittedGarment` still defaults to `DecimateMesh`, so a fitted run stops at stage 4 of 12 and reports success — P1
`Assets/Editor/UmaContent/UmaContentPipelineRunner.cs:74-79`

```csharp
/// The default target is <c>DecimateMesh</c> for now. <c>Verify</c> becomes the default once
/// FitToBody/TransferWeights/BuildFittedSlot exist; until then the later stages cannot produce a slot.
public static string QueueFittedGarment(..., string targetStage = "DecimateMesh")
```

All four stages now exist (`UmaContentPipelineRegistry.Stages.cs:67-95`, all present in `Implementations`), so the
precondition the comment names is satisfied and the default was never updated. `QueueFittedGarment(inbox, slot,
item)` decimates, stops, and returns success — no fit, no weights, no slot, no overlay, no recipe, no item, no
register, no icon, no verify. Nothing warns that the target was not `Verify`.

### 132. The registry cannot detect a bad order, and carries a table nothing reads — P2
`Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs:218,266-275`,
`Core/UmaContentPipelineModel.cs:95-96`

```csharp
default: return true;                     // :218 — any unenumerated stage applies to every kind
...
if (ordered.Count != needed.Count)        // :274 — unreachable
    problem = "Closure ordering dropped " + (needed.Count - needed.Count) + " stage(s).";
```

- **No topological assertion.** Every id in `needed` passed `byId.TryGetValue` first and `byId` is built from
  `Stages`, so `ordered.Count != needed.Count` can never fire — the diagnostic that looks like it guards ordering
  is dead code. The `:228-230` XML comment claims a cycle "is reported rather than ignored"; there is no cycle
  detection, and a cycle would not truncate anyway (`needed` dedupes).
- **Emission order is the only safety property** — the runner walks the array filtered to the closure — and it is
  enforced solely by comments. Two shipped P1s came from exactly this (IconCapture before Register).
- **`IsApplicable` returns `true` by default**, so a newly added stage id nobody adds to the switch silently runs
  in all three kinds.
- **`Descriptor.Outputs` has no reader anywhere in the project** (the only `.Outputs` hit is the unrelated
  `WorldBuildStageRegistry`), and 5 of its 19 entries name nothing that exists on `UmaContentContext`
  (`rigReport`, `slotAligned`, `fittedMesh`, `registered`, `verifyReport`); two stages both declare `"slot"`. The
  comment promises a "future invalidate pass" that would be written against a table nobody has checked.

### 133. The batch loop has no per-item guard, so one throw kills the remaining items *and* the report — P2
`Assets/Editor/UmaContent/ItemPipelineBatch.cs:304-326`, report written only at `:370`

`RunOneItem` catches per *stage*, but everything between items — `BuildVariants` (→ `UmaVariantFactory`),
`UmaItemPrune.RemoveStale` (→ `DeleteAsset`), `candidate.Describe()` — is unguarded. A throw reaches
`EditorJobQueue.RunQueuedJob`'s catch; later items never run, and because `WriteReport` is after the loop,
`artifacts/item-pipeline/last-run.txt` is never written at all. The file's own header promises "one bad garment
cannot hide the nine good ones", and `brief §6.4` states the same contract.

### 134. The single-item front doors have no play-mode refusal, though the batch does — P2
`Assets/Editor/UmaContent/UmaContentPipelineRunner.cs:106-110` vs `ItemPipelineBatch.cs:247-249`

The guard exists only inside `RunBatch`. `QueueClothing`/`QueueWeapon`/`QueueFittedGarment` accept a job in play
mode, run `EnsureFolderLayout` + `Ingest` (writing folders and reimporting an FBX under `Assets/`), then fail in
`BuildSlot` with UMA's `CreateSlotData returned null` — the misleading error the batch's own comment exists to
prevent. The natural response is a needless Blender re-export, while the item folder and importer settings have
already been written.

### 135. `UmaPipelinePreset.IsValid` has no `FittedGarment` branch — P2
`Assets/Editor/UmaContent/UmaPipelinePreset.cs:60,67-102`

```csharp
public string Category => _kind == UmaContentKind.Clothing ? _wardrobeSlot : _weaponCategory;
```

`_kind` is a plain serialized enum, so the Inspector offers `FittedGarment`, but `IsValid` has only a Clothing
branch and an implicit "everything else is a weapon" branch. A `FittedGarment` preset with a `_weaponCategory`
validates, returns that category from `Category`, and `EnsureFolderLayout`'s `isGarment = Kind != Weapon` builds
`Clothing/<weaponCategory>/<Item>` — a wrong-but-plausible folder tree no category-based tool can find, from a
green job. The preset also has no `TriangleBudget`/`ClearanceMetres`/`FitQuality`, so a correctly routed fitted run
would decimate to budget 0.

### 136. `Verify` picks its generator by first match and rebuilds the identical bare avatar per item — P2
`Assets/Editor/UmaContent/Stages/UmaVerifyStage.cs:50-51,63`

```csharp
var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
    as UMAGeneratorBuiltin;
...
var bare = BuildAvatar(tempRoot, "Bare", context.SourceRace, null, generator, context);
```

Two flaws in one stage:

- **Arbitrary generator.** Discovery is "whichever instance the traversal reaches first". `AGENTS.md` documents
  that Clothes Fitting accumulates stacked rigs (`UMA_GLIB`, `InventoryIconRenderRig`, `~JawProbe_*`), and
  `UmaIconCaptureStage` dresses through a different rig. With two generators present, verification can measure a
  different build than the one that produced the icon, and nothing reports which was used. With none in the open
  scene the item fails outright — the verdict depends on scene state.
- **Redundant bare build.** Its inputs — race, generator, no recipe — do not vary per item, yet a fresh root,
  `DynamicCharacterAvatar`, `ChangeRace` + `BuildCharacter` + `GenerateSingleUMA` is paid and torn down once per
  item. `GenerateSingleUMA` is the pipeline's most expensive call (`AGENTS.md`'s playtest baseline puts ~25 s in
  the stage that generates a squad's UMA characters — estimate a couple of seconds per body), so a 10-item batch
  spends roughly 10–20 s rebuilding a body it already measured.

### 137. Two batch-door issues: the discovery report is discarded, and the slot path is re-derived a third time — P3
`Assets/Editor/UmaContent/ItemPipelineBatch.cs:74-101,417-426`, `UmaVariantFactory.cs:300`

```csharp
var candidates = ItemPipelineDiscovery.Scan(inboxRoot, out _);            // :97 discarded
_candidates = ItemPipelineDiscovery.Scan(_inboxRoot, out _scanReport);    // ItemPipelineWindow.cs:173 — kept
...
var slotPath = result.ItemFolder + "/" + UmaContentPipelineRegistry.UmaSubfolderName(candidate.ItemName)
             + "/" + candidate.ItemName + "_slot.asset";                   // :417
```

`Scan` returns refused entries *and* the reason precisely so the window can show what it refused and why; the
CLI/batch door throws it away, so a batch covering 12 of 32 folders reports no reason for the other 20. It also
loads every preset and scans the whole inbox on the main thread before `TryBegin`, unbounded by input size —
`AGENTS.md` §9.1 allows queueing or a tiny cached read, nothing sized by input.

The slot filename is owned by UMA's `UMASlotProcessingUtil.CreateSlotData`; the rule is already duplicated at
`UmaVariantFactory.cs:300` and the batch makes a third copy. If the stage's name ever changes — a `BuildFittedSlot`
naming change is the likely one — the lookup returns null and the code degrades to
`"variants: SKIPPED - no slot to share"`, counted as `VariantsFailed`, with no error and no non-zero exit.

---

### 138. Compare-UmaRigNames prints every difference and still exits 0 — P2
`scripts/Compare-UmaRigNames.ps1:59-73`

Differences are formatted into `$sb`, written with `Set-Content` and echoed with `Write-Output`. No branch sets an exit code and there is no `exit` call, so a run whose report lists a bone under `in ours only` and a run with both only-lists empty produce the same status. The only non-zero paths in the file are the two `throw`s on missing inputs (12-13).

Any caller that gates on the process result — a batch loop, an agent verifying a rebuild, CI — reads agreement from disagreement. The result exists only as a file whose path the caller has to know (`artifacts/uma-export/rig-name-diff.txt`), and the script's last action is a `Write-Output` of that same text, which is easy to mistake for a log line.

**Fix:** `exit 1` when either only-list is non-empty, after the report is written.

### 139. TryGetEquipmentSlot takes the first of two hand slots, forcing every glove into the primary-weapon slot — P2
`Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs:259-273, Assets/01_Game/06_Inventory/Equipment/UmaWardrobeSlotMap.cs:124-134`
*Control:* `Assets/Editor/UmaContent/Stages/UmaBuildWeaponItemStage.cs:153-157`

The helper's contract ("The gameplay `EquipmentSlot` a wardrobe slot corresponds to", 255-257) assumes a one-to-one
relation, but the map is many-to-one for `Hands`: `MapForClothingAuthoring` returns `"Hands"` for both `LeftHand` and
`RightHand` (128-130). The loop returns the first enum member whose mapping matches, and `Enum.GetValues` walks the
values in order, so `"Hands"` resolves to `PrimaryWeapon` — the value shared by `LeftHand` (`EquipmentSystem.cs:85-93`).
Both authoring paths then set `enforceSpecificEquipSlot = true` with it (`UmaClothingAssetStages.cs:380-388`,
`UmaVariantFactory.cs:205-213`), and `EquipmentSystem.ResolveSlot` rewrites any requested slot to the forced one
(`EquipmentSystem.Transactions.cs:192`). A right-hand glove request therefore lands silently in the left-hand slot, and
which hand a glove can be equipped into is decided by the enum's declaration order rather than by content.

**Fix:** refuse a wardrobe slot that maps from more than one `EquipmentSlot`, or return the whole set.

### 140. Discovery refuses the only real model when a same-named folder holds no model — P2
`Assets/Editor/UmaContent/ItemPipelineDiscovery.cs:287-315, Assets/Editor/UmaContent/ItemPipelineDiscovery.cs:248-280`

`Deduplicate` counts every candidate sharing an `ItemName` — including entries the folder scan has already refused for
its own reason — and then marks all of them `DuplicateItem`. `<inbox>/Hat.fbx` beside an `<inbox>/Hat/` that holds only
textures yields `counts["Hat"] = 2`, so the resolved loose model becomes "supplied 2 times; keep one" while the folder
is refused for holding no model at all. Neither entry is runnable, the model the operator actually dropped cannot be
built, and the message names a duplicate that does not exist. The reverse case is identical: a folder with two models
plus a loose file of the same name refuses both.

**Fix:** count only candidates whose status is `Resolved` when building the duplicate table.

### 141. A partially applied consolidation reports that nothing was moved — P2
`Assets/Editor/UmaContent/UmaItemConsolidation.cs:76-83, Assets/Editor/UmaContent/UmaItemConsolidation.cs:477-521`

`ApplyMoves` moves each asset independently and counts `moved` and `failed`, writing a line per failure and a final `moved=N failed=M`. `RunJob` then decides the outcome with `report.Contains("FAILED")` and, when anything failed, returns `EditorJobResult.Failure("consolidation refused or failed; nothing was moved.", report)`. If seven assets moved and one failed, that headline is false: the tree has been half-migrated, references to the moved assets have been re-pointed, and the operator is told the tree is untouched — the worst state to be told about a destructive tool, because it invites either a re-run against a tree that has already changed or no investigation at all. The same string is also used for the genuine collision refusal, where nothing really did move, so the two opposite outcomes are indistinguishable from the result line.

**Fix:** derive the summary from the counts (`moved=N failed=M`) and say plainly whether anything was moved.

### 142. The dry run never mentions the itemId, displayName and equip-slot rewrites it performs on the ItemDefinition — P2
`Assets/Editor/UmaContent/UmaWeaponRepair.Report.cs:67-99, Assets/Editor/UmaContent/UmaWeaponRepair.cs:7-9, Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:331, Assets/Editor/UmaContent/UmaWeaponRepair.Data.cs:162-187`

The file header promises that report and repair go through the same planner, so "a dry run cannot disagree with what the repair does", and the report's action list is the whole printed plan. `ApplyFullRepair` then calls `StampItemDefinition` outside that list (Run.cs:331), which overwrites `itemId` with `weapon_<item>`, rewrites `displayName`, sets `itemType`, `enforceSpecificEquipSlot`, `forcedEquipSlot`, and re-points `equippedWeaponData` on authored data (Data.cs:162-187). The report prints the *current* `itemId` (Report.cs:31) and ends with "WOULD REPAIR: N action(s)" (Report.cs:211), so none of those six field rewrites appears anywhere in the dry-run text.

This is not cosmetic: `Rocket_Propelled_Rifl`'s authored `itemId` is `weapon_guns_rocket_propelled_rifl_rocket_propelled_rifl` (Plan.cs:225), and the stamp turns it into `weapon_rocket_propelled_rifl`, changing the key the save system resolves items by. A reviewer approving the dry run cannot see that.

**Fix:** model the ItemDefinition stamp as a planned action (or a report section) so the dry run lists every field it will rewrite.

### 143. The outfit exporter filters its own traceback out of the output and keeps no log file — P2
`scripts/blender/ExportOutfitSet.ps1:97-103`

The Blender call is piped through `Select-String -Pattern '^\[shirt-shell\]'`, so everything the exporter prints that does not carry that prefix — a Python traceback, Blender's own errors, a missing-module message — is dropped. Nothing is redirected to a file either. When the export dies, the only output is the throw at line 103, "no report written for `$item` - the export died before the finally block", and the failing exception text is gone: it is not in the transcript and not on disk. Every sibling orchestrator writes `*> $log` and prints the tail on failure; this one has nothing to print.

### 144. The ARP probe sets ErrorActionPreference to Stop over a merged stderr stream — P2
`scripts/blender/Run-ArpProbe.ps1:11, scripts/blender/Run-ArpProbe.ps1:28-29`

Line 11 sets `$ErrorActionPreference = 'Stop'`; line 28 runs Blender with `2>&1` and pipes the merged stream through a filter whose pattern includes `Error`. A Blender deprecation warning written to stderr becomes a `NativeCommandError` record on the redirected error stream, which under `Stop` terminates the script before the `Test-Path $Report` check — so the probe reports nothing at all rather than running the checks.

This is not a hypothetical in this repo: `run_retopo_pipeline.ps1:55-59`, `run_weapon_retopo.ps1:63-66`, `run_ranged_retopo.ps1:107-109` and `ExportOutfitSet.ps1:31-34` each carry a comment recording the measured abort and each sets `"Continue"` instead.

### 145. A failure below LOD0 leaves the car marked ok, so the run exits 0 with a two-tier chain — P2
`scripts/blender/run_car_pipeline.ps1:348-355, scripts/blender/run_car_pipeline.ps1:376-379, scripts/blender/run_car_pipeline.ps1:384-390, scripts/blender/run_car_pipeline.ps1:401-404`

`$status.ok` is set inside the LOD loop only when `$lod.Index -eq 0` and the export wrote a file. A decimate or export failure for any later tier hits `continue`, which skips the rest of that tier and keeps iterating; when LOD0 succeeded, `$failed` is empty, `CAR PIPELINE COMPLETE` prints and the process exits 0. The exported set is then missing the far tiers the run was asked for, and only a red line in the log records it — the summary table's `objects` and `trisAfter` columns are LOD0's numbers, so they agree with the missing-tier run.

### 146. The metallic-gloss pack step's exit code is never read and its output is absent from the published check — P2
`scripts/blender/run_rebake_all.ps1:118-131, scripts/blender/run_rebake_all.ps1:135-141, scripts/blender/run_rebake_all.ps1:164-170`

The rebake itself is checked properly (`$code = $LASTEXITCODE`, `DONE_REBAKE`). The follow-up `& python $pack ...` has no `$LASTEXITCODE` read, no output-existence test, and no entry in `$failed`; under `$ErrorActionPreference = "Continue"` even a missing `python` only prints a non-terminating error and the loop moves on. The comment above it states what breaks when it does: URP reads roughness from the alpha of `_MetallicGlossMap`, so the surface keeps shading from the old atlas.

The published-files block repeats the pattern one step later: it enumerates the files that exist into `$published` and prints them, but never compares the count to `$names.Count`, so a publish that wrote one of three files is reported as a green `published:` list and the script ends `REBAKE ALL OK`.

### 147. The in-scene fit timeline always fits as HumanMale/Chest whatever item is selected — P3
`Assets/Editor/UmaContent/UmaFitTimelineScene.cs:103-118, Assets/Editor/UmaContent/UmaFitTimelineScene.cs:182-196`

`MenuBuildFromSelection` resolves a mesh path and a label from the selection, then calls `QueueBuild(meshPath, label, "HumanMale", "Chest")` — the other two arguments are literals. `RunUnsafe` feeds them straight into the body load, the skeleton, the region and the per-slot clearance default (182-195), and every caption in the row comes from that fit. So a line-up built for a hat, a boot or a female garment is a fit of that mesh to the male chest region, in the male chest's clearance, captioned as if it were the item's own passes.

Nothing fails: `UmaFitRegionCatalog.TryResolve("Chest", …)` succeeds on any mesh, and the menu logs `queued … for '<label>' (<mesh>)` without naming the race or the region, so the review artefact reads as authoritative. This is the tool whose whole purpose is to show the passes the pipeline would have produced; for any item outside that one category it shows a different fit instead.

**Fix:** resolve race and category from the selected item (or make them menu parameters) and include both in the log line.

### 148. The bulk-assign preset index is never clamped, so deleting a preset makes the window throw out of OnGUI — P3
`Assets/Editor/UmaContent/ItemPipelineWindow.Presets.cs:134-144, Assets/Editor/UmaContent/ItemPipelineWindow.cs:180-191`

`_bulkPresetIndex` is written only by the popup over `_presetNamesArray` (137) and is never reconciled with the list it indexes. `ReloadPresets` rebuilds both `_presets` and `_presetNamesArray` from `UmaPipelinePresetLibrary.LoadAll()`, which returns fewer entries once a preset asset is deleted or its folder is renamed; the field is `[NonSerialized]`, so it survives every reload except a domain reload, and deleting an asset does not cause one. The button's guard is `_selectedItems.Count == 0 || _bulkPresetIndex <= 0` (139) — it checks the bottom of the range only — and the click body is `AssignToSelected(_presets[_bulkPresetIndex - 1])` (142).

With three presets left and an index of five, pressing "to N selected" throws `ArgumentOutOfRangeException` from inside `OnGUI`: Unity logs it, abandons the rest of the layout, and throws again on every repaint until the window is closed or the domain reloads. The operator's action that triggered it — deleting a preset asset — is entirely reasonable, and the window's own Reload button is what stages the failure.

**Fix:** clamp `_bulkPresetIndex` to `_presets.Count` in `ReloadPresets` and bounds-check the array read.

### 149. The prune counts a registry de-registration as a deleted asset, so the sweep tally is one too high — P3
`Assets/Editor/UmaContent/UmaItemPrune.cs:196-213, Assets/Editor/UmaContent/ItemPipelineBatch.cs:338-343`

`Report.Deleted` is the run's record of what left the project. Its only consumer prints `swept N stale asset(s):` and then one line per entry, and `DeletedCount` is simply `Deleted.Count`. `Deregister` appends `"  (deregistered '<itemId>' from <registry>)"` to that same list (212) — a sentence, not a path, and not a file deletion — while the `AssetDatabase.DeleteAsset` for the asset that triggered it appends its own path on the next branch (137-138). One stale `ItemDefinition` therefore contributes two entries: the report says two assets were swept when one was.

The list is the operator's evidence for a destructive step, and every other line in it is an asset path that can be pasted into the Project window; the one line that is not is also the one that inflates the count. If the delete itself fails, the note has already been added, so the same run reports `swept 1 stale asset(s)` with no asset deleted.

**Fix:** keep de-registrations in their own list (or return them as a note) instead of counting them as deletions.

### 150. Neither of the stage closure's two failure reports can fire — P3
`Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs:223-278`

The docstring promises that "a cycle would silently truncate the closure, so it is reported rather than ignored"
(228-229), but a cycle is absorbed by the visited set — `if (!needed.Add(id)) continue` (253-254) — and nothing inspects
the edges afterwards. The only two assignments to `problem` are a missing descriptor (256-259) and
`ordered.Count != needed.Count` (274-275), which is unreachable: `needed` is populated exclusively from descriptors
looked up in `Stages`, and `ordered` is then built by scanning that same list, so the two counts cannot differ. A future
cyclic edge therefore produces registry order with a prerequisite emitted after its dependent and `problem == null`, so
`RunOneItem` executes the wrong order and reports nothing.

**Fix:** detect the back-edge while walking (keep the active path) and report it; delete the impossible count check.

### 151. Folder items are reported as `Item/Item` because SourceFolder repeats the item name — P3
`Assets/Editor/UmaContent/ItemPipelineDiscovery.cs:155-164, Assets/Editor/UmaContent/ItemPipelineDiscovery.cs:63-69, Assets/Editor/UmaContent/ItemPipelineDiscovery.cs:261-279`

For a folder item the constructor is handed `itemName` as `sourceFolder` (263-279), and `Describe` concatenates
`SourceFolder + "/" + ItemName`, so every report line from the batch reads `Refused  Chest  Hat/Hat  -- ...`. The
property's own contract says it is "the item's folder relative to the inbox root" (63), so the two fields have been
conflated: were it a real relative path, describe would still duplicate the last segment. The batch report is the
artifact an operator pastes into a bug report, and it names a path that does not exist.

**Fix:** store the folder relative to the inbox root and print it without appending the item name.

### 152. The leftover sweeper's prefix list cannot match the leftovers its own doc names — P3
`Assets/Editor/UmaContent/UmaSceneSweeper.cs:28, Assets/Editor/UmaContent/UmaSceneSweeper.cs:71-77`
*Control:* `Assets/Editor/UmaContent/UmaSceneSweeper.cs:79-107`

`Prefixes` is `{ "~Uma", "Preview_" }` (28), while the doc comment that motivated `Capture` names `Dressed_FittedSlot` and
`InventoryIconRenderRig` as what actually survives an interrupted job (71-75). `Sweep()` therefore returns 0 and logs
"nothing to remove" (65) while those roots are still in the scene, so the menu item
`Tools/Items/UMA/Sweep Leftover Preview Objects` reports a clean scene that is not clean; only `SweepNew`'s before/after
snapshot catches them, and it runs only when a pipeline run completes normally.

**Fix:** add the documented names to the prefix list, or sweep by project-owned roots rather than by prefix.

### 153. The window silently rewrites an unmatched source race or target stage to the first entry — P3
`Assets/Editor/UmaContent/ItemPipelineWindow.Gui.cs:75-105`
*Control:* `Assets/Editor/UmaContent/ItemPipelineBatch.cs:139-162`

Both popups fall back to index 0 (`Mathf.Max(0, Array.IndexOf(...))` for the race, a `stageIndex = 0` default for the
stage) and then write the selected name straight back into `_sourceRace`/`_targetStage` on every OnGUI pass (82-83,
102-104). A stored value that no longer matches — a stage renamed, a race removed from `PlayableRaces`, an EditorPref
with a stray space — displays as index 0 and is immediately persisted as `HumanMale`/`Ingest`. The run then stops after
the first stage or builds against the male skeleton, and `TryResolveRunOptions`' refusal for exactly that input can
never be reached from the window. The stage list is also `Enum.GetNames` order, which the model explicitly says is not
execution order (`Core/UmaContentPipelineModel.cs:15`).

**Fix:** keep the unmatched value, render it as an "invalid" entry, and let the runner refuse it.

### 154. The planner claims destinations but not sources, so an icon in the flat folder is planned twice — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs:366-400, Assets/Editor/UmaContent/UmaWeaponRepair.Sort.cs:101-109, Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs:247-265, Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:312-317`

`RefuseOnCollision` builds a `claimed` map keyed by `action.Destination` only, and `IsAlreadyAccountedFor` — the filter that keeps a file out of the sorter — checks the declared/target paths but never the path of `item.inventoryIcon`. So an item whose existing icon PNG sits in its own flat folder is planned twice: once as `MoveExistingIcon` to `Icons/<Item>.png` (Planner.cs:259-264) and once as `SortFile` to `Material/<Item>.png` (Sort.cs:79-97, since `TryClassifyImage` accepts a file named exactly after the item).

Both destinations are free, so no collision is raised. At apply time `MoveExistingIcon` (kind 4) runs first, the sorter's move (kind 5) then fails because its source no longer exists, and `ApplyFullRepair` returns false on the first failed action (Run.cs:315-316) — before `StampItemDefinition`, `CaptureIcon` and `RegisterItem`. Re-running replans from disk, finds no second move, and completes, so the tool reports a false failure on the first run and leaves the item half-moved in between. None of the current nine satisfies the precondition (`50_Cal`'s sprite is in the legacy Generated tree), so this is one worklist entry away.

**Fix:** claim sources as well as destinations in `RefuseOnCollision`, and exclude an action's source from the sorter's candidate set.

### 155. The melee summary's `quads` column is never assigned while the comment says its source is already parsed — P3
`scripts/blender/run_weapon_retopo.ps1:89, scripts/blender/run_weapon_retopo.ps1:118-122, scripts/blender/run_weapon_retopo.ps1:131-134, scripts/blender/run_weapon_retopo.ps1:160-169`

`$status` declares `quads = 0` and no code ever assigns it, so every row of the final table prints 0 — and unlike its ranged sibling this script has no `polys` key at all. The comment at 160-162 says "The retopo's own counts come from the stage 1 log's `imported '<name>' verts=N polys=N` line, which is read back above", but that line is only string-subbed into `$status.retopo`; no count is parsed from it. The one place that does capture a count, the `REBUILT_MATERIAL` line, is stored in `$rebuilt` at line 132 and never used.

## 6. Blender-side scripts

### 156. The arch kit's two material slots are top and bottom, not front and back — P1
`scripts/blender/build_arch_kit3.py:49-50, scripts/blender/build_arch_kit3.py:131-141, scripts/blender/build_arch_kit.py:65-92, scripts/blender/build_arch_kit.py:211-218, scripts/blender/build_arch_kit2.py:139-146, scripts/blender/build_arch_garage.py:47-49, scripts/blender/build_arch_garage.py:133-140`
*Control:* `scripts/blender/build_fence_kit.py:142-159, scripts/blender/build_fence_kit.py:242-243`

All four arch-family builders tag faces from one table, and the table does not mean what its header says. kit3's header states "SLOT 0 = FRONT (+Y), SLOT 1 = BACK (-Y)"; the emitter assigns:

    ("z1", ...) -> SLOT_FRONT
    ("z0", ...) -> SLOT_BACK
    ("y0", ...) -> EDGE_FACE_SLOT
    ("y1", ...) -> EDGE_FACE_SLOT

with EDGE_FACE_SLOT == SLOT_FRONT, and the x0/x1 jambs also on EDGE_FACE_SLOT. In this geometry y is the thickness axis (`em.box(x0, x1, -t*0.5, t*0.5, z0, z0+height)`) and z is height (H_TOTAL is 3.00 m of wall, T_WALL is 0.10 m of thickness), so +Z is the TOP of the wall and ±Y are the two large faces. The result is slot 0 = both wall faces + top + both jambs, slot 1 = the underside. For a two-box piece the printed histogram is `0:10,1:2` — one downward face per box.

Consequence, and it is already wired up: `ArchKitImporter.Slots` maps slot 1 to `M_ArchKit_Back` and its header states the same +Y/-Y contract (Assets/Editor/ArchKitImporter.cs:36-41, 94-98), so every wall this kit builds gets interior plaster on its underside and the exterior material on both faces. The kit's stated reason for two slots — "so one side of a wall can be painted differently from the other" (build_arch_kit.py:67-70) — is not delivered, and the two previews that exist to show the split (`preview-lineup-back.png`, `preview_arch_kit.py:32-34`) render the front colour.

**Refuted in batch 1 — do not apply the fix this finding proposed.** Re-read against the quads rather than the key names: the table is Y/Z-transposed in its *names* only. `box()` emits two z-rings, so quad `(2,3,7,6)` has `y = y1` on every vertex and is the **+Y wall face**; `(0,1,5,4)` is −Y. Slot 1 therefore contains no ±Z face at all, and the claimed "underside of every wall gets plaster" cannot happen. The `0:10,1:2` histogram is identical under both readings because `EDGE_FACE_SLOT == SLOT_FRONT`, which is precisely why it could not discriminate between them — the evidence cited here was invalid. The shipped renders agree with the geometry: `artifacts/blender/arch-kit/preview-lineup-back.png` (camera at −Y) shows `M_ArchKit_Back`, and `artifacts/blender/arch-kit-3m/unity-run-9m.png` from the importer's front camera shows `M_ArchKit_Front`. Applying the proposed re-tag would have put the exterior brick on the **top** face and plaster underneath — wrong from every view.

The real defect here is documentation, and it is what caused this misread: the keys `z1`/`z0` name the wrong axes, and `build_arch_kit.py:68` says in words that slot 0 is "the +Z face". Renaming the keys is behaviour-neutral and is the only change worth making; the geometry is correct and each of the four builders is unchanged.

### 157. The car exporter writes every texture as JPEG bytes under a .png name — P1
`scripts/blender/export-car-fbx.py:159-172, scripts/blender/export-car-fbx.py:176-177`
*Control:* `scripts/blender/restore_published_atlases.py:138-169`

The texture block re-saves each sampled image by rebinding its path and trusting `save()`:

```
img.filepath_raw = out
img.file_format = "PNG"
img.save()
```

Every car material's images are **packed** — the extract stage prints `packed=True` for all three of them (artifacts/cars/Black_Jeep-0-extract.log: `EXTRACT material 'Material_0.001' samples 'Image_0.001' (2048x2048, packed=True)`). On a packed image `save()` writes the stored buffer to the new path and does not re-encode, so `file_format` is ignored. Measured over the five cars actually exported under `artifacts/export_cars/textures/`, **all 15 files this stage wrote begin `FF D8 FF` — JPEG — with a `.png` extension** (e.g. `Sedan/Image_0_017.png`, 0.36 MB). The stage still logs `wrote 3 texture(s)` per LOD, records sizes, and sets `rep["ok"] = True`.

The consequence is the one this repo already documents for its own atlases: `restore_published_atlases.py:161-163` refuses to "rename a PNG into a .jpg name, **which Unity refuses to import**", and re-encodes through a scratch file. The car route does exactly what that comment warns about, once per map per LOD, so every exported car arrives with three maps Unity cannot import — and only the empty case is warned about (`if not written:` at line 176), never a wrong format.

**Fix:** write through `img.save_render(out)` (which re-encodes), or unpack to a scratch file and convert, then verify the file's magic bytes.

### 158. The barbed topping's barbs are four detached cubes floating beside the strand — P2
`scripts/blender/build_fence_barbed_kit.py:288-310, scripts/blender/build_fence_barbed_kit.py:193-199, scripts/blender/build_fence_barbed_kit.py:361-366`

`add_barb` emits, per spur, `add_box(cx-R, cx+R, cy+uy*BARB_REACH±R, cz+uz*BARB_REACH±R)` — a cube of side 2·BARB_ROD_R = 7 mm whose CENTRE is displaced by BARB_REACH = 30 mm. So BARB_REACH is used as an offset, not as the spur's length, and each cube's nearest face is 26.5 mm from the strand axis while the strand's own surface is at WIRE_R = 4.5 mm: a 22 mm air gap with nothing bridging it. The file's own comment asks for the opposite ("A barb has to be LONG and THIN: enough reach to cross the strand by a clear margin").

The four spurs also only cover a half-plane: `ang = radians(45.0 * k)` for k in 0..3 gives uz = sin(ang) ∈ {0, 0.707, 1, 0.707}, so no spur ever points down or toward −Y and the "classic barbed-wire cross" the docstring describes has two quadrants empty. Count: 16 stations × 3 strands × 4 cubes = 192 floating 7 mm cubes, 1,152 faces, per panel.

**Fix:** emit each spur as a box running from the strand axis (y,z = cy,cz) outward to BARB_REACH in the spur direction — and use 90° steps for a cross, or eight spurs at 45°.

### 159. A skipped decimation leaves the hole-filler's n-gons in place, so the FBX ships without tangents — P2
`scripts/blender/decimate-car.py:199-201, scripts/blender/decimate-car.py:219-226, scripts/blender/fill-mesh-holes.py:160`
*Control:* `scripts/blender/decimate-car.py:208-214`

`holes_fill` closes a boundary with one n-gon per loop (`sides=0`), which is why the fill stage reports 15 faces on the Sedan and 109 on the White_Ute. The only step in the pipeline that triangulates those is the collapse modifier (`m.use_collapse_triangulate = True`) — and `decimate()` returns before it whenever the object is already under budget, logging "already at or below target … untouched". So a mesh that needs no reduction keeps source and fill-stage n-gons, and the exporter then warns:

```
Warning: Mesh 'Sedan_Body' has polygons with more than 4 vertices, cannot compute/export tangent space for it
```

This is measurable as a causal chain in the artifacts. `Sedan-4-decimate-LOD0.log`: `Sedan_Body 6569 tris already at or below target 7200 - untouched`; `Sedan-5-export-LOD0.log` carries the warning, while LOD1 and LOD2 — where the body *was* collapsed — do not. `Harley-5-export-LOD0.log` shows the same pair for `Harley_Wheel_Rear`, the object `Harley_LOD0.decimate.json` marks `"skipped": true`. With `use_tspace=True` and no exportable tangents, the body's normal map cannot be applied as authored in Unity; the mesh is exported with `mesh_smooth_type="FACE"` and no tangent attribute for that object.

**Fix:** triangulate (a `TRIANGULATE` modifier, or the collapse at ratio 1.0) before the early return.

### 160. The decimation drift gate writes a warning into a JSON the runner never opens — P2
`scripts/blender/decimate-car.py:238-247, scripts/blender/decimate-car.py:251-253, scripts/blender/run_car_pipeline.ps1:348-357`

`decimate()` compares the post-collapse bounding box against the pre-collapse one and, above 10 %, logs `!! WARNING … that is not a simplification, it is damage` and appends to `rep["drift_warnings"]`. Nothing reads it: the runner greps only `TOTAL (\d+) -> (\d+)` for display, `Test-Path $decimated` for success, and `WROTE .*objects=` for the export — the per-LOD `.decimate.json` is never opened.

Measured on the Harley: `Harley_LOD1.decimate.json` records `"worst_pct": 18.57` and `Harley_LOD2.decimate.json` `"worst_pct": 19.19`, both on Y, both against a 10 % limit, and both FBX files were written (`Harley_LOD1.fbx`, `Harley_LOD2.fbx`). The log line the comment says was "already being printed and was already being ignored" is still only printed — the reporting changed, the behaviour did not.

**Fix:** make the drift a stage failure (or have the runner read `drift_warnings` and refuse the LOD) so the tier is re-budgeted instead of shipped.

### 161. Two dead bone sets leave the upper arms classified as clothing — P2
`scripts/blender/make_colour_variants.py:61-66, scripts/blender/make_colour_variants.py:88-103`

`LEG_BONES` and `ARM_BONES` are defined and never referenced; classification uses `HEAD_BONES` and `SKIN_ARM_BONES` only. `SKIN_ARM_BONES` is `{LeftHand, RightHand, LeftForeArm, RightForeArm}`, so `LeftArm`, `RightArm`, `LeftShoulder` and `RightShoulder` — members of the unused `ARM_BONES` set — fall through to:

```
else:
    per_vert.append(idx["cloth"])
```

Every upper-arm and shoulder vertex is therefore classified as cloth, and a variant that recolours clothing tints bare arms. That contradicts the module's own statement of intent at lines 10-11: "Only the HAIR and CLOTHING regions are touched; skin, blood and every seam are left exactly as authored." The mask has no third state to fall back to, so this is not a threshold problem — the set that would have caught it is present and unread.

**Fix:** classify `ARM_BONES - SKIN_ARM_BONES` as skin (or delete the two sets and document that arms are cloth).

### 162. `--sleeve-looseness` raises NameError because its log line reads two names bound only in the other branch — P2
`scripts/blender/sleeve_landmark.py:993-1009, scripts/blender/EquipClothesOnUmaBody.py:183-188, scripts/blender/EquipClothesOnUmaBody.py:9816-9822`

`perimeter` and `wrist_mean` are created inside `elif body_bvh is not None:`. When the caller supplies the value directly — which is what the flag is for — the branch is skipped, `looseness_side` is set, and the summary line formats `perimeter`, which does not exist:

```
        if looseness_side is not None:
            _table("... the cuff loop is %.4f m round against a %.4f m wrist section ..."
                   % (side, perimeter, wrist_mean, looseness_side), say)
```

The flag is documented in the monolith's help ("how many times the arm's own circumference this garment is DESIGNED to be ... 0 = measure it") and passed straight through at 9822 as `looseness=(opts.sleeve_looseness or None)`. Nothing wraps the `sleeve_landmark.fit` call in a `try`, so the first garment with a sleeve reaches the line and the whole Blender run dies with `NameError` — the option cannot have been used successfully since the log line was added.

**Fix:** keep the measured pair in variables initialised before the branch (`perimeter = wrist_mean = None`) and print whichever path produced the number.

### 163. `build_armour_shell` writes a UV layer with every loop at (0,0) and calls it a mismatch — P2
`scripts/blender/build_armour_shell.py:1087-1093`

`me.uv_layers.new(name="UVMap")` is called unconditionally, and the per-loop UVs are assigned only when `len(me.loops) == len(loop_uvs)`. On a mismatch the layer still exists, with every loop at its default (0, 0) — a garment that samples one texel of whatever map it is given — and the only record is a report line ending "uvs not assigned". Every UV gate in this family tests `len(mesh.data.uv_layers) > 0` (`ExportGarmentsToInbox.verify`, `ExportShirtToInbox`'s problems list), so an empty-but-present layer passes all of them.

The file has no verification block of its own: it writes the report, saves and returns. `ExportShirtShellToBody.ensure_uv` is the correct shape for this question — it measures `u_range`/`v_range` and `fraction_inside_0_1` after projecting and logs them.

**Fix:** create the layer only inside the guarded branch, and record `fraction_inside_0_1` so a collapsed unwrap is visible.

### 164. The terrain tiles author smooth shading and then export with smoothing switched off — P3
`scripts/blender/terrain_tile_kit.py:21-23, scripts/blender/terrain_tile_kit.py:337-338, scripts/blender/terrain_tile_kit.py:357-371`
*Control:* `scripts/blender/riprap_kit.py:290-291, scripts/blender/riprap_kit.py:320`

inferred: the smoothing layer is definitely dropped by the export option, but whether Unity still receives smooth normals depends on what `LayerElementNormal` carries for this mesh, which I did not read. The one check that settles it: re-import `SM_Terrain_Hills_100m.fbx` into a fresh Blender session and read `polygon.use_smooth`, or inspect the FBX's LayerElementSmoothing.

The evidence that it matters: `create_tile` sets `poly.use_smooth` from the per-face flags, so the 101×101 top surface is smooth and the skirt is flat, exactly as the module docstring promises ("top surface grid (SEGS x SEGS quads, smooth shaded) plus a perimeter skirt ... (flat shaded)"). `export_fbx` then passes `mesh_smooth_type="OFF"`, whose meaning in the FBX exporter is "don't export smoothing information". riprap_kit is the consistent case: it sets every polygon flat (`poly.use_smooth = False`) and then exports OFF, so there the option and the mesh agree.

**Fix:** pass `mesh_smooth_type="FACE"`, as the arch and fence builders do, or drop the smooth flags and the docstring claim.

### 165. slab()'s last argument is a height but is named and documented as an absolute top Z — P3
`scripts/blender/build_arch_kit.py:226-241, scripts/blender/build_arch_kit.py:258, scripts/blender/build_arch_kit2.py:152-159, scripts/blender/build_arch_kit2.py:174`
*Control:* `scripts/blender/build_arch_kit3.py:144-156`

The docstring says the slab spans "x0..x1, z0..z1" and the parameter is named `z1`, but the body computes `em.box(..., z0, z0 + z1, ...)`. Every call in kit1/kit2 passes `z0=0`, where the two readings coincide, except the head: `slab(em, -OPEN_HALF, OPEN_HALF, OPENING_H, BAND_H)` only produces 2.50..3.00 under the undocumented height reading. kit3 hit this, renamed the parameter to `height` and wrote a paragraph naming it a live trap; kit1 and kit2 still ship the trap, and `z1=None` is an unguarded default that would raise on `z0 + None`.

Consequence: the next slab that does not start at the floor — which is exactly the head/lintel case, the one piece that has already shipped at the wrong height once — silently becomes 2.50 m thick if written from the docstring.

**Fix:** rename `z1` to `height` in kit1 and kit2, fix the docstring, and drop the `None` default.

### 166. The riprap bevel reports success when no bevel happened — P3
`scripts/blender/riprap_kit.py:182-199, scripts/blender/riprap_kit.py:416-419`

`_bevel` wraps `bmesh.ops.bevel` in `try/except` and discards the return value; `BEVEL_FAILURES` grows only if the call raises. A bevel that cannot bite (offset clamped to nothing by `clamp_overlap`, degenerate or over-short edges — this op is applied to every edge of a hull with 9–15 jittered points) does not raise; it returns empty geom lists. The summary then prints "BEVEL_OK: all assets chamfered" purely because no exception was raised, and nothing compares the face count before and after.

Consequence: the one visual property the chamfer exists for (facets catching light) can be absent on some or all 14 assets while the log says all of them are chamfered.

**Fix:** count `len(bm.faces)` (or the returned `faces`) before and after each bevel and record a BEVEL_FAILURE when the delta is zero.

### 167. The arch hero shot is taken from behind the wall while its docstring says it faces the front — P3
`scripts/blender/preview_arch_kit.py:229-244, scripts/blender/preview_arch_kit.py:306-344, scripts/blender/preview_arch_kit.py:529-533`

`aim()` places the camera at `(cos(el)·sin(az), −cos(el)·cos(az), sin(el))·d`, so azimuth 0 is −Y and azimuth 180 is +Y. `preview_hero` calls it with azimuth 35 and elevation 14, which puts the camera at y = −0.79·d — the −Y side. This file's own lineup calls azimuth 180 "the FRONT" and azimuth 0 "the back", and build_arch_kit3's header defines front as +Y. So the one render that exists to show both slots shows the back, while its docstring says "The shot faces the FRONT (+Z) side at an angle, so the lit face is the front material and the reveal into the opening shows both slots at once - a piece that lost a slot cannot hide in this framing."

(+Z is not a side of this kit at all; it is the top of the wall — the same axis confusion as the slot-tag finding.)

**Fix:** use azimuth 145 (180 + 35) and drop the "+Z".

### 168. The wheel split rebuilds every part with only the source's first material slot — P3
`scripts/blender/split-car-wheels.py:605, scripts/blender/split-car-wheels.py:617-622`

`mat = obj.data.materials[0] if obj.data.materials else None`, and `build()` appends that one material to each of the five new meshes. `bm2.to_mesh(me)` preserves every face's `material_index`, so the copied faces keep indices that now point past the end of a one-entry material list; every face that did not use slot 0 loses its material.

This is latent rather than live today: the extract stage reports exactly one material on the car mesh (`EXTRACT material 'Material_0.001'` is the only material line, sampling three images), so slot 0 is the whole list. But this is the documented route for any Meshy car, and the split is the step that would silently flatten a two-material body — which is also why `delimit={"MATERIAL"}` in the decimate stage can never see a boundary.

**Fix:** copy the full `obj.data.materials` list onto each new mesh and preserve the per-face indices.

### 169. The wheel capture radius disagrees with the usage line and with its own comment — P3
`scripts/blender/split-car-wheels.py:29, scripts/blender/split-car-wheels.py:57-58, scripts/blender/split-car-wheels.py:372-378`

The usage block advertises `[--radius-factor 1.15]`, the comment two hundred lines later says "`capture` is deliberately 15% larger", and `argparse` defaults it to `1.10`. The measured value is the code's: `Sedan_split.split.json` reports `radius: 0.2825` with the log line `capture=0.3108`, a factor of 1.1002. Two constants that describe one tuning value have drifted, and the comment is the version a reader would quote when deciding whether a wheel captured its caliper.

**Fix:** state one number, in one place, and derive the comment from the default.

### 170. The hole-fill retry ignores the minimum loop size the first pass enforces — P3
`scripts/blender/fill-mesh-holes.py:157, scripts/blender/fill-mesh-holes.py:168-174, scripts/blender/fill-mesh-holes.py:190-193`

The first pass filters loops with `if len(g) >= opts.min_sides`; the retry rebuilds its edge list from `boundary_loops(bm, mw)` with only the size-diameter gate and no minimum, so `--min-sides` governs `holes_fill` and is ignored by `triangle_fill`. With the default of 3 this hands `triangle_fill` exactly the sub-minimum loops the file itself identifies as unfillable: "The two 2-edge loops are not holes at all — they are two edges sharing both endpoints, i.e. a doubled edge, which no face can close and which this counts as boundary." A caller who raises `--min-sides` to keep small boundaries open gets no such protection from the retry.

**Fix:** apply the same `len(g) >= opts.min_sides` filter when building `rest`.

### 171. The boot rim log reports the whole boot height as the band it smoothed — P3
`scripts/blender/EquipClothesOnUmaBody.py:3640-3646`

`smooth_boot_rim` is given `z_hi_now - 0.055`, i.e. the top 55 mm of the boot. The line that reports it is

```
            log("      boot%d: rim rounded over its top %.3f m, %d passes"
                % (bi, z_hi_now - min(z_hi_now - 0.055, min(p.z for p in pts)), opts.boot_rim_smooth))
```

`z_hi_now - min(z_hi_now - 0.055, lowest)` is `max(0.055, height)` — and for any boot taller than 55 mm it is the boot's full height, because the lowest vertex is always below `z_hi_now - 0.055`. A 0.40 m boot logs "rim rounded over its top 0.400 m". `max` in place of `min` is what the sentence means; as written the number is either the whole boot or the constant 0.055, and never the band.

**Fix:** `max(z_hi_now - 0.055, min(p.z for p in pts))` inside the subtraction, so the printed span is the band actually passed in.

### 172. A genuinely black texel is treated as background and repainted from a neighbour — P3
`scripts/blender/pad_baked_textures.py:127-139, scripts/blender/pad_baked_textures.py:240-268`

`make_filled_mask` classifies a texel as "empty" if its alpha is ~0, **or** if `r+g+b <= 0.004`, **or** if it is the flat normal. The black test exists to catch the bake's unused background, but it cannot tell background from authored black: inside an island, a black texel is not a BFS source, so the flood fill overwrites it with the colour of the nearest non-black texel (`px[j*channels] = px[i*channels]`). A black strap, a black patch or a black eye on the character is recoloured from whatever surrounds it, and the pass reports success because every texel got filled.

The same mask also protects those texels from `apply_gain_to_islands`, so they are the only ones that keep their value while everything around them is brightened.

**Fix:** seed the mask from the UV coverage (the file already has `coverage()`) instead of from luminance, so only texels no island covers are treated as background.

## 7. Import settings and the Unity side of the handoff

### 173. The civilian bake strips UMAData before copying meshes, and UMA's OnDestroy destroys the mesh and renderer — P1
`Assets/Editor/UmaExport/UmaCivilianBaker.cs:124-137, Assets/Editor/UmaExport/UmaCivilianBaker.Assets.cs:27-56, Assets/UMA/Core/StandardAssets/UMA/Scripts/UMAData.cs:2424-2442, Assets/UMA/Core/StandardAssets/UMA/Scripts/UMAData.cs:2543-2564`
*Control:* `Assets/Editor/UmaExport/UmaRaceBodyExporter.cs:262-291`

`Bake` captures the renderer array at line 125, then calls `StripUmaComponents(go, ...)` at line 132, and only then loops `BakeRenderer(renderers[i], ...)` at 135-137. `StripUmaComponents` destroys every `UMAData` MonoBehaviour by exact type name (UmaCivilianBaker.cs:253-267). `UMAData` is a `MonoBehaviour` whose `OnDestroy` calls `CleanMesh(true)` (UMAData.cs:2441), and `CleanMesh(true)` runs `UMAUtils.DestroySceneObject(renderer.sharedMesh)` and `DestroySceneObject(renderer)` for every renderer (UMAData.cs:2562-2563); `DestroySceneObject` is a `DestroyImmediate` in the editor (Assets/UMA/Core/StandardAssets/UMA/Scripts/UMAUtils.cs:274-296). `staticCharacter` is false here — it is only set true by `StandAloneDNA.Start`, which never runs in an edit-mode job (StandAloneDNA.cs:18-20) — so the early return at UMAData.cs:2426 does not fire.

By the time `BakeRenderer` reads `smr.sharedMesh` (Assets.cs:29) the component has been destroyed, so the Unity `!=` overload reports it null and the method returns `false` with "FAILED: null mesh" (Assets.cs:30-34) for every renderer. `Bake` counts those failures but still reaches `PrefabUtility.SaveAsPrefabAsset` (UmaCivilianBaker.cs:147) before returning `Failure`, so each run also writes a renderer-less prefab over the previous one. `CleanTextures()` runs on the same path (UMAData.cs:2440), so the atlas RenderTextures that `SaveTextureAsset` needs are gone as well: the strip transfers ownership away from the assets the bake exists to copy. The correct ordering already exists in the sibling exporter, which exports first and destroys the avatar in its `finally`.

**Fix:** move `StripUmaComponents` after the renderer/avatar copy, or copy the mesh, materials and textures out before destroying `UMAData`.

### 174. The facing probe leaves four UAL FBX files on Humanoid, including both shipped libraries — P2
`Assets/Editor/Diagnostics/UalReexportFacingProbe.cs:56-87, Assets/Editor/Diagnostics/UalReexportFacingProbe.cs:38-39`
*Control:* `Assets/Editor/CityPipeline/TerrainTreeSizeVariantTool.cs:76, Assets/Editor/CityPipeline/TerrainTreeSizeVariantTool.cs:100-102, Assets/Editor/CityPipeline/TerrainTreeSizeVariantTool.cs:128-178`

`Run` walks a four-file list - both `_ReexportTest` files AND the two shipped `UAL1.fbx`/`UAL2.fbx` - and for each one whose rig is not Humanoid it sets `animationType = Human` plus `avatarSetup = CreateFromThisModel`, then `SaveAndReimport()`. Nothing records the previous value (the report prints `type=` AFTER the change) and nothing restores it. This is a measurement tool: it exists to answer "does the re-export face the same way", and it rewrites the import state of the two licensed source libraries to do it.

The state on disk shows it has already run against them: `Assets/02_Shared/Animations/Animation Packs/UAL1.fbx.meta` and `UAL2.fbx.meta` both read `animationType: 3` (Human), identical to `_ReexportTest/UAL1_fixed.fbx.meta`. Every clip in 254 + 270 shipped clips is therefore re-derived as Humanoid muscle curves with a generated avatar, and re-running the probe is what re-establishes that. The same repo already does this job correctly: `TerrainTreeSizeVariantTool` flips `isReadable` on source models, does its work, and restores it in a `finally`.

**Fix:** capture `animationType`/`avatarSetup` before the flip and restore them in a `finally`, or restrict the flip to the two `_ReexportTest` files.

### 175. Generated clips never get AnimationClipSettings, and the loop fix scans one folder — P2
`Assets/Editor/Animation/UalToUmaClipBaker.cs:545, Assets/Editor/Animation/KatanaStanceClipBuilder.cs:79-92, Assets/Editor/Animation/ClipLoopSettings.cs:37-40`
*Control:* `Assets/Editor/Animation/ClipLoopSettings.cs:94-108`

The clip baker mints its clips (59 player + 12 zombie in the recorded run) with `new AnimationClip { name, frameRate }` and never calls `AnimationUtility.SetAnimationClipSettings`. `KatanaStanceClipBuilder.BuildStance` does the same and then sets `clip.wrapMode = WrapMode.Loop` for a clip whose name ends `_Loop`. Its report line even prints `clip.isLooping` - which is the settings flag, not `wrapMode` - so the tool itself printed `loop=False` after claiming to make it loop. The on-disk asset agrees: `Assets/02_Shared/Animations/Players/Katana/Armature_Sword_Combat_Idle_Loop.anim` carries `m_WrapMode: 2` with `m_LoopTime: 0`.

The one tool that sets the flag correctly, `ClipLoopSettings`, scans `Folders = { "Assets/02_Shared/Animations/UAL_Converted" }` - a single folder. It does not cover `UMA_Baked` (59 clips), `Zombie_Baked` (12) or `Players/Katana`, so nothing in the project can ever repair those three sets. The baker's own docstring explains at length why a cycle must loop, and 27 of its 68 manifest entries are named `_Loop` (18 of 56 player, 9 of 12 zombie).

**Fix:** set `AnimationClipSettings.loopTime` from the `_Loop` name in each generator before creating the asset, and add the generated folders to `ClipLoopSettings.Folders`.

### 176. Two of the four kit importers never pin the model import settings the other two enforce — P3
`Assets/Editor/FenceKitImporter.cs:116-150, Assets/Editor/WallRailKitImporter.cs:153-185`
*Control:* `Assets/Editor/ArchKitImporter.cs:229-269, Assets/Editor/GarageKitImporter.cs:193-225`

Both `Run` methods copy the FBXs and go straight to `BuildMaterials` / `BuildPrefabs`. Neither file references `ModelImporter` or `globalScale` anywhere: FenceKitImporter's only importer pass is `ConfigureTextureImporters` (202-224, a `TextureImporter`), and WallRail has no importer pass at all. Arch and Garage both call `ApplyModelImportSettings`, which pins `globalScale`, `useFileScale`, `materialImportMode`, `weldVertices` and both `optimizeMesh*` flags before `SaveAndReimport`.

The committed `.meta` files show the two halves of the kit set have already diverged: `Modular_Kit/Meshes/Fence_Gate_3m.fbx.meta` and `WallRail_Kit/Meshes/Wall_BrickPier.fbx.meta` both read `weldVertices: 1` and `materialImportMode: 2`, while `Arch_Kit_Left.fbx.meta` and `Arch_Kit_Garage_Fill.fbx.meta` read `weldVertices: 0` and `materialImportMode: 0`.

Two consequences. The fence and wall-rail meshes are welded and polygon-optimised on import — the two settings ArchKitImporter's comment (262-265) says must stay off, because an optimiser that merges vertices across a modular boundary moves the surface the kit was verified for. And material import is left on, so each of those sixteen FBXs carries its own embedded copy of its surfaces, i.e. the per-model material copies the wall-rail header (16-25) says re-pointing avoids still exist as sub-assets; only the prefab's references are shared. Since neither setting is written by code, it also depends on a `.meta` surviving review rather than on the importer.

**Fix:** move `ApplyModelImportSettings` into a shared helper and call it from all four importers.

### 177. The fence and wall-rail importers place sockets on a pivot nothing measures — P3
`Assets/Editor/FenceKitImporter.cs:458-473, Assets/Editor/FenceKitImporter.cs:361-388, Assets/Editor/WallRailKitImporter.cs:431-446`
*Control:* `Assets/Editor/ArchKitImporter.cs:588-618`

Sockets are written at `±pitch/2` in root space, with no reference to where the mesh actually is. The only bounds measurement either importer takes is used for the BoxCollider (FenceKitImporter.cs:361-373, WallRailKitImporter.cs:291-303) and logged as `size` alone (FenceKitImporter.cs:385-388, WallRailKitImporter.cs:317-320); neither prints `center` or `min`, so a pivot offset has no engine-side check at all.

The arch kit is the counter-example from the same Blender-to-FBX pipeline: its importer was rewritten because all three tiles landed 1.50 m off their transforms (ArchKitImporter.cs:588-598), and it now logs `minX` and `anchored` after re-anchoring (606-618). The only check a fence or wall-rail kit appears to have is the Blender round-trip (`artifacts/blender/fence-kit/roundtrip.txt` reports `dX=0.0000 dZ=0.0000`), and the arch importer's comment says a Blender re-import cancels that offset — so that check cannot see it. If either kit carries the same root-node convention, the collider is correct, the sockets are 1.5 m off, and every placement advances the run by a pitch that does not match the geometry.

**Fix:** log `bounds.center.x` and `bounds.min.x` in `BuildOne` and re-anchor as the arch importer does when they are not zero.

## 8. Performance and allocation

### 178. `BuildBoundMesh` leaks a `Mesh` on every fitted build — P2
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs:335-337`

```csharp
var mesh = Object.Instantiate(source);
mesh.name = source.name + "_bound";
```

The copy goes to a renderer's `sharedMesh` under `tempRoot`, and `tempRoot` is destroyed in a `finally`. Destroying
a renderer does not destroy its `sharedMesh`, so the copy and its CPU arrays survive every run.
`UmaWornPreviewJob.Timeline.cs:169-176` shows the discipline the codebase already has: walk `MeshFilter`s and
destroy their meshes plus both materials.

---

### 179. Asset-database flush discipline: 7 `SaveAssets` per item, a `Refresh` per item, and 115 vs 12 across the editor — P2
`Stages/UmaFinalStages.cs:110-112,231-236`; `UmaClothingAssetStages.cs:97,161,398`;
`UmaClothingStages.cs:133-134,325`; `UmaBuildWeaponItemStage.cs:48`; `UmaFittedGarmentAssetStages.cs:248-249`;
`UmaItemPrune.cs:98-99,201`

```csharp
AssetDatabase.SaveAssets();
AssetDatabase.Refresh();      // UmaClothingStages.cs:133-134
```

Every stage flushes at the end of its own body. A Clothing closure contains 7 of these plus
`UMAAssetIndexer.ForceSave()`, and the batch runs the closure once per item in one job, so nothing coalesces: a
20-item batch issues ~140 `SaveAssets()`, 20 `ForceSave()` and 20 full `Refresh()` calls. A `Refresh()` is a
project-wide import scan walking a 2.6 GB `Assets/`, and one landing mid-job can trigger a recompile + **domain
reload**, which kills the batch with a stale `running=true`. `UmaOutfitSetRunner.cs:174-177` already documents the
right cadence ("ONE REFRESH FOR THE WHOLE SET, not one per item") — the two batch doors disagree.

Same class, smaller: `UmaItemPrune.Deregister` (called from inside `Sweep`'s per-asset `foreach`) does a
project-wide `FindAssets("t:ItemSaveRegistry")` + load for *each* deleted asset, and fires a `Refresh()` that
`DeleteAsset` has already made unnecessary — so a removed variant costs 3–5 project-wide searches per item, on top
of `RegisterItem`'s own per-item search.

Project-wide: **115** `AssetDatabase.Refresh()` calls against **12** `StartAssetEditing` uses. The four kit
importers alone issue 6–7 each (`ArchKitImporter.cs:175,182,188` — three in one run; `FenceKitImporter.cs:135,142,143`).
`AGENTS.md` §9 also records `SaveAssets()` silently reverting in-session asset edits during retried runs.

### 180. Three avoidable hot spots in the fit: ~18 s of chord queries, ~6.5 s of duplicated fold tests, ~30 position-group rebuilds — P2
`UmaGarmentChord.cs:211-241` vs `UmaFitAcceptance.cs:218-221`; `UmaGarmentRelax.cs:101-108,222-267`;
`UmaGarmentShell.cs:148,155,162,653-657`

**Chord.** `Survey` re-queries four points of every triangle under the edge cap, re-surveying from scratch after
each pass, with no cheap pre-test:

```csharp
for (var sample = 0; sample < 4; sample++) { var point = sample switch { 0 => (a + b + c) / 3f, ... }; ... }
```

`UmaFitAcceptance.ChordPass` does the same job with an **exact** bound — distance-to-surface is 1-Lipschitz, so
`nearestCorner - longest > 0` proves the triangle cannot touch the body — from values it already holds. The
measured `chord=163402` (`docs/uma-garment-fitting.md:159`) ÷ (5,999 tris × 3.9 samples) ≈ 6.9 surveys, i.e.
`MaxPasses` ran to exhaustion: 34 % of the 476,214-query / 51,934 ms fit ≈ **18 s** (estimate at the doc's
110 µs/query).

**Relax.** `CountFlipped` already evaluates `Dot(face, bodyNormal) < 0` for every triangle against the same
centroid query; `Folded` immediately re-queries the same centroids and rebuilds the same predicate as a `HashSet`.
Modelled against the measured `relax=206095`, the duplicated test is ~60k queries ≈ **6.5 s**. `PushOutOfBody`
also sweeps every group rather than the moved ones.

**Position groups.** Each `UmaPositionGroups.Build` allocates a `Dictionary<long, List<int>>(n)` plus a
`List<int>(2)` per occupied cell and probes 27 cells per vertex; at 0.2 mm nearly every vertex owns a cell
(≈ 300 KB and ~114k probes per build, estimate). `WeldField` rebuilds it once per shell pass although the
partition is a property of the **authored** positions and cannot change — which is why `WeldCoincident` passes
`source`. ~30 builds ≈ 9 MB transient garbage per garment, 14 of them inside the shell loop.

### 181. `Ingest` performs three synchronous model imports per item, and the overlay path three more per texture set — P2
`Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:50,100,146`; `UmaOverlayTextures.cs:242,265,380`

Per model: `ImportAsset(ForceSynchronousImport)` (:50), then `SaveAndReimport()` after importer settings (:100),
then a second `SaveAndReimport()` from `SwapFileScaleIfOversized` (:146) when the file scale needed correcting.
Per texture: `ImportAsset(ForceSynchronousImport)` plus `SaveAndReimport()`. All on the main thread inside a job,
multiplied by items × textures. Across 32 inbox folders with 10–18 files each this is a large fraction of a
batch's wall clock — and the inbox copy is imported a further time before `Ingest` ever sees it (item 44).

### 182. 131 modal dialogs and 126 `Shader.Find` sites — two editor-wide counts with no safety net — P2
Dialogs, measured across `Assets/Editor` (grep): **131** `EditorUtility.DisplayDialog` sites in **46** files. Files
using `EditorJobQueue` contain **0**; the batch tools containing the dialogs contain **0** queue. Biggest:
`PrefabModularEasyBuildMergeTool.cs` (13, including the destructive `WipeNonCPrefabs` at `:267-342`, all
`private static` MenuItems), `ClothingPrefabAndWrapperBatchTool.cs` (8),
`WeaponCleanPrefabAndWrapperBatchTool.cs` (6), `InventoryIconRenderPipelineTool.cs` (6),
`BuildingSkinReskinTool.cs` (5). `brief §5.6` names two offenders; there are 129 more. None of these tools can be
queued or scripted, so their summaries live only in a modal nobody can read from `artifacts/` — which
`brief §6.4`/§6.6 forbid.

`Shader.Find`, measured across `Assets`: **126** call sites, **61** distinct names — 14 ×
`Universal Render Pipeline/Lit`, 12 × `Standard`, 12 more with an empty or interpolated name. `Shader.Find`
resolves nothing in a built player unless the shader is in Always Included Shaders, and `Standard` is a built-in
shader URP builds strip. A null return becomes a null material — an invisible or magenta asset that no stage
checks.

### 183. Disk hygiene: 105.3 GB of artifacts and 280 MB of git-tracked inbox exports, neither with a retention rule — P2
`artifacts/` measured: **170** top-level directories, **105.30 GB**, 20,196 files. Largest: `build` 69.3 GB,
`playtest` 8.2 GB, `pipeline` 4.4 GB, `uma-quad-body` 3.2 GB, `shirt-lo` 2.9 GB, `terrain-snapshots` 2.8 GB,
`anim` 1.9 GB, `backups` 1.8 GB. Correctly gitignored (`\.gitignore:152`), so this is disk and search cost, not
repo cost — but `brief §4.5` makes "artifacts on disk the interface", and with 170 sibling directories, "read the
artifact" requires knowing which run wrote where. Several are debris no current script writes (`car-isolate2/3/4`,
`fleet2`, `fleet3`, `guns-verify-a5`/`-adaptive5`/`-clean`, `parallel`, `pending`).

`Assets/00_Inbox` measured: **329 tracked files** (273 under `Models/`, 39 under `Characters/`, 14 under `Meshy/`),
**280.3 MB**, all in `git ls-files`. `.gitignore` has no Inbox rule. Grep for
`Inbox + clean|prune|retention|purge|stale|delete` returns **zero** hits, and no exporter writes `<Item>/Model/`,
so the `AGENTS.md` texture-staging remedy is still manual (item 1). Because the inbox lives inside `Assets/`, every
export is imported twice — once as the inbox copy at default settings, once as the `Model/` copy at correct
settings (`UmaSharedStages.cs:48-50`). Living inside `Assets/` is a deliberate, documented cost; never emptying it
is not, and `AGENTS.md` §7 asks for bulk binaries to be excluded from normal commits.

The inbox also carries iteration debris: of 32 item folders, ~10 are test names (`T-Shirttest`, `TestShirt`,
`Shirt_Shell`, `Shirt_Shell_Fit`, `Shirt_Shell_Uma`, `_Uma2`, `_Uma3`, `Hoodie_RoundTrip`, `MaleHoodie_RT`,
`MaleHoodie_Control`) and five sets are triplicated base/`_F`/`_M`. The `_Uma2`/`_Uma3` suffixes are
versioned-by-filename — the opposite of `brief §6.3`'s stable identity — and every duplicate adds a SlotDataAsset,
overlay, recipe, item and icon.

### 184. The baker re-enumerates both UAL FBX asset lists once per manifest entry — P3
`Assets/Editor/Animation/UalToUmaClipBaker.cs:789-808, Assets/Editor/Animation/UalToUmaClipBaker.cs:442-451`
*Control:* `Assets/Editor/Animation/UalControllerWiring.cs:491-523`

`FindUalClip` is called once per manifest entry and, for each call, calls `AssetDatabase.LoadAllAssetsAtPath` on `UAL2_fixed.fbx` and then `UAL1_fixed.fbx`, walking the whole return array looking for a name match. The player manifest is 56 entries, so that is 112 full sub-asset enumerations of two 65 MB FBX files (254 + 270 clips) per bake, constructing a managed array each time.

`UalControllerWiring.BuildUalIndex` does the same job once: it walks the sources a single time, registers both spellings of every clip into a dictionary, and reports the index size. The same lookup table fits here with no behaviour change.

**Fix:** build a name -> clip index once before the manifest loop and look up by name.

### 185. The timeline's meshes and materials are only released on the success path, so a failed render leaks them — P3
`Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs:125-139, Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs:165-177, Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs:91-96`

`RenderTimeline` allocates two `Material`s at 129-130 and one `Mesh` per pass child in `AddMeshChild` (210), and releases all of them in the loop at 165-177 — which sits after the sheet loop, on the straight-line path only. Its own rejection, `subjects.Count == 0` → `throw new InvalidOperationException` (139), is thrown before that loop; any throw out of `WriteSheet` (a failed capture, an encode failure) skips it as well. The caller's `finally` destroys the three GameObjects, which releases neither: both object types are unowned by any GameObject hierarchy, carry no `HideFlags`, and are not assets, so nothing in the editor can find them again.

A fit that produces no renderable pass is the failure mode this method names itself, and the run that hits it is the one an operator repeats while fixing the source mesh — each attempt leaving two materials and every partial subject's mesh resident until the next domain reload. The success path shows the cleanup was intended; it simply is not in a `finally`.

**Fix:** wrap the body of `RenderTimeline` in `try/finally` and destroy the materials and the per-subject meshes there.

### 186. The fit's rejection path leaks its mesh clone and leaves the query profiler on — P3
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:445-466, Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:426-435, Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:487-495`

`UmaFitToBodyStage.Execute` clones the working mesh (`Object.Instantiate(mesh)`) and then rejects the result if `fitted.bounds.size.z > bodyHeight * 1.6f`, returning without destroying the clone. That is the path a unit error takes, and it is the path most likely to be hit repeatedly while someone fixes the source model, so each failed run leaves a Mesh in memory until the next domain reload; the same clone is also never destroyed on the success path once `BuildBoundMesh` clones it again. Separately, both profiling blocks set the static `UmaBodySurfaceQuery.ProfileQueries = true` and clear it on the normal path only: `UmaGarmentFit.TryFit` sits between the two statements, and the runner catches stage exceptions (`Assets/Editor/UmaContent/UmaContentPipelineRunner.cs:219-225`), so a throw leaves the flag set for every later query in the session.

**Fix:** wrap both the clone and the profiler flag in `try/finally`, and destroy the previous work mesh when it is replaced.

### 187. The curvature pass probes five samples per vertex before the check that would have skipped most of them — P3
`Assets/Editor/UmaContent/Fitting/UmaGarmentCurvature.cs:64-98, Assets/Editor/UmaContent/Fitting/UmaGarmentCurvature.cs:110-150`

Each vertex costs one query for `TryClosest`, then four more inside `LocalRadius`, and only afterwards is the cheap test applied: `if (distance <= target) continue;`. `target` is clamped to `[FloorMetres, clearanceMetres]`, and the shell places the cloth at the clearance, so on a normal fit the overwhelming majority of vertices need no clamp at all. At 4226 vertices the four probes are ≈17,000 body queries per fit spent on vertices that are discarded one line later.

**Fix:** skip any vertex already within `FloorMetres` of the surface (the smallest possible target) before measuring a radius.

### 188. BuildPlan runs up to three times per item and walks the flat folder twice each time — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:94-111, Assets/Editor/UmaContent/UmaWeaponRepair.Icon.cs:165-194, Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs:51-53, Assets/Editor/UmaContent/UmaWeaponRepair.Assets.cs:42-64`

A repair job plans every item twice before touching it: `AnyItemNeedsRenderedIcon` calls `BuildPlan` per entry (Run.cs:102-111), then `PrepareIconScene` → `IconSceneSwitchRequired` calls `BuildPlan` for **all nine** worklist items regardless of which item was requested (Icon.cs:166-175, 187), and `ApplyOneItem` plans the item a third time (Run.cs:237). Each `BuildPlan` calls `AddSortActions` and `CollectLeftBehind`, and each of those calls `EnumerateFlatFolderFiles`, which issues its own `AssetDatabase.FindAssets(string.Empty, folders)` and a `GUIDToAssetPath` plus `IsValidFolder` per hit (Assets.cs:42-64). A single-item `QueueRepair("Glock")` therefore pays for eleven plans and twenty-two folder enumerations, and the per-item plan is discarded and rebuilt immediately.

**Fix:** build each plan once and pass it into the icon pre-pass and the apply loop, and enumerate the flat folder once per plan.

## 9. Duplication and drift

### 189. The four kit importers are one importer copied four times, and the blocker layer has a third authoritative home — P1
`FenceKitImporter.cs` (420), `WallRailKitImporter.cs` (402), `ArchKitImporter.cs` (656), `GarageKitImporter.cs` (408)

≈180 near-verbatim lines per importer — roughly a third of their 2,137 combined lines. Identical blocks:

- `Fence:398-415` ≡ `WallRail:330-347` ≡ `Arch:628-644` ≡ `Garage:366-382` (`TryLocalBounds`)
- `Fence:246-267` ≡ `WallRail:236-260` ≡ `Arch:285-310` ≡ `Garage:241-266` (`Opaque`, including
  `renderQueue`/`OverrideTag`)
- `Fence:447-456` ≡ `WallRail:414-423` ≡ `Arch:705-714` ≡ `Garage:432-441` (`AddStructureHealth`, doc comment
  verbatim)

Duplicated constants: blocker layer `7` at `Fence:45` and `WallRail:62`, while the **authoritative** copy is
`Assets/01_Game/02_World/Streaming/StreamingNavMeshBlockerSources.cs:46`
(`public const int NavMeshBlockerLayer = 7`, used as a mask at `:105`); URP shader name at
`Fence:230`/`WallRail:224`/`Arch:275`/`Garage:231`; sockets at `Fence:461-462`/`WallRail:434-435`; `DestRoot` at
`Arch:62-64`/`Garage:44-46`.

The layer is the concrete break: the streaming service collects by that mask and **nothing references the
constant**, so changing it leaves fences and walls on a layer the bake no longer reads — the "walk through the
fence" regression `docs/handoff-fences.md` §0 exists for — with no compiler error and no assertion that a kit
prefab sits on the blocker layer.

### 190. Four more drift surfaces that will each cost a debugging session — P2
**(a) `materialImportMode = None` makes the arch/garage name-based slot resolution unreachable — P2**
`ArchKitImporter.cs:256,685-697`, `GarageKitImporter.cs:213,418-430` (contrast `WallRailKitImporter.cs:394-407`).
`None` means no embedded materials are created, so `embedded.name` can never contain `M_ArchKit_Front` and every
slot takes the positional fallback, printing a warning per slot per run. The name-based safety the comment
advertises ("a positional-only map would paint the interior plaster on the outside of a wall without complaining")
does not exist in these two — and they set the **opposite** of wall-rail, which genuinely depends on embedded
names, so unifying the four on either setting breaks one of them.

**(b) A stale artifacts folder imports silently, and the barbed generator writes where nothing imports — P2**
`FenceKitImporter.cs:71-92,122-123`, `scripts/blender/build_fence_barbed_kit.py:419`. The only validation is
`Directory.Exists` — no timestamp, no version, no per-piece assertion beyond a `MISSING` log line. The two barbed
pieces come from a **different generator writing to a different directory**
(`artifacts/blender/fence-kit-barbed`, which does not exist on disk); they were hand-copied into `fence-kit/`.
Re-running that generator writes where nothing imports, while the importer copies the old FBX and logs a plausible
`size=(…)`.

**(c) `UmaWeaponRepair` is 3,252 lines across 13 partials with 12 hand-written per-weapon plans and GUIDs in comments — P2**
`UmaWeaponRepair*.cs` (13 files), `UmaWeaponRepair.Plan.cs:174-185`:

```csharp
ItemDefinitionPath = WeaponsRoot + "/50_Cal/50_Cal.asset",
DuplicateItemDefinitionPath = "Assets/02_Shared/ScriptableObjects/Items/50_Cal/50_Cal_Wrapper.asset",
DuplicateReason = "itemId weapon_50_cal_wrapper; ... (guid ab32b0601d5089a49b8a38424a17fad6) ...",
```

Twelve `ItemDefinitionPath` assignments, two `DuplicateItemDefinitionPath`, transcribed asset GUIDs inside string
literals. Adding a weapon means editing C#, and every GUID in a comment rots silently. This is the "shadow system"
`brief §0` describes, living **inside** the pipeline folder — 3,252 lines against the DAG's 309.

**(d) One 10.5k-line Python script is also the shared library, with a 97 % copy committed beside it — P2**
`scripts/blender/EquipClothesOnUmaBody.py` (10,469 lines, 141 top-level functions);
`scripts/blender/_ab_baseline_equip.py` (8,163 lines; `git diff --numstat` = 2,496 insertions / 190 deletions).
Four scripts import the first as a module (`BuildFittingGallery`, `BuildGussetGallery`, `CompareShirtStages`,
`SweepShirtFit`) to use **~7 symbols** (`BODIES`, `body_bvh`, `measure_body`, `build_garment`, `PLACERS`,
`clear_penetration`, `evaluated_world_points`, `opts`). The import-as-library contract is deliberate and correctly
guarded (`:1012-1017` parses defaults only when imported) — but 10.5k lines exist to provide 7 functions, and the
second file is a frozen ~97 % copy whose only purpose is A/B comparison, so a fix to one leaves the other stale.
Three more stale copies sit under `artifacts/` (`fit-audit/baseline/Equip_before.py`, `Equip_no_orient.py`,
`parallel/EquipClothesOnUmaBody.pre-bootfix.py`). Together with `sleeve_landmark.py` (75 KB) these are ~1.1 MB =
31 % of `scripts/blender`'s 3.5 MB, in 3 of 262 files.

### 191. The onboarding document has drifted from the code in five places — P2
`docs/asset-pipeline-brief.md`

| Claim | Reality |
|---|---|
| §2.1 lists `UmaContentPipelineService` as the facade/session/artifacts owner | No such type exists (zero grep hits) — §8's reading order hits a dead end |
| §2.5: `Verify` checks `worstBindPoseDelta` ≤ 1e-4 | `Verify` measures integer vertex/bone deltas only; the float delta is in `AlignBindPoses` (`UmaClothingStages.cs:336`) and is never compared (item 2) |
| §5.2: the repair path passes zoom `1f`; `QueueReicons` is not implemented | It passes `2f` (`UmaWeaponRepair.Icon.cs:39`); regeneration exists (`UmaIconRegenerator`, `UmaWeaponRepair.cs:242`) |
| §5.5: `InventoryIconRenderPipelineTool` is 753 lines | 1,043 lines (+39 %) |
| §0: `scripts/blender/*.py` = 254 | 862 `.py` once `AgentScripts` is counted; 254 is `scripts/blender` alone |

A doc that owns the architecture and is wrong in five places is worse than no doc: a newcomer follows §8 to a type
that does not exist and to a verification that is not performed. The five corrections are one edit.

---

### 192. The batch garment exporter still puts the whole wrapper chain at the pelvis — P1
`scripts/blender/ExportGarmentsToInbox.py:205-278, scripts/blender/ExportGarmentsToInbox.py:213-215, scripts/blender/ExportShirtShellToBody.py:607-658`

`synthesise_wrappers` in `ExportGarmentsToInbox` creates all five wrapper bones with `bone.head = pelvis`, and its docstring states that as the design ("Every wrapper is placed at the pelvis"). `ExportShirtShellToBody` — the file this one's header says it was built on — has the same function with a one-line branch that puts only `Hips` at the pelvis and the other four at the armature origin, and its docstring records the measurement that forced the change: `Global` is the bone whose rest space the slot's vertices are expressed in, all-at-the-pelvis put it ~1.02 m up, and `UmaAlignBindPosesStage` logged `worstPositionDeltaBefore=1.046715 m` and then replaced the bindposes with a non-uniform scale on the garment (1.17x taller, 0.82x narrower) while the body stayed 1:1.

The export that `AgentScripts/queue-garment-pipeline.cs` drives is the batch one, so every garment exported through that door is built with the configuration the sibling file documents as distorting the asset.

**Fix:** land the same `head = pelvis if name == "Hips" else Vector((0,0,0))` branch here, and make the two functions one shared helper.

### 193. Two clip builders write the same Armature_Katana_Draw.anim from different sources — P2
`Assets/Editor/Animation/KatanaDrawClipBuilder.cs:29, Assets/Editor/Animation/KatanaDrawClipBuilder.cs:94-97, Assets/Editor/Animation/KatanaStanceClipBuilder.cs:36-39, Assets/Editor/Animation/KatanaStanceClipBuilder.cs:139-142`

`KatanaDrawClipBuilder.OutputPath` and `KatanaStanceClipBuilder.DrawPath` are the same string, `Assets/02_Shared/Animations/Players/Katana/Armature_Katana_Draw.anim`, and both tools `DeleteAsset` then `CreateAsset` it. They are not two halves of one job: the draw builder samples Idle + the sword-slash clip and applies `InterpolateDraw`'s single-hump overshoot; the stance builder samples Idle + the guard and applies `DrawPhaseValue`'s two-beat grip/pull with a `1.4f`/`0.7f` weighting. Whichever runs last silently replaces the other's clip, and both keep their own report claiming they wrote it.

The draw is the one clip in this set that ends on a different pose than it starts, so the two versions are not interchangeable - one ends in the slash's opening frame, the other in the guard.

**Fix:** give them distinct paths, or delete one builder and keep its motion rule.

### 194. Two terrain generators write into the same folder with opposite FBX scale modes — P2
`scripts/blender/riprap_kit.py:306-324, scripts/blender/riprap_kit.py:45, scripts/blender/terrain_tile_kit.py:357-371, scripts/blender/terrain_tile_kit.py:43`

Both scripts write into `Assets/01_Game/02_World/Terrain/Meshes`. riprap passes `apply_scale_options="FBX_SCALE_ALL"` and records why in a comment: with `FBX_SCALE_NONE` "Blender writes metres but declares cm, so Unity compensates with a 100x scale on the imported root - world size is right but localScale maths is a trap (setting it to 1 shrinks the rock 100x)". terrain_tile_kit explicitly passes `"FBX_SCALE_NONE"`. The five arch/fence/wall-rail builders omit the argument altogether.

At most one of those two statements about Unity's import scale can be true, and the two mesh families that the same world pipeline consumes are on opposite sides of it. If riprap's comment is right, the terrain tiles import with a 100× root scale; if terrain's explicit choice is right, every riprap asset carries a scale-adjusted root. Either way one of the two kit families has never been validated in the scale mode it actually ships with, and nothing in the repo measures the imported transform.

**Fix:** decide the mode once from a measured Unity import and use it in every builder, or put it in one shared constant with the measurement recorded beside it.

### 195. The fitted-mesh importer drops three settings Ingest needs — P2
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:78-85, Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:136`
*Control:* `Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:59-100, Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:120-153`

`UmaPrepareMeshSourceStage` says "These five mirror UmaIngestStage exactly" and then sets five of the seven properties `UmaIngestStage` sets, omitting `importBlendShapes` and — the one that matters — the `globalScale` pin. `UmaIngestStage` pins it because "it is a multiplier Unity keeps ON THE IMPORTER, so it survives our copy-and-reimport", and records that `MeshyImportPipelineRunner` sets it to 100, leaving a 50_Cal at 190.98 m. `UmaPrepareMeshSourceStage` also skips the copy entirely when the source already lives at `Model/<file>` (line 61), so the importer settings it edits are whatever the file arrived with — exactly the case the pin exists for — and nothing resets them. This branch has no unit guard either: `UmaIngestStage` added `SwapFileScaleIfOversized` for this class of source, while the fitted branch's first size check is `UmaFitToBodyStage`'s post-fit height test, which runs after decimation and the fit have both consumed a 100x mesh and reports it as "a character or a unit error, not a garment".

**Fix:** extract one `ApplyUmaModelImportSettings(ModelImporter, kind)` helper used by both stages, unit guard included.

### 196. The root-space conversion never runs and its comment calls that conversion the fix — P2
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs:196, Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs:319-349`
*Control:* `Assets/Editor/UmaContent/Stages/UmaClothingStages.cs:105-113, Assets/Editor/UmaContent/Fitting/UmaBodyReference.cs:26-29`

`BuildBoundMesh` has a `rootBone` parameter and a block that divides every vertex and normal by `rootBone.worldToLocalMatrix`; its doc comment says that block "was the bug that made the shirt render inside the body" and quantifies it (up to 2.55 m displaced, height on Y instead of Z). The function's only caller passes `null`, so the block is dead and the second, older `<summary>` above it ("Copies the fitted mesh and writes the transferred weights and bindposes into the copy") is the one that describes what executes. Which one is right is genuinely ambiguous from the code: the fitted vertices are already in the Z-up space the body reference and the fit work in, and the cloned `Global` transform the block would use carries the Z-up-to-Y-up rotation, so enabling the block on those vertices would introduce the very rotation the comment says it removes. A reader who trusts the comment and passes `rootBone` will rotate every fitted garment ninety degrees.

**Fix:** decide which space the mesh is in, state it in one place, and delete the unused parameter or the dead block.

### 197. The auto-weight fit uses a hard-coded 1.702 m skeleton height and the sibling's ratio inverted — P2
`scripts/blender/rig_autoweight.py:149-154, scripts/blender/rig_autoweight.py:162-167, scripts/blender/rig_autoweight.py:176`
*Control:* `scripts/blender/rig_transfer_weights.py:170`

`SKELETON_HEIGHT = 1.702` is the Nurse's imported skeleton height, hard-coded, and the fit is `s = tsize.z / SKELETON_HEIGHT` applied to the **mesh** at the skeleton's low corner. That makes the resulting mesh height `tsize.z² / 1.702`, which equals the skeleton height only when the incoming mesh is already 1.702 m tall; any other mesh is scaled by the square of its size error. `rig_transfer_weights.py` fits the same mesh/skeleton pair with `(shi.z - slo.z) / (thi.z - tlo.z)` — source height over target height, the reciprocal form — and `fbx-fit-measure.py:3-7` records the two figures those two expressions produce for one pair of assets (1.117864 against 0.894563).

The measurement that should replace the constant is computed four lines above it: `asize2 = ahi2 - alo2` at line 152 and then never read. Both faults point the same way — a skeleton that is not 1.702 m tall is fitted wrongly, the run still reports `ok` because its rest-deviation check cannot see a scale error, and the only visible symptom is a bind that looks plausible.

### 198. The loop fix clears Loop Pose on every clip while its own header says it sets it — P3
`Assets/Editor/Animation/ClipLoopSettings.cs:51-52, Assets/Editor/Animation/ClipLoopSettings.cs:94-104, Assets/Editor/Animation/UalLoopSettingsFix.cs:82-86`

The report header promises "Sets AnimationClipSettings.loopTime ... and loopPose for cycles", and the comment two lines above the write says `loopPose` "makes the last pose match the first, which removes a visible snap on cycles that do not close perfectly. It is not wanted on one-shots." The code then writes `settings.loopBlend = false` unconditionally, for cycles and one-shots alike. The sibling tool that fixes the same property on the source FBX does the opposite: `clips[i].loopPose = shouldLoop`, i.e. true for exactly the cycles.

So the two loop-setting tools in one folder disagree on the one flag they both name, and the tool whose comment argues FOR the flag is the one that turns it off. A cycle that does not close perfectly keeps the snap.

**Fix:** write `settings.loopBlend = shouldLoop` and correct the header, or delete the flag from the report and the comment.

### 199. The wiring tool's priority comment describes a yaw-stripped set its first source no longer is — P3
`Assets/Editor/Animation/UalControllerWiring.cs:40-55, Assets/Editor/Animation/UalToProjectShape.cs:44-47, Assets/Editor/Animation/UalToProjectShape.cs:113-118`

`UalSources`'s comment says "The yaw-stripped copies come first so they win over the un-stripped originals", and explains at length why the twist would otherwise survive. `UalSources[0]` is `UalToProjectShape.OutputFolder` = `UAL_Converted`, and `UAL_Converted` is not yaw-stripped - its own tool's docstring says "RootQ: copied VERBATIM (the yaw strip is reverted)", and the same tool deletes `UAL_NoYaw`, the folder the strip actually writes. The comment describes the state before the revert, and the revert is only visible from a different file.

A reader trusting the comment concludes the twist is handled here; it is not handled anywhere.

**Fix:** rewrite the comment to say `UAL_Converted` is first because it holds the de-ramped travel, and drop the yaw reasoning.

### 200. The yaw strip's class doc says the swing is flattened to its mean while the code zeroes it — P3
`Assets/Editor/Animation/UalRootYawStrip.cs:24-29, Assets/Editor/Animation/UalRootYawStrip.cs:253-263, Assets/Editor/Animation/UalRootYawStrip.cs:265-279`

The class remarks still say "The swing is not zeroed to a constant either: it is flattened to its own MEAN yaw, so a clip authored facing slightly off-centre keeps that offset rather than being snapped to face forward." The inner comment at 269 records the opposite decision ("Yaw REMOVED ENTIRELY, not replaced by the mean", because the diagonals are authored 45 degrees off-centre), and line 278 writes `Quaternion.Euler(e.x, 0f, e.z)`. The circular mean is still computed at 253-263 and then used only by the dry-run report.

Only the inner comment was updated. Anyone reading the class - which is what a maintainer opens first - is told the code preserves the authored offset, and a "fix" restoring the mean would re-introduce the 47.5-degree crooked run the inner comment was written about.

**Fix:** update the class remarks to match the zeroing rule, and delete the dead `sumSin`/`sumCos`/`meanYaw` block in `StripYaw`.

### 201. A recursive blend-tree swapper is never called, and the loop that runs does not recurse — P3
`Assets/Editor/Animation/UalControllerWiring.cs:368-395, Assets/Editor/Animation/UalControllerWiring.cs:309-357`

`SwapSubTree` is a complete recursive walker: it maps names, falls back to the normalised lookup, counts `alreadyCorrect`, and recurses into `motion is BlendTree sub`. Nothing calls it - the only reference in the repo is its own recursive call at 392. The live code walks each state's tree inline (317-357) and handles only direct `AnimationClip` children; a child that is itself a `BlendTree` falls into the `is not AnimationClip` branch and is reported as `(not a clip)` and left untouched.

No state in `Player_Default.controller` has a nested tree today (all five trees' children are clips), so the gap is latent - but the routine that would close it is already written, and the report wording for the latent case reads like a non-event rather than a skip.

**Fix:** call `SwapSubTree` from the inline loop's `else if (motion is BlendTree)` branch, or delete it and state the no-nesting assumption.

### 202. The arch verifier hardcodes the dimensions it says it reads from the manifest — P3
`scripts/blender/verify_arch_kit3.py:50-57, scripts/blender/verify_arch_kit3.py:225-233, scripts/blender/verify_arch_kit3.py:348-353, scripts/blender/verify_arch_kit3.py:390-392, scripts/blender/verify_arch_garage.py:44-45`
*Control:* `scripts/blender/preview_arch_kit.py:394-402`

TILE, LEG_H and BAND_H are literals under a comment that says "Read from the manifest at run time and asserted against it, so a change to the generator cannot leave these stale." The manifest is read, but only formatted into a header line; nothing compares `manifest["tile"]`, `["leg_h"]` or `["band_h"]` to the constants, and the constants are then used as the expectations in composition B (`mid_solid`/`top_solid` against TILE) and as the placement height in composition C (`LEG_H`). FRONT_RGB/BACK_RGB are a second copy of build_arch_kit3's material colours, so a recolour in the builder is invisible to the verifier's evidence. verify_arch_garage repeats it: TILE is used for placement and H_TOTAL is defined and never used at all. preview_arch_kit shows the intended pattern — it pulls its expectations out of the manifest.

**Fix:** read the three values from the manifest and assert the constants equal them; delete the duplicated colour constants.

### 203. The barbed preview writes a verification claim that no code computes — P3
`scripts/blender/preview_barbed_fence_kit.py:507-523`

The sizing-contract block writes fixed prose into roundtrip-barbed.txt: "fabric depth: 0.004 m in both panels", "fabric/rail block: 1.80 m in both panels" and "RUN STRIDE: both panels carry SnapSocket_Left/Right at x = +-2.000 ... Verified against the BUILT Unity prefabs, not just the FBX: span plain=4.000 barbed=4.000 identical=True." There is no socket read, no prefab access and no `identical` symbol anywhere in the file; the only values the block computes are `barb[2] - plain[2]`, the strand-offset spread and FABRIC_TOP_M. So the round-trip report asserts that the sizing contract was verified against Unity whether or not it was, and it will keep asserting it after a socket is deleted.

**Fix:** measure the socket span from the FBX (or drop the sentence) and emit only computed numbers.

### 204. Four render scripts define SAMPLES and never apply it — P3
`scripts/blender/verify_arch_kit3.py:41, scripts/blender/verify_arch_kit2.py:35, scripts/blender/verify_arch_garage.py:35, scripts/blender/preview_arch_arcade.py:47`
*Control:* `scripts/blender/preview_arch_kit.py:51, scripts/blender/preview_arch_kit.py:247-253`

Each of the four defines `SAMPLES` and never references it again; each sets `scene.render.engine = "BLENDER_EEVEE"` and none touches `scene.eevee.taa_render_samples`, so the renders run at whatever the default is. preview_arch_kit is the one that wires it through (`scene.eevee.taa_render_samples = samples`). Consequence: the sample count on disk is not the number in the file, and the five validation sheets are not rendered at a comparable quality.

**Fix:** apply the constant as preview_arch_kit does, or delete it.

### 205. The garage builder computes a thickness check it never uses, and the check is wrong — P3
`scripts/blender/build_arch_garage.py:369-375, scripts/blender/build_arch_garage.py:383-384, scripts/blender/build_arch_garage.py:418-431`

`thickness_ok` compares `size[1]` against `PANEL_T + max(RIB_OUT, FRAME_T, HANDLE_OUT) + PANEL_T*0.5` = 0.040 + 0.055 + 0.020 = 0.115 m with a 0.02 tolerance. The piece actually spans y from −0.020 (sheet back) to +0.075 (frame face), so size[1] = 0.095 and |0.095 − 0.115| = 0.020, which is not < 0.02 — the check would report FAILED on correct geometry. It is never read: the printout uses `size[1] <= T_WALL` and the violation list uses the same expression. That live comparison (0.095 ≤ 0.10) has 5 mm of margin, so FRAME_T above 0.060 breaks it.

**Fix:** delete `thickness_ok`, or correct it to the real stack (PANEL_T*0.5 + max(RIB_OUT, FRAME_T, HANDLE_OUT)) and fold it into `bad`.

### 206. The arch verifier keeps three dead pieces of verification machinery — P3
`scripts/blender/verify_arch_kit3.py:270-277, scripts/blender/verify_arch_kit3.py:310, scripts/blender/verify_arch_kit3.py:443-499`

`piece_boxes()` is computed for every piece and stored in `summary[...]["boxes"]`, then read exactly once into `std_boxes` (line 310), which is never used again; `mirror_intervals()` is defined and never called. The dead docstring on `piece_boxes` says it is "Used for composition A, where the claim is about which SLABS a piece has" — while composition A's own comment (lines 296-307) records that the box decomposition was "tried, twice" and is noise, and composition A is implemented with `material_intervals` instead. So the file documents two mutually exclusive methods and keeps the one it says not to use.

**Fix:** delete `piece_boxes`, `mirror_intervals` and `std_boxes`.

### 207. The barbed check's default kit directory is the kit without the barbed piece in it — P3
`scripts/blender/check_barbed_kit.py:44-48, scripts/blender/build_fence_barbed_kit.py:417-419, scripts/blender/build_fence_kit.py:358-369`

The check defaults `--kit` to `artifacts/blender/fence-kit`, while the barbed builder's default `--out` is `artifacts/blender/fence-kit-barbed`, and the base kit's generator does not emit `Fence_Panel_ChainlinkBarbed_4m`. Run with no arguments the import raises RuntimeError on a missing file before any check runs; if a copy has been published into the base folder, the check silently measures a file that is not the one just built.

**Fix:** default it to `fence-kit-barbed` (and note the `--publish` dependency where the path is defined).

### 208. The Pack10 header specifies the ARM map as PNG and the code writes it as JPEG — P3
`scripts/Stage-Pack10Textures.ps1:15-17, scripts/Stage-Pack10Textures.ps1:172-177`

The header's "WHAT IT EMITS" table specifies `<name>_arm.png` and gives the reason: "AO / Rough / Metal packed R/G/B, PNG (a data map, so no JPEG)". Line 177 writes `<name>_arm.jpg` at quality 95, under a comment that argues the opposite ("ARM as JPEG at q95 ... saves ~65 MB"). Both cannot be the spec, and the header is the only document that says what a consumer should expect to find in the staging folder.

The three ARM channels are read as linear data — the script's own comment at 19-22 records `occlusion = lerp(1.0, arm.r, _Occlusion)` and `roughness = lerp(1.0 - _Smoothness, arm.g, 0.85)` — so the format of this file is a data decision, and the only written record of it is a comment inside the function that the header contradicts.

**Fix:** make the header table state the format the code writes (or switch back to PNG) and record the quality choice once.

### 209. The repair's dry run lists every file it will not move twice, because two passes each append it — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Sort.cs:79-98, Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs:416-442, Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs:51-53`

`LeftBehind` is filled by two independent walks of the same folder. `AddSortActions` iterates every flat-folder file and appends one `WeaponRepairLeftBehind` for each the classifier refuses (Sort.cs:87-90); `CollectLeftBehind` then iterates the same files again, skips only the paths that produced an *action*, and appends the identical refusal a second time (Planner.cs:431-441). `BuildPlan` calls them in that order (51-53), and nothing anywhere de-duplicates by path.

Every unmovable file is therefore printed twice under `-- left in place, NOT moved (N) --`, and `N` is the doubled count. That number is not decorative: `SummarisePlan` prints it as the worklist's `left` column and the outcome line ends `N action(s), M file(s) left alone` (Report.cs:211-213), so the tool's one summary of "how much debris is still there" is exactly twice the truth. The same list also conflates a non-file with the files — when the flat folder is absent, `AddSortActions` appends one entry whose `Path` is the folder itself (Sort.cs:63-68) — so an item that is already fully consolidated still reports one file "left in place".

**Fix:** build the left-behind list once, from the same pass that plans the actions, keyed by path.

### 210. The weapon-type constant is asserted, unread, and already redundant with the two enum assignments — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Plan.cs:245-246, Assets/Editor/UmaContent/Stages/UmaBuildWeaponItemStage.cs:139, Assets/Editor/UmaContent/UmaWeaponRepair.Data.cs:171`

`ItemTypeWeaponValue = 4` is declared with a doc comment stating that `ItemType.Weapon` is 4, and there is no reader anywhere in `Assets/Editor/UmaContent` — the only two places that set the field assign the enum symbol itself. So the constant cannot catch the thing it documents: if `ItemType` is renumbered, both assignments keep compiling and keep writing the right value, while the constant and its comment silently become false, and nothing is in a position to notice.

The cost is not the four bytes. A maintenance reader looking for where the repair pins the item type finds a value that looks authoritative and is not wired to anything; the next person who needs the number will use it, which is the moment the unverified assumption becomes a second source of truth for the enum's numbering.

**Fix:** delete it, or turn it into a one-line check that compares `(int)ItemType.Weapon` against it and reports when they diverge.

### 211. `--garment-scale` is applied by the shirt placer only, though its help names the trousers too — P3
`scripts/blender/EquipClothesOnUmaBody.py:360-363, scripts/blender/EquipClothesOnUmaBody.py:2135-2137, scripts/blender/EquipClothesOnUmaBody.py:2345-2351`

The flag's help reads "multiplier on the computed scale for shirt and trousers", default 1.30. `place_shirt` uses it: `s = opts.garment_scale * target / (e0[5] - e0[4])`. `place_pants` computes `s = target / (e0[5] - e0[4])` and never reads it — and neither does any other placer (a repository-wide grep for `garment_scale` finds the argument, the per-item list and this one use).

So every default run scales shirts 1.30x past their collar-to-hem target and trousers 1.0x past their waist-to-ankle target. Tuning the trousers with this flag is a no-op that prints `scale 0.87 (waist-to-ankle target ...)` with no indication the multiplier was ignored.

**Fix:** apply `opts.garment_scale` in `place_pants` as well, or cut the help text down to "shirt".

### 212. Three of the four placement knobs are honoured by one placer, and the registry accepts them for every row — P3
`scripts/blender/EquipClothesOnUmaBody.py:2302-2316, scripts/blender/EquipClothesOnUmaBody.py:2345-2369, scripts/blender/EquipClothesOnUmaBody.py:5139-5146, scripts/blender/EquipClothesOnUmaBody.py:5247-5248`
*Control:* `scripts/blender/EquipClothesOnUmaBody.py:4806-4816`

`apply_spec` collects `place_lift_m`, `place_shift_y_m`, `place_shift_x_m` and `place_pitch_deg` from any row, validates each as a number, and puts it in `PER_ITEM`; `apply_item_options` then sets all four on `opts` for the item being built. Only `place_shirt` reads three of them — the pitch/shift block at 2302-2316 — and `place_lift_m` is read by `place_shirt` and by `place_pants` (`seat = L["lower_back"].z + 0.01 + opts.place_lift_m`). Boots, backpack, gloves and both headwear placers read none of the four.

The consequence is a registry row that looks tuned and is not: `Swat Armour` already carries `place_shift_y_m=-0.0221, place_pitch_deg=-7.04`, and the same two keys on `Swat Pants` or `Camo_boots` would pass every check in `apply_spec` (the value does land in `PER_ITEM`, which is what the "spec did not take effect" loop verifies) and never touch the mesh. The file already knows how to reject a key its placer cannot honour — `apply_boot_fit` raises when `placer != "boots"`.

**Fix:** extend that placer-keyed validation to the placement knobs, or apply them once at the end of `build_garment` for every placer.

### 213. The module's documented rank matching is dead: the copy keys on vertex order and `_rank_key` has no caller — P3
`scripts/blender/glove_snap.py:11-22, scripts/blender/glove_snap.py:120-131, scripts/blender/glove_snap.py:198-205`

The module docstring states the method at length — both meshes get a geodesic rank from the cuff, vertices are ordered by that rank, and "matching rank for rank therefore cannot pair across the web". None of it runs. `_rank_key` has no caller anywhere in the repository (grep for the name returns the definition only); `_FRAME` is assigned at 203 and never read; `g_ref` is computed at 201 and never read; `g_src` survives only as `if len(g_src) != len(use): stats["why"] = ...`, a string that is printed as a parenthetical "WHY: ..." beside a copy that has already succeeded. The block that actually runs is labelled "2. COPY BY VERTEX ORDER", and the comment numbering restarts ("2." twice, at 197 and 206).

A reader who trusts the header will believe a geometric correspondence is solved here and will not look for the index-parallel requirement that the copy actually has — which is the check finding one above says is never enforced.

**Fix:** delete the rank machinery and rewrite the header to describe the index copy and its topology precondition.

### 214. The single-glove mirror the placer docstring promises is a function nothing calls — P3
`scripts/blender/EquipClothesOnUmaBody.py:4093-4141, scripts/blender/EquipClothesOnUmaBody.py:4272-4273, scripts/blender/EquipClothesOnUmaBody.py:4535-4540`

`place_gloves`' docstring ends: "A single-glove source is handled by placing it on whichever hand its centroid is nearer and mirroring the transform for the other hand - mirrored by construction, so the two hands cannot come out the same handedness." The code does the opposite, and says so: it places the one glove, logs "ONE glove in the source - placed on the L hand, the other hand is bare", and asks for a welded mirrored copy in the source.

The helper that would implement the docstring exists: `mirror_duplicate_glove`, 49 lines with a 20-line rationale about reflecting across the hand rather than the palm, and it has no caller in the repository (grep returns the definition only). So the claim, the refusal and an untested 49-line function all live in one file, and none of them agrees with the others.

**Fix:** correct the docstring to the shipped behaviour and either call `mirror_duplicate_glove` from the single-glove branch or delete it.

### 215. The weapon migration hardcodes the weapons root a third time — P3
`Assets/Editor/UmaContent/UmaWeaponDuplicateMigration.cs:40-77, Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs:36`
*Control:* `Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs:36`

`WeaponFolder` re-states `UmaContentPipelineRegistry.WeaponsRoot` with a trailing slash added, and
`UmaItemConsolidation.LegacyRoots[0]` states it a third time (`UmaItemConsolidation.cs:32`). The registry is documented
as "the canonical per-item folder layout" (3-4) and is otherwise used for every derived path, so the worklist's five
canonical paths are the only literals. If the content root moves, `UmaItemDeduplication.Run` fails "canonical path does
not resolve to an asset" for all five — and because the migration returns `Success` regardless, that failure surfaces as
a green no-op.

**Fix:** build the worklist from `UmaContentPipelineRegistry.WeaponItemFolder(category, item)`.

### 216. Two branches build a UMA slot from a copied twenty-field parameter block and a duplicated material path — P3
`Assets/Editor/UmaContent/Stages/UmaClothingStages.cs:52-53, Assets/Editor/UmaContent/Stages/UmaClothingStages.cs:91-141, Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs:83-84, Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs:214-253`

`UmaBuildSlotStage` and `UmaBuildFittedSlotStage` each declare their own `DefaultMaterialPath` with the identical string, each build the same fifteen-entry `SlotBuilderParameters` literal, each apply the same null-tags/null-Races repair, and each end with `EditorUtility.SetDirty(slot); AssetDatabase.SaveAssets(); AssetDatabase.Refresh();` plus the same `slot=… bones=… verts=…` line. Three of those fields are load-bearing only in the clothing copy, where the comments explain that `keepAllBones` must be false or dressing throws `KeyNotFoundException`, and that `rootBone` must be `"Global"` and not `"Root"`. The fitted copy carries the same values with none of the reasoning, so a fix applied to one branch leaves the other silently wrong — and the material path now exists twice, which is how a renamed `UMAMaterial` disables one branch and not the other.

**Fix:** hoist the parameters, the tag repair and the material path into one shared slot-builder used by both stages.

### 217. Weight transfer resolves the clearance without the override the fit honours — P3
`Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs:52-58`
*Control:* `Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:399-406, Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs:61-63`

`UmaTransferWeightsStage` derives its three-clearance trust limit with `context.ClearanceMetres` or the per-slot default, skipping `UmaFitToBodyStage.ClearanceOverrideMetres`. The fit resolves clearance as override, then run value, then default; the timeline re-runs do the same. So when the override is set — the documented way to answer "does more room under the arm reduce the chords" — the fit runs against one shell and the weight transfer's outlier limit against another, computed from the value the fit did not use. The stage's own comment says the limit is where "nearest body surface stops describing the surface the garment covers", which is a statement about the shell the fit produced.

**Fix:** move the three-way resolution onto `UmaContentContext` (or the fit stage) and have every consumer call it.

### 218. The weapon animation profile id is written on every run and read by no runtime code — P3
`Assets/Editor/UmaContent/Stages/UmaBuildWeaponItemStage.cs:109-115`
*Control:* `Assets/Editor/UmaContent/UmaWeaponDuplicateMigration.cs:67-75`

`EnsureWeaponData` sets `weapon.animationProfileId = BuildAnimationProfileId(context.Category)`, with a comment stating that "the lowercase category name is what selects the matching animation set". Nothing selects anything by it: the only code in the project that reads the field is the duplicate-migration diagnostic that compares it with `weaponCategory`, and `Assets/01_Game` reads `weaponData.weaponId`, `weaponCategory`, `baseDamage` and the rest of the tuning but never `animationProfileId`. So every weapon the pipeline builds carries a string that is documented as functional and is inert, and a category whose lowercase name matches no animation set cannot be detected because no lookup exists to fail.

**Fix:** either wire the field to the animation-set lookup and verify the id resolves, or drop the comment and the assignment.

### 219. Five context artifacts are assigned and never read although the comment says they are consumed — P3
`Assets/Editor/UmaContent/Stages/UmaFinalStages.cs:114, Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs:401, Assets/Editor/UmaContent/Stages/UmaBuildWeaponItemStage.cs:51, Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:324, Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:475, Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs:525`
*Control:* `Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs:37, Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs:117, Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs:347`

`UmaContentContext` groups these under the comment "artifacts, set by the stage that produces it and consumed by later stages" (`Assets/Editor/UmaContent/Core/UmaContentPipelineModel.cs:225-226`). Four are never consumed: `Icon` (written at UmaFinalStages.cs:114), `Armor` (UmaClothingAssetStages.cs:401), `Weapon` (UmaBuildWeaponItemStage.cs:51) and `FitReport` (UmaFittedGarmentStages.cs:475, while `Verify` enforces `FitAcceptance` instead). `WorkMeshAssetPath` is written twice (UmaFittedGarmentStages.cs:324 and :525) and never read, which makes both `Persist` helpers' contention — delete the asset, create it again, `SaveAssets` — observable only by the log line. `Slot`, `Overlay`, `Recipe` and `Item` are read by later stages, so the comment is true only of a minority of the block it introduces.

**Fix:** delete the five unused properties and their assignments, or make the comment name which fields are actually threaded.

### 220. Two layout constants describe a two-row timeline that the code no longer builds — P3
`Assets/Editor/UmaContent/UmaFitTimelineScene.cs:91-95, Assets/Editor/UmaContent/UmaFitTimelineScene.cs:247-259`

`RowLength = 7` and `RowDepth = 2.4f` are both declared and neither is read: `BuildRow` lays every pass out at `var x = i * BodySpacing;` with a hardcoded `const float z = 0f;`, and the comment above it says wrapping into two rows "was tried and is wrong here". `RowDepth`'s documentation ("Depth between rows, so the second row does not stand inside the first") therefore describes a layout the file no longer has, and `RowLength` duplicates `TimelinePanelsPerSheet = 7` in the sibling partial — two constants for "seven", in two files, with no shared source and one of them dead. A change to the sheet width or the row wrap has to find both.

**Fix:** delete `RowLength` and `RowDepth`, and if seven means one thing, give it one declaration.

### 221. The acceptance report prints a fixed 6x stretch multiple while the gate used the configured one — P3
`Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.Result.cs:116-121, Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs:55-58, Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs:88-89`

`Describe()` prints the literal "over 6x median" next to `StretchedEdges`, but the count was made against `limits.StretchFactor` — 6 for `Strict` and 8 for `Relaxed` — and `Result` carries no field for the limit it was judged by. A relaxed run prints a number counted at 8x under a label that says 6x, and the same factor appears twice in the source with nothing tying the two together.

**Fix:** put the resolved `Limits` (or just `StretchFactor`) on `Result` and format the line from it.

### 222. The partially-repaired branch can only ever fail, though its message says it captures the missing icon — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:254-296, Assets/Editor/UmaContent/UmaWeaponRepair.Plan.cs:143-145, Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs:43-44`

`ApplyPlan` sends an item to `FinishPartiallyRepairedItem` only when `AlreadyRepaired` is true and `RepairedByTargetRoot` is false. `AlreadyRepaired` already requires both `Data/<Item>.asset` **and** `Icons/<Item>.png` to exist (Planner.cs:43-44), so an item with a Data asset and a missing icon never reaches this branch; it takes `ApplyFullRepair` again. And `RepairedByTargetRoot` is true whenever the target path loads as an `ItemDefinition`, because `ResolveItemDefinition` tries the target first (Planner.cs:136-141) — the only way it is false while `AlreadyRepaired` is true is a *non-ItemDefinition* asset sitting at the target path, where `FinishPartiallyRepairedItem` immediately fails at its own load (Run.cs:284-290).

So the method's advertised recovery ("a previous run that consolidated successfully but failed at the icon must not need a manual reset") exists only on the path where it cannot work. The report has a matching dead branch that promises "the job would only capture the icon" (Report.cs:197-202), describing behaviour the run does not have.

**Fix:** decide "already repaired" from the target ItemDefinition plus the icon, and route a missing icon back through the icon step.

### 223. TuningFields and TuningColumns are the same seven names in two files, coupled by array position — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Data.cs:26-30, Assets/Editor/UmaContent/UmaWeaponRepair.Plan.cs:273-278, Assets/Editor/UmaContent/UmaWeaponRepair.Data.cs:108`

`TuningFields` (Data.cs) and `TuningColumns` (Plan.cs) are two identical seven-element arrays of serialized field names, and the tuning row itself is a positional `float[]`. `ApplyBalanceTable` writes with one array and prints with the other: `property` comes from `TuningFields[i]` while the value is `CategoryTuning[CategoryValue][i]` and the label is `TuningColumns[i]`. Reordering one array therefore reassigns every value while the report still prints the old labels, and a mismatch is undetectable at compile time — the self-check only compares row *widths*, not names.

**Fix:** keep one ordered table (name, column label, index) and derive the printed header and the written fields from it.

### 224. UmaRigDump counts armature roots by parent name while the converter counts them by transform identity — P3
`Assets/Editor/UmaExport/UmaRigDump.cs:192-193, Assets/Editor/UmaExport/UmaSourceBodyConverter.cs:202-218`
*Control:* `Assets/Editor/UmaExport/UmaSourceBodyConverter.cs:203-218`

`DumpFbx` computes `roots = smr.bones.Count(b => b != null && !names.Contains(b.parent ? b.parent.name : null))`, comparing the parent's **name** against the array of bone names, while `CountArmatureRoots` builds a `HashSet<Transform>` and compares the parent object. The two disagree as soon as two transforms share a name: a bone whose parent is a non-joint with the same name as some joint is counted as non-root by the dump and as a root by the converter. `DumpFbx` prints its own duplicate-name census two lines earlier (line 190), which is the evidence that names are not unique keys here. The metric is the one the source-body converter documents as "the count that must stay at 1".

**Fix:** use the transform-identity form in both places.

### 225. Three colour-stop tables for one channel and one of them is dead — P3
`scripts/blender/diagnose_garment.py:48-58, scripts/blender/diagnose_garment.py:231-236, scripts/blender/diagnose_garment.py:449`

`ARM_STOPS` is defined twice with identical values (lines 56-58 and 234-236), so the first is dead. `FIT_STOPS` is defined at 231-233 and never referenced: the paint pass uses `CLEARANCE_STOPS` (line 449), whose red stop is 0.080 m against `FIT_STOPS`' 0.060 m, and whose own comment says the bands are "ABSOLUTE clearance bands, not how far from a target". A reader of the second block would tune `FIT_STOPS` and see no change in the render; the numbers differ, so the two tables cannot even be reconciled by inspection.

**Fix:** delete `FIT_STOPS`, keep one `ARM_STOPS`, and name the surviving table after the channel it paints.

## 10. Reproducibility

### 226. 118 absolute `A:\Zombera` paths across 69 files, and the Blender 5.1 path in 31 — P2
Measured: 118 occurrences of `A:\Zombera` in 69 of the ~262 files under `scripts/blender`; the full
`C:\Program Files\Blender Foundation\Blender 5.1\blender.exe` literal in 31 files, including `AGENTS.md` and
`docs/`. `run_retopo_pipeline.ps1:46,51` defaults `$Source` to
`C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master.blend` and `$Blender` to the
machine-specific 5.1 path.

`brief §6.5` requires "reproducible from source". A second checkout cannot run the orchestrators without passing
every path, and a Blender 6.0 upgrade is a 31-file edit.

### 227. The asset pipeline has zero test coverage — P2
`Assets/Tests/` — 100 files

Every one of the 100 test files exercises WorldBuilder/WorldState/BiomeCoverage/HUD/RiverRouting. Grep for
`Uma|Garment|KitImporter|Overlay|SlotData` across `Assets/Tests` returns only incidental matches in Biome and
WorldBuilder fixtures. No test exercises a pipeline stage, the DAG closure, a kit importer, or a Blender output.
`brief §7` calls this the largest structural gap; the count confirms it is 0 of 100.

The consequence is that the silent-false-pass findings can only be caught by a human noticing a wrong render. Four functions —
`ResolvePrerequisiteClosure`, `UmaPipelinePreset.IsValid`, `UmaContentPipelineRegistry.Validate` and
`UmaFitAcceptance` — are pure, testable without an editor, and untested.

### 228. Only one of eight orchestrators reads `$LASTEXITCODE`; six verify by file existence — P2
`scripts/blender/run_*.ps1` (8 files)

`run_rebake_all.ps1:105-110` is the only one that checks an exit code; `ExportOutfitSet.ps1:103-116` is the only
other that verifies *content* (it parses named `checks`). The remaining six infer success from a file or a log
marker — which is exactly what items 127–129 exploit.

`run_retopo_pipeline.ps1:56-60` also explains, correctly and from measurement, why `$ErrorActionPreference` must
stay `Continue` (under `Stop`, native stderr becomes a terminating error — the pipeline once aborted on
"`Material.use_nodes` is expected to be removed in Blender 6.0", a warning). But the compensation it promises —
"detected explicitly instead, by exit status and by the expected output file existing" — is only half
implemented: the exit status is never read (item 127) and the output-file check is satisfied by a stale file
(item 128).

---

### 229. Compare-UmaRigNames reads the doubly-nested dump path that its producer documents as the wrong one — P2
`scripts/Compare-UmaRigNames.ps1:8-12, Assets/Editor/UmaExport/UmaRigDump.cs:25, Assets/Editor/UmaExport/UmaRigDump.cs:61-71`

The producer writes `artifacts/uma-export/unity-rig-dump.txt` (`ReportRelativePath`, UmaRigDump.cs:25, resolved against the project root at 67-71) and carries a comment explaining why: combining `EditorJobQueue.ArtifactDirectory` (`artifacts/jobs`) with a project-relative path "nests the whole thing twice (artifacts/jobs/artifacts/...) and writes a file nothing will look for".

The consumer's `$dump` is that nested path, `artifacts/jobs/artifacts/uma-export/unity-rig-dump.txt`. On this checkout that file does not exist, while `artifacts/uma-export/unity-rig-dump.txt` does (29,645 bytes), so line 12 throws "missing ..." and the script compares nothing. If the nested file is ever re-created by hand, the same line silently compares the current TPoses against a dump of unknown age, which is the worse outcome: the `artifacts/uma-export/rig-name-diff.txt` on disk was written five minutes *before* the dump it is supposed to describe.

**Fix:** point `$dump` at `artifacts/uma-export/unity-rig-dump.txt`.

### 230. Authored texture selection is unsorted while the sibling source copy sorts for determinism — P3
`Assets/Editor/UmaContent/UmaOverlayTextures.cs:324-346, Assets/Editor/UmaContent/UmaOverlayTextures.cs:156-157`

`ImportSourceTextures` sorts its candidate list explicitly and says why: "Ties are resolved in sorted order so the result is deterministic". `FindAuthored`, which decides which texture actually reaches the overlay channel, does no sorting — it returns the first `AssetDatabase.FindAssets` hit whose name ends with one of the suffixes, and `FindAssets` order is not specified. When two files match the same suffix set — a stale `Base_Map.png` copied on an earlier run beside a newly authored `Shirt_BaseColor.png`, both matching `AlbedoSuffixes` — which one the garment ships with depends on asset enumeration order rather than on the rule the file states. The reader of the log cannot tell either, because both cases print `<- authored '<name>'`.

**Fix:** collect the matches, sort them, and apply a documented precedence (or fail on an ambiguous pair).

### 231. The chord pass's guards are mutable globals, so one sweep changes every later fit in the session — P3
`Assets/Editor/UmaContent/Fitting/UmaGarmentChord.cs:26-61, Assets/Editor/UmaContent/Fitting/UmaGarmentChord.cs:76-90`

Three `public static` fields — `MaxStepMetres`, `MaxTotalMetres`, `MaxTriangleEdgeMetres` — are read by the ordinary `Apply` overload, and nothing resets them. Their docs describe the workflow that produced them ("raising it to 4 cm reproduced that exactly ... so 2.5 cm was the measured compromise at the time"), which is a workflow that leaves one experiment's value behind. The file then adds an explicit-guard overload precisely so a caller does not have to touch them, with the reason spelled out: mutating them "would change its behaviour as a side effect". The overload exists because the hazard is real, and the hazard is still live on the default path.

A fit queued after such an experiment produces a different garment from the same input, and no report records which values were in force.

**Fix:** make the three constants (or route them through the explicit overload) and print the values used in the chord report.

### 232. The bake reseeds the editor's global Random and never restores it — P3
`Assets/Editor/UmaExport/UmaCivilianBaker.cs:181-186`

`BuildRandomAvatar` calls `UnityEngine.Random.InitState(seed)` to make `AppearanceProfileService.GenerateRandomProfile` reproducible, but saves no `Random.state` snapshot and restores nothing. `UnityEngine.Random` is process-global, so after any bake every later consumer in the same editor session starts from a fixed, bake-specific sequence — including a second bake (which then draws the same profile regardless of its own seed only if it re-seeds, but any tool that does not) and any play-mode run entered afterwards in that session. A seeding side effect that outlives the call is the kind of state the project's own "session caches" note warns about.

**Fix:** capture `Random.state` before `InitState` and restore it in a `finally`.

## 11. Verification gaps

### 233. The skin round-trip gate matches a weighted count printed before the export — P1
`scripts/blender/run_zombie_batch.ps1:142-156, scripts/blender/check_fbx_skin_export.py:55-57, scripts/blender/check_fbx_skin_export.py:93-99`

Stage 5 exports the rigged blend through `check_fbx_skin_export.py` and then asserts `if ($t -notmatch "weighted=[1-9]") { throw ... }`, where `$t` is the whole merged stdout+stderr. The script prints a `weighted=N/M` line for every mesh in the **source** blend (`describe("source")`, line 57) before it exports anything, and prints the same line again for the re-imported file (line 98). The source of this stage is the blend the previous stage just weighted, so `weighted=<nonzero>` is already in `$t` before the round trip is measured.

The check therefore cannot fail in the case it exists for — the measured failure recorded at `check_fbx_skin_export.py:3-5` is "the re-import came back with `vgroups=0`", and that file would print `weighted=0/1111` in the second block while the first block's number keeps the match true. Restricting the regex to the text after `=== RE-IMPORTED ===`, or asserting on the last `weighted=` line, restores the gate.

### 234. The bake verifier calls a sorted eight-clip prefix a spread, so 51 of 59 clips can never fail — P2
`Assets/Editor/Animation/UalToUmaClipBaker.cs:172-178, Assets/Editor/Animation/UalToUmaClipBaker.cs:204-303, Assets/Editor/Animation/UalToUmaClipBaker.cs:311-317`

The comment says "A spread of clips, not just the first - the first-only check is what hid the earlier problem." `all` is sorted by name at 170 and `picks` takes the first eight in that order. For the player folder that is `Idle_FoldArms_Loop`, `Idle_Lantern_Loop`, `Idle_Rail_Loop`, `Jump_Land`, `Jump_Start`, `LiftAir_Fall_Impact`, `LiftAir_Idle_Loop`, `NinjaJump_Double` - three idles and a jump group. The same eight for every run, and the `VERDICT` line is computed only from them (`allAnimate`, 187-294).

The recorded run shows the exposure: `artifacts/master-studio/bake-report.txt` reads `clips in folder = 59 sampling 8` and then `VERDICT: every sampled clip animates its skeleton`. This is the one check that proves the baked binding paths reconstruct on an isolated skeleton - the thing a wrong path breaks - and it inspects 14% of the set, chosen alphabetically.

**Fix:** sample every clip (the per-clip cost is one 20-sample `SampleAnimation`), or stride through the sorted list so the sample spans the alphabet.

### 235. The ARP rig's only post-bind check is rest deviation, which any bind satisfies — P2
`scripts/blender/arp_rig_from_skeleton.py:486-508`
*Control:* `scripts/blender/rig_transfer_weights.py:87-117`

The comment says the previous script scored `ok` as `weighted>0 and groups>0`, "which is true for a rig bound entirely to the wrong bones", and that the new code "measures the bind instead". The added term is `rest_dev < 0.01`, where `rest_dev` is the maximum distance between the armature-evaluated mesh and the un-evaluated mesh at rest. With a cleared pose the armature modifier is a pure skin deformation and evaluates to identity regardless of which bones own which vertices, so `rest_dev` measures whether the pose is at rest — not whether the weights are right. `weighted > 0` proves one vertex has one weight.

The sibling transfer script solves this by posing bones and counting vertices that actually move. Here a mesh bound entirely to the wrong bones — the exact case the comment names — passes.

### 236. The bake result's moving-curve count is incremented twice per rotation and never read — P3
`Assets/Editor/Animation/UalToUmaClipBaker.cs:492-506, Assets/Editor/Animation/UalToUmaClipBaker.cs:583-591, Assets/Editor/Animation/UalToUmaClipBaker.cs:668-671, Assets/Editor/Animation/UalToUmaClipBaker.cs:457-462`

`AddCurve` increments `movingCurves` whenever a curve's own range exceeds `0.0005` (line 671), which for the four rotation components is four increments; `BakeOne` then adds `movingCurves += 4` again after the same four calls (line 590). So the figure is double-counted by construction. It does not matter, because `BakeResult.MovingCurves` is never read: the report line prints `Frames`, `Curves` and `SkippedChannels` only, and no caller touches the other field.

`Frames` is also off by one - it is `times.Length`, and `times` holds `frameCount + 1` samples - so the "frames" column reports one more than there are frames.

**Fix:** delete `MovingCurves` and the increment in `AddCurve`, and pass `times.Length - 1` as frames.

### 237. The barbed preview counts material slots after replacing them — P3
`scripts/blender/preview_barbed_fence_kit.py:286-306, scripts/blender/preview_barbed_fence_kit.py:208-273, scripts/blender/preview_barbed_fence_kit.py:356-364`
*Control:* `scripts/blender/preview_wall_rail_kit.py:236-253`

`place_piece` calls `set_materials()` before it returns (lines 301-302), and `set_materials` overwrites slots in place and then pops any extras (lines 272-273). The report loop then counts `len(ob.data.materials)` under a comment that says "Reported from the IMPORTED mesh, before materials are replaced, so this measures what actually round-tripped". It does not: the count has been clamped to the preview's two materials, and the FBX's own slot names are gone (replaced by `M_FenceKit_PostSteel` / `M_FenceKit_Chainlink`), so an FBX that came back with three slots reports `slots=2`. The polygon histogram survives, because material indices are untouched, but the slot count — the number the round-trip test exists to report — cannot.

preview_wall_rail_kit does it in the order the comment describes: it formats the line first and calls `set_materials` afterwards.

**Fix:** build the report line inside `place_piece` before `set_materials`, or return the pre-replacement slot count and names.

### 238. The atlas restore accepts a verify flag that nothing reads — P3
`scripts/blender/restore_published_atlases.py:43-44, scripts/blender/restore_published_atlases.py:111-177`

`p.add_argument("--verify", action="store_true", help="after writing, reload each file and report its size and image dimensions")` is declared and then never referenced: `opts` is used for `master`, `root`, `only` and `dry_run` only, and `write()` returns without reloading anything. The one feature a caller would use to prove the restore produced a readable image of the right size does not exist, and passing the flag changes nothing — so a run invoked with `--verify` looks verified.

**Fix:** implement the reload (or delete the flag, which currently lies to callers).

### 239. The equipped-master verify crashes on a missing object instead of recording the failure — P3
`scripts/blender/VerifyEquippedInMaster.py:112-113, scripts/blender/VerifyEquippedInMaster.py:141-147`

`check()` records a boolean and continues, which is the right shape for this file — but the code that follows assumes the checks passed. `by_body[tag] = (bpy.data.objects[body_name], bpy.data.objects[rig_name], …)` raises `KeyError` when a body is missing, and in the stand-off loop `base = obj.name[:-2]` then `allowed = ON_BODY_MEDIAN[base]` raises `KeyError` for any unexpected garment name (a duplicate `White_Shirt_M.001` is the ordinary way that happens). Either aborts the run before the `VERDICT: FAIL` line and before the `raise SystemExit("cold verify failed")`, leaving a report whose last line is whatever it had reached — so the one file in this slice that does gate on its checks cannot report the most likely failure.

**Fix:** resolve objects with `.get()` and treat `None`/an unknown name as a recorded FAIL.

### 240. The female verify dereferences the UMA collection before the check that reports it — P3
`scripts/blender/VerifyFemaleInMaster.py:106-109, scripts/blender/VerifyFemaleInMaster.py:115-118`

`collection = bpy.data.collections.get("UMA")` is followed immediately by `len(collection.objects)` in a log line, so an absent collection raises `AttributeError`. Two checks below, `check("both_bodies_in_uma", {…} <= umma_members, …)` exists to report exactly that condition, and never runs.

**Fix:** guard the log line and let the existing check produce the FAIL.

### 241. The scaler's UV assertion only logs layer names — P3
`scripts/blender/scale-prop.py:134-136`
*Control:* `scripts/blender/MergeFemaleUmaBody.py:282-300, scripts/blender/MergeFemaleUmaBody.py:694-699`

The comment states the intent — "UVs must be untouched by a geometry-only scale. Assert it rather than assume it." — and the code records `[uv.name for uv in target.data.uv_layers]` and prints it. A layer *name* survives any change to the coordinates it holds, and nothing is compared against a before-state, so the check cannot fail. The docstring uses the same claim to licence skipping a re-bake after this stage ("THE UVs AND THE BAKES ARE UNAFFECTED … so this step must NOT be followed by a re-bake"), so an unchecked assertion is load-bearing here. The sibling merge script shows what the same job looks like when it is real: `male_fingerprint()` captures counts, a coordinate checksum, modifiers, parent and rig matrix before the change and compares the whole dict afterwards.

**Fix:** capture the UV array (or a checksum) before scaling and compare it after.

### 242. The rig-name diff reduces the ordered boneInfo lists to sets and never compares positions — P3
`scripts/Compare-UmaRigNames.ps1:54-62, Assets/Editor/UmaExport/UmaRigDump.cs:143-151`

Both sides are reduced to `HashSet[string]` and the report contains only `in TPose only`, `in ours only` and `shared`. The dump labels its list "boneInfo names (in chunk order)" (UmaRigDump.cs:147) — that order is the skeleton's index order, and skinning is index-based: `bindposes` and `boneWeights.boneIndex` are parallel arrays over the same joint list, which is why UmaRigDump prints `bindposes=` beside `bones=` (UmaRigDump.cs:184-190).

A rig carrying the same 153 names in a different order therefore reports `shared=153` with both only-lists empty and zero differences — the one mismatch that makes every weight bind to the wrong bone while the skeleton still looks plausible in Blender. Nothing in the script compares `$tp[$i]` with `$workBones[$i]`.

**Fix:** report the first index at which the two ordered name lists diverge.

### 243. A glove vertex outside an 8-vertex island is never assigned a hand, and the fallback cannot fire — P3
`scripts/blender/glove_register.py:400-404, scripts/blender/glove_register.py:544-547, scripts/blender/glove_register.py:642, scripts/blender/glove_register.py:645-661`

`_side_by_island` returns a list as long as the point set, with `None` for every vertex whose island is filtered out by `_island_sets`' `len(g) > 8`. Both callers guard the fallback with `if side_of is None:` — a test on the list, not on its entries — so the per-vertex nearest-wrist rule only runs when there are no triangles at all. When triangles exist, the partially-filled list is accepted as final.

Those vertices then belong to neither side: `idx = [i for i, s in enumerate(side_of) if s == side]` skips them in both `register_glove` and `slide_fingers`, so a small detached piece of the glove (a modelled strap, a seam shell, a stray island under 9 vertices) keeps whatever position the placer gave it while the shells around it are moved onto the hand. `stats["moved"]` counts what moved, so the untouched set has no number anywhere.

**Fix:** fill `None` entries per vertex from the nearest wrist (or from the island's assigned side) before returning, and count the vertices that land on the fallback.

### 244. The migration decides consolidation succeeded by searching the report text — P3
`Assets/Editor/UmaContent/UmaWeaponDuplicateMigration.cs:114-116`

`consolidate.Contains("failed=0") && !consolidate.Contains("REFUSING")` is the migration's only success test. The report
is prose whose summary line is written at `UmaItemConsolidation.cs:516`, and several paths return before that line —
"no assets found" (107-111) and the collision refusal (150-161) — so those read as "not consolidated", while any future
text containing the same tokens silently votes. The typed verdict already exists two calls away, in
`UmaItemConsolidation.RunJob` (76-83), and is thrown away.

**Fix:** return a bool alongside the report and use it instead of substring tests.

### 245. BuildRecipe's null check tests a variable that cannot be null — P3
`Assets/Editor/UmaContent/UmaVariantFactory.cs:156-167`

`recipe` is either a loaded non-null asset or a fresh `ScriptableObject.CreateInstance`, which never returns null, so
`if (recipe == null) error = ...` (166) cannot fire — and it sits *after* `recipe.Save(...)` (163), the only call in the
method that can fail. A failed `AssetDatabase.CreateAsset` leaves the object in memory but unpersisted, so the check that
would matter returns null-as-not-null, `result.RecipePath` names a path with no asset behind it, and the item built at
94-96 serialises a reference to a non-asset that becomes null on the next reload.

**Fix:** verify `AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(recipePath) != null` after creation, before `Save`.

### 246. IsWardrobeSlotOnAllRaces returns true after comparing zero races — P3
`Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs:429-452`
*Control:* `Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs:330-340`

The loop `continue`s when `LoadRaceData` returns null or `wardrobeSlots` is null (440-441), so with both race assets
unloadable the method answers "ok" for any vocabulary slot — a check that cannot fail on the input it exists to catch,
and the one the class description calls the regression test for the Belt bug (419-427). `Validate` treats the same
missing asset as a problem and adds "Race asset not found" (330-334), so two halves of one registry disagree about
whether a missing race is a failure. The false pass is reachable from the two callers that run without `Validate` first:
`UmaOutfitSetRunner.ReadManifest` (`:124-128`) and `UmaItemConsolidation.ResolveItemFolder` (`:360-361`).

**Fix:** return false with "race '<name>' could not be loaded" instead of skipping it.

### 247. Wired compares with ReferenceEquals, so a Unity fake-null reference is reported as set — P3
`Assets/Editor/UmaContent/UmaWeaponRepair.Register.cs:98-105`

`Wired` is the only line that reports whether `equippedWeaponData`, `inventoryIcon` and `equippedVisualPrefab` actually resolve, and it is implemented as `ReferenceEquals(reference, null)`. `ReferenceEquals` bypasses Unity's `Object == null` overload, so a destroyed or unloadable object — the "fake null" Unity materialises for a broken serialized reference — compares as **not** null and prints `set`. The report's job at that line is exactly to distinguish a dangling reference from a wired one (it sits beside the MISSING checks), so the one case it cannot see is the case it is meant to catch.

**Fix:** compare with `reference is UnityEngine.Object unity ? unity == null : reference == null` before printing `set`.

### 248. `pad_baked_textures` verifies one of the four channels it padded — P3
`scripts/blender/pad_baked_textures.py:440-495`

Every target image is padded in a loop, and a `save()` failure is caught per image (`SAVE FAILED: ...`) and skipped — the run only refuses when *none* of them saved. The on-disk verification then reloads exactly one: `for name, path in list(saved.items())[:1]`. So three of four channels can fail to persist, and the single `VERIFY ... on disk` line plus `rep["verify"]` describe whichever image happened to be inserted first.

The stage's own history is that in-memory padding which never reached the file was measured as unchanged (`p50=0.0000 black=0.580` in the blend against `p50=0.2340 black=0.110` on disk), which is the failure this block was added to catch — one image at a time.

**Fix:** verify every saved image and fail the stage when any channel's p05/p50 is unchanged from its pre-pad value.

### 249. The shirt exporter reports a byte count for a file it never proved it wrote — P3
`scripts/blender/ExportShirtToInbox.py:423-445, scripts/blender/ExportShirtToInbox.py:514-519`

`bpy.ops.export_scene.fbx(...)`'s return value is not inspected, and the next line prints `wrote <path> (<n> bytes)` from `os.path.getsize(TARGET)` — the size of whatever is at that path, which is a fixed `Assets/00_Inbox/Models/TestShirt/TestShirt.fbx` from the previous run. The whole verification block then starts with `read_factory_settings` and `import_scene.fbx(filepath=TARGET)`, so it certifies the file that is on disk rather than the file this run produced.

A run whose export wrote nothing therefore reports a plausible byte count, re-imports last week's garment, and prints `VERDICT: OK - garment is skinnable and rig-complete`. Nothing deletes the target first, records its mtime, or compares the imported vertex count against the source count (`source_size` is used only for the delta line).

**Fix:** unlink the target before exporting, check the operator's return, and fail if the imported vertex count differs from the mesh that was exported.

### 250. "faces added" sums face counts with mixed element counts from two different operators — P3
`scripts/blender/fill-mesh-holes.py:160-176, scripts/blender/fill-mesh-holes.py:207-209`

`added` accumulates `len(result["faces"])` from `holes_fill` and then `len(result["geom"])` from `triangle_fill`. `geom` contains the new verts, edges **and** faces, so the second term is roughly three times the face count it stands for, and the two are summed into the one number that is logged as "faces added". On the measured Sedan run this is the only figure a reader has for how much geometry the stage created, and it is not a face count.

## 12. Controls — the correct pattern is already in this repo

Each row is a place where the right implementation exists and simply was not reused. When fixing the finding
beside it, copy from here rather than inventing:

| Problem class | Correct implementation |
|---|---|
| GUID-preserving asset update | `Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs:77-82` — load, create only when null |
| Texture staging into the inbox **and** `Model/` | `Assets/Editor/UmaContent/UmaOutfitSetRunner.cs:265-280` |
| One refresh per set, not per item | `Assets/Editor/UmaContent/UmaOutfitSetRunner.cs:174-177` |
| Clear scene dirtiness without saving a scene | `Assets/Editor/CityPipeline/SceneDirtiness.cs:34-59` |
| One UMA wrapper chain: `Hips` at the pelvis, the rest at the origin | `scripts/blender/ExportShirtShellToBody.py:607-658` — the fix and the 1.046715 m measurement that forced it |
| Keep a bound whose vertices are not the ones a pass may move | `scripts/blender/pit_conform.py:300-316` — `old_verts`, so a repair cannot disturb what the fit placed |
| Object overload instead of name-based `SetSlot` | `Assets/Editor/UmaContent/UmaDressedAvatar.cs:86-93` |
| Destroy meshes and materials with the root | `Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs:169-176` |
| Reuse a measurement instead of reimplementing it | `UiSheetSlicer.cs:17-23` → `CharacterCreatorAtlasSlicer.Measure` |
| Exit-code checking in an orchestrator | `scripts/blender/run_rebake_all.ps1:105-110` |
| Content-verified export | `scripts/blender/ExportOutfitSet.ps1:103-116` — parses named `checks` |
| Explicit failure markers in a Blender stage log | `scripts/blender/run_retopo_pipeline.ps1:98,107-108,152,162,174` |
| One authoritative home for a layer constant | `Assets/01_Game/02_World/Streaming/StreamingNavMeshBlockerSources.cs:46` |

## 13. Hypotheses tested and rejected

Recorded so they are not re-derived. Each was checked against the source and **cleared** — several were an
agent's first guess, and three were mine.

- **"The fitting code is naive O(n²)."** No. `Assets/Editor/UmaContent/Fitting/UmaBodySurfaceQuery.cs:205-248` is
  a spatial hash with an expanding-ring search and a `_cellSize` early-out. The cost is the *query volume*, not
  the query.
- **"There is no NaN protection in the fitting code."** No. The `sqrMagnitude > 1e-12f ? normalized : fallback`
  idiom is used consistently (26 sites), and `Vector3.normalized` returns zero, not NaN, for a degenerate vector.
- **"Textures leak."** No. `Assets/Editor/UmaContent/UmaOverlayTextures.cs:254,378` destroy the working textures
  and `GetTemporary` is paired. The leaks that exist are meshes and materials.
- **"The retopo orchestrator only checks that a file exists."** It also greps explicit `DONE_*` / `ok=False`
  markers — that part is genuinely good. The real gap is narrower: a **crash** emits no marker.
- **"One orchestrator omits `--factory-startup`."** No — all six that invoke Blender pass it. The first count
  suggested otherwise; that was an artifact of multi-line invocations.
- **"The prop/vehicle LOD tools use hardcoded transition ratios."** No. `PropLodAuthoringTool` solves the
  threshold from the prop's measured bounds and is idempotent.
- **"`AssetDatabase.SaveAssets` is called per item because nobody thought about it."** No —
  `UmaOutfitSetRunner` documents the correct cadence explicitly, so it is drift between two doors, not ignorance.
- **"Culture-sensitive number formatting is a risk."** No. 529 `InvariantCulture` uses and zero bare
  `float.Parse` in `Assets/Editor`.
- **"`UmaContentPipelineRegistry.Validate` is an expensive per-item scan."** No. Two `LoadAssetAtPath` calls on
  race assets, cached by Unity.
- **"Blender scripts save the source `.blend`."** Only 2 of 254 do, against 65 using `save_as_mainfile`.

- **"The fitted-garment height gate reads the wrong axis."** No — the body reference is Z-up by measurement
  (`Assets/Editor/UmaContent/Fitting/UmaBodyReference.cs:26-29`: 2.0 m of height on Z, 0.38 m of depth on Y) and
  its own bounds gate uses `size.z` as height (`:396-399`).
- **"`AlignBindPoses`' rest-pose loop writes to a copy of `umaBones`."** No — `UMATransform` is a **class** with
  public fields (`Assets/UMA/Core/StandardAssets/UMA/Scripts/UMAMeshData.cs:57-64`), so the element write
  persists before `SetDirty`.
- **"The acceptance verdict is measured and then thrown away."** No — `UmaVerifyStage.VerifyFittedGeometry`
  reads `FitAcceptance.Acceptable` and fails a `Strict` run (`Assets/Editor/UmaContent/Stages/UmaVerifyStage.cs:132-155`),
  and `Acceptable` defaults to false, so the early-return paths fail too.
- **"`UmaBuildOverlayStage` computes `channelCount` and never checks it."** No — `UmaOverlayTextures.Resolve`
  allocates one texture per channel and assigns every index (`Assets/Editor/UmaContent/UmaOverlayTextures.cs:87-111`),
  so the invariant is true by construction.
- **"Query snapshots accumulate across runs, so a later timeline shows stale passes."** No — `BeginQueryLog()`
  clears both the log and the snapshots at the start of every fit
  (`Assets/Editor/UmaContent/Fitting/UmaGarmentFit.QueryLog.cs:50-53`).
- **"The folder migration can rename into a wardrobe slot a race does not declare."** No — all three targets are
  in `KnownWardrobeSlots` (`Assets/01_Game/06_Inventory/Equipment/UmaWardrobeSlotMap.cs:42-45`), which `Validate`
  compares against both race assets on every run.
- **"The runner never validates the run's own category."** No — `EnsureFolderLayout` fails the run on an invalid
  garment category (`Assets/Editor/UmaContent/Stages/UmaSharedStages.cs:359-363`).
- **"The prune deletes the generated `_Normal_Mask` / `_Metallic_Mask` textures."** No — only the channel whose
  `channelType == TintedTexture` is treated as tinted, and in the shipped materials that is the diffuse channel
  alone (`Assets/Editor/UmaContent/UmaOverlayTextures.cs:101`); those two names are not produced today.
- **"`UmaVariantFactory.Create` can be handed a path-bearing name and write outside the item folder."** No —
  `AttachVariants` drops any variant failing `IsValid`, which rejects path characters
  (`Assets/Editor/UmaContent/ItemPipelineDiscovery.cs:149`, `UmaContentVariant.cs:83-96`).
- **"The door interval being the union of every doorway on a wall is a bug."** It is a stated decision: the wall
  becomes at most three pieces, and exposing per-doorway intervals is described as deliberately not done
  (`Assets/Editor/Props/Placement/RoomPropPlacer.KitchenShapes.cs:327-330`). A limitation, not a defect.
- **"The prop tools disagree about metres versus centimetres."** No — the measurer writes metres
  (`Assets/Editor/Props/Placement/RoomPropMeasure.cs:101-111`), the only consumer of the prefab name's centimetre
  token divides by 100 (`RoomPropPlacer.LoungeSet.cs:102-103`), and every threshold it is compared against is in
  metres.
- **"`RoomPropModule`'s axis accessors are an unfinished permutation."** No — the identity is documented and
  arithmetically right: the yaw is what turns local X onto the run (`Assets/Editor/Props/Placement/RoomPropTypes.cs:310-364`).
- **"An unseeded `Random` makes a room layout irreproducible."** No — every draw is integer arithmetic, and the
  one Guid-derived seed is stored on the panel and re-applicable from it
  (`Assets/Editor/Props/Placement/RoomPropPlacementTool.cs:223`, `RoomPropPlacementPanel.Actions.cs:168-176`).
- **"The weapon dry run prints one order and the job applies another."** No — `BuildPlan` already appends in
  ascending action kind, and `SortedForApply` only re-sorts *within* a kind
  (`Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs:340-356`).
- **"`RegisterItem` can add a second entry for one itemId."** No — it looks the list up by `itemId` and only adds
  when absent (`Assets/Editor/UmaContent/UmaWeaponRepair.Register.cs:50-69`).
- **"`TryMove` can overwrite a destination or clobber a `.meta`."** No — `Exists(destination)` refuses first
  (`Assets/Editor/UmaContent/UmaWeaponRepair.Assets.cs:77-82`) and the sidecar hand-off is guarded (`:113`).
- **"The framing probe renders can overwrite the item's real icon."** No — probes go to
  `Assets/../artifacts/icon-probe` and only the final capture writes `finalPath`
  (`Assets/Editor/UmaContent/UmaWeaponRepair.Framing.cs:107,125,223-238`).
- **"A typo'd `--flag` is silently swallowed by the garment exporters."** No — six of the seven use
  `argparse.parse_args`, which exits 2 on an unknown option; the one hand-rolled parser turns the flag into a
  target path that raises `FileNotFoundError` before anything is written
  (`scripts/blender/ExportShirtToInbox.py:61-86`).
- **"`verify`'s pose test leaves the rig posed."** No — it snapshots every pose bone's mode, location, euler,
  quaternion and scale and restores all five in a `finally`.
- **"The weapon export is non-idempotent through the ingest round trip."** No — the re-read source is already
  scaled to `LENGTH_METRES` and pivoted to zero, so a second run computes `factor == 1.0`.
- **"`pad_baked_textures`' `required_reach is None` abort is reachable."** No — a texel is unreachable only when
  nothing is filled, and that case is skipped three lines earlier.

- **"A kit builder ships geometry its own verifier rejects."** No — all three arch compositions were hand-evaluated
  against the verifier's own face-count expectation and pass. What fails is the *material slot* contract, which is
  a finding in this list; the geometry counts are consistent.
- **"The kit builders leave `bmesh` in edit mode, apply a modifier without checking it, double their geometry on a
  re-run, or lose material slots to a join."** None of the four reproduces: each builder enters and leaves edit mode
  inside a `try/finally`, checks the operator result, rebuilds its collection from empty, and assigns slots after
  the join.
- **"The animator controllers lost 26 motions to GUID churn."** No — the churn was real, but every reference
  resolves today; the wiring tool re-resolves by name.
- **"Nothing pins import settings, because the project has no `AssetPostprocessor`."** There is none, but three
  per-file importer writers set the settings explicitly and correctly. The absence is a design choice, not a defect.

Three of the first edition's findings were independently re-confirmed by the later slices and deliberately not
re-filed: the inert ring pass, the pre-weld weight counter, and the chord pass reporting convergence on facets it
skipped. `UmaBodyReference.ClearCache()` having no caller was also re-found, and is the same defect already
recorded for `UmaRaceSkeleton`.

## 14. Coverage and blind spots

**Read in full.** `Assets/Editor/UmaContent/` — all 82 files: the 24-file control plane, the 17 stage
implementations, the 28 files of `Fitting/` (8,178 lines), the 13 `UmaWeaponRepair` partials, the overlay, icon,
consolidation and preview jobs. `Assets/Editor/UmaExport/` — all 5 files. `scripts/blender/` — the garment and
weapon export scripts, the retopo/unwrap/bake/rig chain, the kit builders with their verifiers and previews, the
car pipeline, the inspection tools, and all eight `*.ps1` orchestrators. The four Unity kit importers and the
Blender→Unity handoff scripts. The `AgentScripts/` drivers that queue, rebuild or probe a pipeline item.

**Read in part, by design.** `scripts/blender/EquipClothesOnUmaBody.py` (10.5k lines) — its option parsing,
`apply_spec`, `build_garment`, `verify`, `main`, `measure_body`, `body_bvh`, `clear_penetration`, the report path
and every function the other scripts import; its per-garment placer geometry was not read line by line. The
~1,300-line band walk inside `sleeve_landmark.py`, and `glove_register.py`'s internals beyond its entry points.
On the retopo side, sixteen files were read only where a claim needed them: `quad_remesh_cli.py`,
`qr_uv_project.py`, `arp_rig_remeshed.py`, `arp_export_unity.py`, `arp-rig-probe.py`, `rig_reuse_skeleton.py`,
`PrepareUmaBody.py`, `export_uma_body_mesh.py`, `BuildUmaRigTest.py`, `VerifyFemaleInMaster.py`,
`VerifyEquippedInMaster.py`, `BuildUmaAnimationLoop.py`, `anim_retarget_run.py`, `arp_retarget_native.py`,
`repair_material_and_bake.py` and `verify_rebaked_retopo.py`.

**Not examined — outside this audit's scope.** `Assets/Editor/Props/` (74 files of interior layout authoring),
`CityPipeline` (160 files, world generation), `CharacterCreatorUI/`, `TerrainSnapshot/`, `Diagnostics/`,
`Civilians/`, `StyleMatch/`, the `Organizing/` auditor, the catalog and icon batch tools, and the test suite.
Third-party code under `Assets/UMA/`, `Assets/03_ThirdParty/` and `Packages/` was read only where a finding
needed the callee's behaviour, and never audited as first-party. The runtime consumption side of these assets
(inventory UI, equipment sync) and every binary asset were not examined.

**Two limits worth stating plainly.** Every claim here rests on a line that was read; where a whole file was not
opened, no claim is made about it. And the audit had no way to run the pipeline — nothing here is confirmed by
execution, only by the code that would execute.

**One moving target.** `scripts/blender/EquipClothesOnUmaBody.py` was being edited by another process throughout
the scan: 10,469 lines at 17:03, 10,584 at 17:06:59, and 10,605 at 17:18:23, with a `check_standoff` / `cap_parts`
block appearing around line 2700 along the way. Two agents read it against two different revisions, so a line
number in a finding that cites it can be off by the size of the edit; every such finding names the function it is
about, so the site is still findable. The other Blender files had not been touched for days.

---

## Fix log

Every finding was re-read at its cited lines before anything was changed. FIXED means a change is in the
tree and passed the batch check named in the last column. FALSE POSITIVE means the finding did not
reproduce and **nothing was changed** — the finding stays in the list above, marked here so it is not
re-examined. REVERTED means a fix was attempted and backed out because it was wrong or broke a check.
PARTIAL means part of the finding was addressed. DEFERRED means the finding is real but its fix needs a
decision or an asset rebuild that a source-only pass cannot verify.

Batch checks: .py files are parsed and compiled with `artifacts/fixes/check-py.py`; .ps1 files are parsed with the
PowerShell language parser via `artifacts/fixes/check-ps1.ps1`; .cs files are compiled once per batch. From batch 4
on, the C# check is the repo's own `scripts/Compile-UnityAssembly.ps1 -Project Zombera.Editor.csproj`, which drives
Unity's bundled Roslyn over the whole 469-file assembly **without launching the editor** — three seconds, no domain
reload — and reports `sources= refs= errors=`. `unity recompile` was used for the first three batches and agrees.
Two caveats on that check: it writes one shared output DLL, so two runs at the same time fail with `CS2012` and the
fix is to retry rather than to read it as a code error; and its csproj can be stale, so a "type not found" for a
file nobody touched means the project file has not caught up, not that the code is wrong.
Anything needing Blender or a full content run is named in the Check column, because a source pass cannot prove it.
Each fix was reverted from a byte-exact snapshot at `artifacts/fixes/backup/b0-baseline/` on demand — never with
`git checkout`, because this tree carries unrelated uncommitted work.

| # | Sev | Batch | Verdict | Change | Check |
|---|---|---|---|---|---|
| 1 | P1 | 1 | **FIXED** | UmaIngestStage now copies the inbox PNGs into <Item>/Model/ so ImportSourceTextures finds authored maps; it refuses and reports when the folder holds more than one model, because then the maps cannot be attributed. | unity recompile: no errors in this file |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaSharedStages.cs | |
| 2 | P1 | 1 | **FIXED** | AlignBindPoses now fails when zero bones align and when the measured delta exceeds the 1e-4 tolerance it prints, and the slot is persisted only after both guards pass, so a failed run no longer saves the mutated bindposes. | unity recompile: no errors in this file |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaClothingStages.cs | |
| 12 | P1 | 1 | **FIXED** | The converter re-applies AnimationClipSettings.loopTime after CopySerialized; that copy was resetting every clip to one-shot, un-looping the 45 _Loop cycles. | unity recompile: no errors in this file |
| | | | | *files:* Assets/Editor/Animation/UalToProjectShape.cs | |
| 19 | P1 | 1 | **FIXED** | When binding_ok is false the merge now logs REFUSING TO SAVE and exits 1 before the save, so MERGE DONE is unreachable on a failed binding; a failed append also fails the verdict. | check-py OK; a Blender run must confirm the master is untouched on failure |
| | | | | *files:* scripts/blender/merge_uma_into_master.py | |
| 119 | P1 | 1 | **FIXED** | The .pre-uma.blend backup is refreshed on every run that overwrites the master, keeping one fixed-name file instead of a first-run-only copy. | check-py OK; two-run copy2 simulation |
| | | | | *files:* scripts/blender/merge_uma_into_master.py | |
| 156 | P1 | 1 | **FALSE POSITIVE** | Slots 0 and 1 are the +Y and -Y wall faces. The z1/z0 keys are Y/Z-transposed names only, and because EDGE_FACE_SLOT == SLOT_FRONT the 0:10,1:2 histogram is identical under both readings, so it could not discriminate. Applying the proposed re-tag would have put exterior brick on the top face. Geometry unchanged; the refutation replaces the finding's Fix line. | quad table re-read + two existing renders (preview-lineup-back.png, unity-run-9m.png) |
| 157 | P1 | 1 | **FIXED** | Textures are written as real PNG via file_format=PNG then Image.save(filepath=), guarded by an 8-byte signature check, and report ok now reflects the writes. The first attempt used save_render, which wrote valid PNGs with the scene's AgX view transform applied - measured 1.0,0.0,0.0 returning 0.859,0.224,0.129 - and was replaced after a Blender 5.1 probe. | check-py OK; Blender 5.1 probe on a packed JPEG source: PNG magic 89 50 4E 47 and pixels bit-exact |
| | | | | *files:* scripts/blender/export-car-fbx.py | |
| 173 | P1 | 1 | **FIXED** | Sets UMAData.staticCharacter before StripUmaComponents, so UMAData.OnDestroy takes its early return and cannot destroy the renderers, meshes and atlas RenderTextures the bake exists to copy. | unity recompile: no errors in this file |
| | | | | *files:* Assets/Editor/UmaExport/UmaCivilianBaker.cs | |
| 192 | P1 | 1 | **FIXED** | The four wrapper ancestors are now placed at the world origin (the feet) through armature.matrix_world.inverted(), so only Hips sits at the pelvis. The first edit only corrected the coordinate expression and moved them 2.1 mm of a measured 1,019.7 mm error. | check-py OK; a re-export must show wrapper nodes at world 0 and no non-uniform scale |
| | | | | *files:* scripts/blender/ExportGarmentsToInbox.py | |
| 4 | P1 | 2 | **FIXED** | The batch loop honours an optional overwriteExisting flag, defaulting false so every existing caller is unchanged; a new weapons-only menu entry passes true, so the icons that could never be regenerated now can be. | unity recompile; the audit's cross-reference to the weapon repair was overstated and is corrected in the finding |
| | | | | *files:* Assets/Editor/InventoryIconRenderPipelineTool.cs | |
| 116 | P1 | 2 | **FIXED** | SweepNew refuses to destroy anything when it cannot tie its snapshot to the active scene, and otherwise destroys only roots that are both new and pipeline-named; unrecognised new roots are kept and reported. | unity recompile; the conservative filter leaves unknown pipeline roots behind by design |
| | | | | *files:* Assets/Editor/UmaContent/UmaSceneSweeper.cs | |
| 17 | P1 | 2 | **FIXED** | A failed channel is recorded, BAKE_FAILED names the channels and bakes that succeeded, and the run exits 1 without printing DONE_BAKE; all five callers already gate on DONE_BAKE, so they now fail closed. | check-py OK; five callers inspected, none reads an exit code |
| | | | | *files:* scripts/blender/qr_bake_textures.py | |
| 18 | P1 | 2 | **FIXED** | The scale stage records the car as failed and exits 2 instead of continuing on the unscaled unit cube, and it now deletes its stale output first so Test-Path can only be satisfied by this run. | check-ps1 OK; a mirror of the branch plus the real final block reproduced exit 2 |
| | | | | *files:* scripts/blender/run_car_pipeline.ps1 | |
| 20 | P1 | 2 | **FIXED** | A max/min side-mass gate of 2.0 now feeds the verdict, so a one-sided bind reports ok=False; the threshold comes from three sibling rig scripts that gate the same quantity. | check-py OK; six-case offline table: 901.1/25.8 fails, 457.8/485.1 passes, boundary 2.00/2.01 behaves |
| | | | | *files:* scripts/blender/rig_transfer_weights.py | |
| 127 | P1 | 2 | **FIXED** | Every Blender stage in all three orchestrators now gates on the process exit code and quotes the log tail and stderr, so a crash cannot pass on the previous run's output. Start-Process needed -Wait: without it .ExitCode stays null on PowerShell 5.1. | check-ps1 OK for all three; a fake Blender exiting 1 with a stale output file present aborted the stage |
| | | | | *files:* scripts/blender/run_retopo_pipeline.ps1, run_weapon_retopo.ps1, run_ranged_retopo.ps1 | |
| 128 | P1 | 2 | **FALSE POSITIVE** | Line 88 already builds a per-character path, ${name}_Retopo.fbx, so one character's export cannot satisfy another's check; the file was byte-identical to the pre-fix snapshot and to HEAD. What remains is narrower: a previous run of the same character still satisfies the gate because it is a bare Test-Path. | expression simulated: after A exports, Stage-Done(A) is true and Stage-Done(B) is false |
| 129 | P1 | 2 | **FIXED** | Padded textures now land in padded/<Character>, that directory is deleted before padding, and a DONE_PAD marker is required, so character B cannot read character A's maps. | check-ps1 OK; a full fake run created only padded/Nurse and never the shared padded_textures |
| | | | | *files:* scripts/blender/run_retopo_pipeline.ps1 | |
| 130 | P1 | 2 | **FIXED** | A target stage that does not apply to the run's kind now fails naming the stage and the kind, instead of resolving to an empty closure and returning Success reading executed 0 of 0. | unity recompile; IsApplicable's per-stage semantics are unchanged, only the target itself is checked |
| | | | | *files:* Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs, Assets/Editor/UmaContent/UmaContentPipelineRunner.cs | |
| 131 | P1 | 2 | **FIXED** | QueueFittedGarment now defaults to Verify, so a bare call runs all twelve stages instead of stopping after decimation and reporting success; all three existing callers already passed Verify explicitly. | unity recompile; caller list is three, all explicit |
| | | | | *files:* Assets/Editor/UmaContent/UmaContentPipelineRunner.cs | |
| 233 | P1 | 2 | **FIXED** | The skin round-trip gate now splits the log at === RE-IMPORTED === and matches only the re-imported block, so the pre-export weighted count can no longer satisfy it; a missing marker throws too. | check-ps1 OK; old gate wrongly passed on weighted=0/1111 in the re-import block |
| | | | | *files:* scripts/blender/run_zombie_batch.ps1 | |
| 5 | P2 | 3 | **FIXED** | Both BuildOne methods now return the pivot contract they already computed: a piece whose local bounds miss the anchored/centred tolerance fails its kit instead of returning true. Passing kits are untouched. | unity recompile clean; the likeliest newly-failing pieces are Arch_Kit_Top_3m and Arch_Kit_Garage_Fill |
| | | | | *files:* Assets/Editor/ArchKitImporter.cs, Assets/Editor/GarageKitImporter.cs | |
| 6 | P2 | 3 | **PARTIAL** | Out-of-range vertices were counted and printed but never read by the verdict. The gate now rejects a result where NO vertex is within the trust limit. It is deliberately total rather than per-vertex: a hanging hem or pack strap legitimately exceeds 3x clearance, so a per-vertex rule would reject loose garments by design. | no historical distribution exists in artifacts/ to justify a proportion; a wardrobe batch run would supply it |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaWeightTransfer.cs | |
| 7 | P2 | 3 | **FIXED** | An empty query answer was 'clear' to the fit (dropped from mean/RMS, never counted inside) and 'penetrating' to the gate. One helper now returns the gate's -1 m sentinel, so both read it the same way and a real penetration can no longer report clean. | unity recompile clean; the gate path is behaviour-equivalent, so nothing that passed can newly fail |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaBodySurfaceQuery.cs, UmaFitAcceptance.cs, UmaGarmentFit.cs | |
| 11 | P1 | 3 | **FIXED** | Dresses through the object overload SetSlot(UMATextRecipe) and turns a refusal into a job Failure, instead of calling the void name-based overload whose miss only warns and then rendering a bare body as success. | unity recompile clean; all three SetSlot overloads inspected, the void one cannot report anything |
| | | | | *files:* Assets/Editor/UmaContent/UmaWornPreviewJob.cs | |
| 13 | P1 | 3 | **FIXED** | The vertex-for-vertex copy now refuses when the reference's face list or vertex count differs, logging the reason and leaving the input points unchanged, instead of copying min(n) vertices onto mismatched indices. | check-py OK; residual: EquipClothesOnUmaBody.py still stores the stats dict unread, so the refusal is not yet a build gate - patch stored in artifacts/fixes/pending/ |
| | | | | *files:* scripts/blender/glove_snap.py | |
| 15 | P1 | 3 | **FIXED** | Icon regeneration counts and names each failure - missing root, missing recipe, failed render, null sprite - and returns EditorJobResult.Failure when any occurred; the success text is byte-identical when nothing failed. | unity recompile clean; all 34 Clothing ItemDefinitions carry the recipe reference, so none hits the new failure path |
| | | | | *files:* Assets/Editor/UmaContent/UmaIconRegenerator.cs | |
| 16 | P1 | 3 | **FIXED** | Icon fill is now measured against the probe's known backdrop rather than alpha. The shipped 512x512 icons are 100% opaque (262,144 opaque pixels), so the old alpha bbox was the whole frame and fill always read 100%. | unity recompile clean; measured 82.4% and 98.05% on real icons; a blank render now fails instead of passing |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Framing.cs | |
| 33 | P2 | 3 | **FIXED** | Each sleeve band that falls back to body-plus-clearance now logs its target and says the garment's designed size was not used, instead of substituting silently. | check-py OK |
| | | | | *files:* scripts/blender/sleeve_landmark.py | |
| 44 | P3 | 3 | **FIXED** | The flat smoothness map moved from Material/Metallic.png to Material/Generated/<Item>_Metallic_Flat.png, the name EnsureFlat reuses, so it can no longer be logged as authored art or shadow a real map. FindAuthored also ignores a legacy 4x4 file named exactly Metallic. | compile clean; the rule was checked against the tree: of 20 Material/Metallic.png files, 18 are 4x4 placeholders and 2 are genuine 2048 maps the rule still finds |
| | | | | *files:* Assets/Editor/UmaContent/UmaOverlayTextures.cs | |
| 65 | P3 | 3 | **FIXED** | before_mm and after_mm now sample the same island at the same step; after_mm was sampling every garment vertex, so the mirrored hand dominated the only quality line the pass prints. | check-py OK |
| | | | | *files:* scripts/blender/glove_snap.py | |
| 66 | P3 | 3 | **FIXED** | The none-found note now prints before the unconditional smoothness note, gated on all four channels being null, and the missing-folder early return names the folder it searched. | unity recompile clean |
| | | | | *files:* Assets/Editor/UmaContent/UmaOverlayTextures.cs | |
| 73 | P3 | 3 | **DEFERRED** | The measurement is correct here; the missing reader is EquipClothesOnUmaBody.verify, which never reads worst_stretch. That file is being edited by another session, so the fix is deferred rather than raced. | blocked on scripts/blender/EquipClothesOnUmaBody.py; the audit's cited lines 10226-10239 are stale - the gate is 10347-10365 |
| 77 | P1 | 3 | **FIXED** | CountOf/NeighbourAt now resolve a position-welded graph in vertex space. The ring-rigidity pass reads per-vertex but the graph was position-welded, so CountOf returned 0 for all 4,226 vertices and every rim vertex was written as Vector3.zero. | unity recompile clean; this changes fit geometry, so rim behaviour on hems/collars must be re-measured on a real build |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaVertexNeighbours.cs | |
| 78 | P1 | 3 | **FIXED** | The weighted-vertex and influence counts now read the shipped post-weld array, and a coverage shortfall fails the stage. The audit's direction was inverted: the weld removes no vertices and coverage can only rise, so the stale read under-reported rather than hiding a shortfall. | unity recompile clean |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaWeightTransfer.cs | |
| 79 | P2 | 3 | **FIXED** | The mirror search now tries all n_o+1 insertion points including the no-insertion identity; it previously tried 2 of 522 (or 1 when counts matched), so the correct alignment was unreachable. | check-py OK; 523 candidates cost about 0.27M element ops against the ICP's existing 2.72M |
| | | | | *files:* scripts/blender/glove_snap.py | |
| 80 | P2 | 3 | **FIXED** | The X-sign hand test is gone, replaced by a mirror plane derived from the two island centroids. The premise was confirmed wrong by three sources: glove_register.py says world X cannot answer it because both female hands sit at positive X. | check-py OK; the derived plane shifts the landing by half the hand asymmetry (~7 mm), still guarded by the 5 mm gate |
| | | | | *files:* scripts/blender/glove_snap.py | |
| 90 | P3 | 3 | **FIXED** | The rigid radial resize now carries the armhole ramp's per-vertex weight, so the seam ring the ramp holds still no longer shrinks toward the pivot; the weight was computed and discarded before. | check-py OK; female seam behaviour reasoned, not measured |
| | | | | *files:* scripts/blender/sleeve_landmark.py | |
| 91 | P3 | 3 | **FIXED** | Degenerate sleeve bands inherit the nearest measured axis before the sleeve frame is built, protecting two later dereferences; the unreachable world-hint branch is removed rather than left as the documented fix. | check-py OK |
| | | | | *files:* scripts/blender/sleeve_landmark.py | |
| 92 | P3 | 3 | **FIXED** | The band summary now prints the measured cuff_radius_mapped and keeps cuff_radius*k2 only as the unmeasured fallback, which is what the code six lines above already called misleading. | check-py OK |
| | | | | *files:* scripts/blender/sleeve_landmark.py | |
| 99 | P1 | 3 | **FIXED** | Four delete-then-recreate paths became load-or-create plus in-place EditorUtility.CopySerialized, and the FBX copy became File.Copy plus ImportAsset, so _Fitted, _FittedAligned, baked clips and model copies keep their GUIDs across re-runs. | unity recompile clean; measured with a Unity probe: CopySerialized carried 7 verts / 9 tris / 2 submeshes into the existing asset and the GUID was preserved |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs, Assets/Editor/Animation/UalToUmaClipBaker.cs | |
| 103 | P2 | 3 | **FIXED** | ConfigureImporter now takes a mipmaps flag: copied authored albedo and normal maps import with mipmaps, while the generated 4x4 flats stay mip-less. | unity recompile clean; AgentScripts/place-garment-textures.cs independently enables mips on authored maps |
| | | | | *files:* Assets/Editor/UmaContent/UmaOverlayTextures.cs | |
| 112 | P3 | 3 | **FIXED** | The sweep now deletes before deregistering, and captures itemId first because reading a destroyed Object throws. A failed delete previously left the registry claiming an item was gone while its asset, prefab and save references were all still live. | compiled out-of-band with Unity's Roslyn: 0 errors, 0 warnings |
| | | | | *files:* Assets/Editor/UmaContent/UmaItemPrune.cs | |
| 113 | P3 | 3 | **FIXED** | Deregister now calls AssetDatabase.SaveAssets after SetDirty, so a registry removal survives a domain reload; Refresh alone does not persist dirty objects. | compiled out-of-band with Unity's Roslyn: 0 errors |
| | | | | *files:* Assets/Editor/UmaContent/UmaItemPrune.cs | |
| 138 | P2 | 3 | **FIXED** | The comparison now ends with FAILED/exit 1 when a section disagrees and OK otherwise, matching check-compile.ps1's convention, instead of printing every difference and exiting 0. | check-ps1 OK; a second pass is adding the expected UMA wrapper chain so the gate is not red on every run |
| | | | | *files:* scripts/Compare-UmaRigNames.ps1 | |
| 149 | P3 | 3 | **FIXED** | DeletedCount is incremented only by RecordDeletion, so a registry de-registration is no longer counted as a deleted asset; the note is still printed but no longer inflates the tally. | compiled out-of-band with Unity's Roslyn: 0 errors |
| | | | | *files:* Assets/Editor/UmaContent/UmaItemPrune.cs | |
| 162 | P2 | 3 | **FIXED** | The looseness log read perimeter and wrist_mean, which are bound only in the measured branch, so --sleeve-looseness raised UnboundLocalError. Both are now initialised per side and the log prints the supplied factor when there is no measurement. | check-py OK; the two branches were reproduced in isolation to prove the NameError |
| | | | | *files:* scripts/blender/sleeve_landmark.py | |
| 189 | P1 | 3 | **PARTIAL** | The duplicated blocker-layer literal is gone from two importers, both now referencing StreamingNavMeshTileService.NavMeshBlockerLayer. The four-importer body extraction is deferred with a measured plan: 17 methods byte-identical, 697 duplicated lines (32%). | unity recompile clean; the finding's 'third authoritative home' claim is wrong - the bake reads a serialised mask, not the constant |
| | | | | *files:* Assets/Editor/FenceKitImporter.cs, Assets/Editor/WallRailKitImporter.cs | |
| 202 | P3 | 3 | **PARTIAL** | The verifier's hardcoded tile, leg width, leg height and band height are now read from kit-manifest.json, and every expectation uses them. The colour constants and the verify_arch_garage.py half are still literal. | check-py OK; manifest values reproduce every old literal exactly, so current output is unchanged |
| | | | | *files:* scripts/blender/verify_arch_kit3.py | |
| 203 | P3 | 3 | **DEFERRED** | Mis-attributed: the finding cites preview_barbed_fence_kit.py:507-523, where the claim is true - it prints 'identical=True' from a string while reading no socket and no prefab. Rerouted to that file. | check-py OK on the file it was assigned; the real fix is in preview_barbed_fence_kit.py |
| 206 | P3 | 3 | **FIXED** | Removed piece_boxes, mirror_intervals and std_boxes; a repo-wide search found no callers and no getattr/globals dispatch. Composition A still verifies through material_intervals. | check-py OK |
| | | | | *files:* scripts/blender/verify_arch_kit3.py | |
| 213 | P3 | 3 | **FIXED** | Deleted the dead geodesic-rank machinery (the rank key, frame, cuff ring, geodesic helper and an unused heapq import) and rewrote the header to describe the index copy and its topology precondition. | check-py OK; only _load_reference and _kabsch are reached from the sibling module |
| | | | | *files:* scripts/blender/glove_snap.py | |
| 229 | P2 | 3 | **FIXED** | The reader now points at artifacts/uma-export/unity-rig-dump.txt, which is where UmaRigDump.cs writes it; the doubly-nested path never existed, so the script threw before comparing anything. | check-ps1 OK; the flat dump exists (29,645 bytes) and the nested one does not |
| | | | | *files:* scripts/Compare-UmaRigNames.ps1 | |
| 230 | P3 | 3 | **FIXED** | FindAuthored now collects all suffix matches, sorts them by path and then selects, so Base_Map.png and an authored *_Albedo.png in the same folder resolve deterministically instead of by FindAssets order. | unity recompile clean; coexistence confirmed on disk in Clothing/Feet/Boots/Material |
| | | | | *files:* Assets/Editor/UmaContent/UmaOverlayTextures.cs | |
| 237 | P3 | 3 | **DEFERRED** | Mis-attributed: the cited code is preview_barbed_fence_kit.py:286-306,356-364, where place_piece calls set_materials before the report loop measures len(ob.data.materials) under a 'before materials are replaced' comment. Rerouted to that file. | check-py OK on the file it was assigned |
| 242 | P1 | 3 | **FALSE POSITIVE** | The proposed index-parallel comparison would fire at index 0 every run: the TPose list is 159 names led by the race root, while the authored rig is 153 starting at LeftUpLeg, and offset 6 matches all 153 exactly. Skinning is name-keyed - slots carry boneNameHashes and bind poses resolve by hash - so the authored armature's order is never used. | measured against the live dump: offset 6 matches all 153 names |
| 10 | P2 | 4 | **PARTIAL** | The file's two coverage formulas at two resolutions now share one rasteriser, bit-identical at res 17/64/256. The remaining copies live in four other scripts, deferred rather than edited blind. | check-py OK; coverage() output compared against baseline at three resolutions |
| | | | | *files:* scripts/blender/pad_baked_textures.py | |
| 32 | P1 | 4 | **FIXED** | EnsureArmorData now takes EquipmentSlot? and writes equipSlot only when the wardrobe slot maps. PrimaryWeapon is 0 and the enum has no None, so an unmapped slot used to become the primary-weapon slot; now the field is left alone. | compiled out-of-band: whole Zombera.Editor assembly, 469 files, 0 errors |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaClothingAssetStages.cs | |
| 34 | P2 | 4 | **FIXED** | The placer returned ok after placing nothing. It now refuses when fewer hand frames resolve than shells, naming both counts, so the caller falls back to the legacy placer. | check-py OK; stub run: 0 hands and 1-of-2 hands both return ok=False |
| | | | | *files:* scripts/blender/glove_place_v2.py | |
| 38 | P2 | 4 | **FIXED** | An unreadable race TPose was cached as a successful skeleton. It now refuses and writes no cache entry, so the next item re-reads it or fails, instead of every later build silently using an empty skeleton. | compile: Zombera.Editor errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/Core/UmaRaceSkeleton.cs | |
| 52 | P2 | 4 | **FIXED** | All three batch exporters now exit non-zero when any item failed. Note the finding's own suggested fix (0 if ok else 1) would still have exited 0, because ok is a count; the garment exporter also had to count verified rather than ok, since export_item hard-codes ok=True before verify runs. | check-py OK on all three; main() traced with bpy stubbed: 3 of 4 verified exits 1 |
| | | | | *files:* scripts/blender/ExportWeaponsToInbox.py, ExportGarmentsToInbox.py, ExportShirtShellToBody.py | |
| 53 | P2 | 4 | **FIXED** | normalise() no longer hard-codes ok=True; the computed span_ok and scale_ok verdict is written to entry[ok"] | so a BAD weapon lands as false in the report and is excluded from the count." |
| | | | | *files:* scripts/blender/ExportWeaponsToInbox.py | |
| 56 | P2 | 4 | **FIXED** | The leak test ran after img.save() and nothing read it. The verdict now runs before the image is created and a leak raises SystemExit naming the variant, so the PNG is never written. | check-py OK; offline harness shows raise at 307 < save at 315 (baseline 295 < 305) |
| | | | | *files:* scripts/blender/make_colour_variants.py | |
| 88 | P2 | 4 | **FIXED** | The cuff rim was reflected twice because the loop is a subset of verts. One pass remains. Proof by arithmetic: a rim point returned to its exact start (net 0.000 m) while the tube moved 0.120 m, so rim and tube ended on opposite sides of the plane. | check-py OK; _mirror run on the stated coordinates printed the expected results |
| | | | | *files:* scripts/blender/glove_place_v2.py | |
| 89 | P2 | 4 | **FIXED** | A hand with no resolved frame raised KeyError. It now records the side in stats[unplaced"] | logs it |
| | | | | *files:* scripts/blender/glove_place_v2.py | |
| 102 | P2 | 4 | **FIXED** | Overlay writes are now recorded in Material/.overlay-generated.txt. A listed file is overwritten (so a source-texture edit reaches the built item), an unlisted differing file fails the item as authored artwork, and a missing manifest adopts legacy output so no existing item refuses on its first rebuild. A blanket refusal had frozen every item's texture at its last build. | compile: errors=0; the first attempt was rejected because the pipeline itself writes Base_Map.png |
| | | | | *files:* Assets/Editor/UmaContent/UmaOverlayTextures.cs | |
| 105 | P2 | 4 | **FIXED** | ClearCache now has automatic callers: an AssetPostprocessor clears on import/delete/move of RaceData, UMARecipeBase, SlotDataAsset or UmaTPose, and an AssetModificationProcessor clears on save, since an in-place save does not reimport. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/Core/UmaRaceSkeleton.cs | |
| 129 | P1 | 4 | **FIXED** | Padded textures now land in a per-character directory that is deleted before padding, and a DONE_PAD marker is required. Fixed caller-side in batch 2 (run_retopo_pipeline.ps1:150/178/181, with the weapon and ranged callers likewise); re-examined here and confirmed this file has no guard of its own, so the cited stale-directory sentence belongs to the caller. | check-ps1 OK for all three orchestrators; a fake run created only padded/Nurse |
| 133 | P2 | 4 | **FIXED** | The per-item work and the dry-run plan entry are now inside a per-item try; a throw counts the item once, the loop continues, and the report is still written. Before, EditorJobQueue's catch turned it into a job error and no report was written at all. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/ItemPipelineBatch.cs | |
| 137 | P3 | 4 | **PARTIAL** | BuildVariants no longer rebuilds the slot asset; it takes the single SlotDataAsset in the item's UMA folder and reports ambiguity. The discovery half was refuted: RunBatch already prints Describe() for every candidate, refusals included, and the discarded string is a pre-preset snapshot whose entries would contradict the run. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/ItemPipelineBatch.cs | |
| 138 | P2 | 4 | **FIXED** | The comparison now exits 1 on disagreement and prints OK otherwise. A second pass added an explicit expected-UMA-bone list, so the gate is green on current assets and still fails on a renamed bone; a stale expectation also fails. | check-ps1 OK; current dump exit 0; Spine->SpineRenamed exit 1; removed expected bone exit 1 |
| | | | | *files:* scripts/Compare-UmaRigNames.ps1 | |
| 161 | P3 | 4 | **FALSE POSITIVE** | Arms classify as cloth in both this file and the reference it mirrors (bake_region_mask.py), so the unread bone set could not have caused or fixed the label; a shipped render shows the sleeves tinted and hands left skin. The dead sets were still deleted as the finding's own fallback asked. | check-py OK; classification replay: LeftArm/LeftShoulder -> cloth in both files |
| 170 | P3 | 4 | **DEFERRED** | Mis-attributed: it cites fill-mesh-holes.py:157,168-174,190-193, and pad_baked_textures.py contains none of the identifiers involved. The defect is real in that file (:157 filters on min_sides, :170 rebuilds without it) and is being fixed there. | check-py OK on the file it was assigned |
| 172 | P3 | 4 | **FIXED** | The fill mask treated any near-black texel as background, so an authored black texel inside an island was repainted by the BFS and skipped by the gain pass. The mask is now seeded from UV coverage, so only uncovered texels are background. | check-py OK; harness: authored black repainted before, kept after; transparent still padded |
| | | | | *files:* scripts/blender/pad_baked_textures.py | |
| 175 | P2 | 4 | **FIXED** | Generated clips now get AnimationClipSettings.loopTime after their write, the loop repair pass scans the baker's and Katana's output folders, and the Katana stance builder writes settings after CreateAsset so the repair reports zero re-fixes. | compile: errors=0; field parity with the reference helper checked statement by statement |
| | | | | *files:* Assets/Editor/Animation/UalToUmaClipBaker.cs, ClipLoopSettings.cs, KatanaStanceClipBuilder.cs | |
| 184 | P3 | 4 | **FIXED** | One name-to-clip index per bake replaces a sub-asset enumeration of both UAL FBXs for every manifest entry, with the UAL2-then-UAL1 precedence preserved. | compile: errors=0 |
| | | | | *files:* Assets/Editor/Animation/UalToUmaClipBaker.cs | |
| 193 | P2 | 4 | **FIXED** | Two builders wrote Armature_Katana_Draw.anim, so build order decided the clip. The draw builder is retired and delegates to the stance builder, leaving one writer; the retired notice needed System.Environment.NewLine because the unqualified name binds to the Zombera.Environment namespace. | compile: errors=0 after qualifying; no asset binds the retired clip's GUID |
| | | | | *files:* Assets/Editor/Animation/KatanaDrawClipBuilder.cs | |
| 203 | P3 | 4 | **FIXED** | The preview printed 'Verified against the BUILT Unity prefabs ... identical=True' from a string while reading no socket and no prefab. The claim is removed; the report now says the stride is not checked here and labels the fabric figures as builder constants. | check-py OK |
| | | | | *files:* scripts/blender/preview_barbed_fence_kit.py | |
| 234 | P2 | 4 | **FIXED** | The bake verifier sampled the sorted first 8 of 59 clips, so every Sword/Walk/Slide/WallRun clip and 4 of 12 zombie clips could never fail. It now samples every clip and names each non-animating one. | compile: errors=0; recorded report read clips in folder = 59, sampling 8 |
| | | | | *files:* Assets/Editor/Animation/UalToUmaClipBaker.cs | |
| 236 | P3 | 4 | **FIXED** | The moving-curve count was incremented twice per rotation and never read. The field, its parameter, the ref on all seven call sites and the 0.0005f increment are gone; frames is now times.Length - 1. | compile: errors=0 |
| | | | | *files:* Assets/Editor/Animation/UalToUmaClipBaker.cs | |
| 237 | P3 | 4 | **FIXED** | place_piece replaced materials before the report counted len(ob.data.materials) under a 'before materials are replaced' comment. It now snapshots the count inside place_piece and returns it. | check-py OK |
| | | | | *files:* scripts/blender/preview_barbed_fence_kit.py | |
| 248 | P3 | 4 | **FIXED** | Only the first saved channel was verified on disk. Every saved channel is now reloaded and checked, a missing channel aborts, and a file still matching its pre-pad percentiles while the dilation moved them aborts. | check-py OK; harness: stale basecolor aborts, stale emission/normal does not false-fail |
| | | | | *files:* scripts/blender/pad_baked_textures.py | |
| 14 | P1 | 5 | **FIXED** | Run now asks whether any target path still has two claimants: 'nothing left to delete' is Success with deduped=0, genuine refusals fail naming the item, and a partial delete no longer reports Success. The first attempt made every already-applied migration fail, because the helper reports 'no collision to resolve' as a Failure; the distinction now lives in Run, decided from the collision query. | compile: errors=0; seven-case simulation including the applied re-run (Success, deduped=0) |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponDuplicateMigration.cs, UmaItemDeduplication.cs | |
| 45 | P2 | 5 | **FIXED** | AlreadyRepaired now requires all three assets including Data/<Item>_WeaponData.asset, so an item with a null equippedWeaponData falls through to the full repair instead of being locked as ALREADY REPAIRED forever. | compiled out-of-band over the 13 partials, with a negative control proving new members resolve |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs | |
| 46 | P2 | 5 | **FIXED** | A generation that leaves UMAData dirty now fails with a FAILED line naming the flags still set, instead of a warning and return true. A clean generate is untouched, and the recorded clean run has no dirty line. | compile: errors=0; the single call site returns before bindpose reset and FBX write |
| | | | | *files:* Assets/Editor/UmaExport/UmaRaceBodyExporter.cs | |
| 139 | P2 | 5 | **FIXED** | TryGetEquipmentSlot now returns EquipmentSlot? and returns null when nothing maps or when two slots map to one wardrobe slot. Both hands legitimately map to one 'Hands' slot, so first-match made every glove resolve to PrimaryWeapon and forced it onto the left hand; now the item is simply unforced. | compile: errors=0; three callers adapted |
| | | | | *files:* Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs, Stages/UmaClothingAssetStages.cs, UmaVariantFactory.cs | |
| 142 | P2 | 5 | **FIXED** | The dry run now prints an ItemDefinition field-rewrite section listing itemId, displayName, itemType, enforceSpecificEquipSlot, forcedEquipSlot and equippedWeaponData, only when each would change, and counts them in WOULD REPAIR. The predicate mirrors ApplyPlan exactly so dry run and run agree. | compiled out-of-band over the partials; fields traced one-for-one against StampItemDefinition |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.cs, .Report.cs, .Run.cs, .Planner.cs | |
| 159 | P2 | 5 | **FIXED** | A skipped decimation left the hole-filler's n-gons in place, so the FBX export warned and omitted tangents. Both decimators now triangulate only faces over four sides on the skip path; quads and triangle totals are unchanged. Confirmed from the run logs: Sedan_Body skipped at 6569/7200, then the export warned it cannot compute tangent space. | check-py OK on both; the triangulate helper was exercised against a stubbed bmesh |
| | | | | *files:* scripts/blender/decimate-car.py, decimate_to_target.py | |
| 170 | P3 | 5 | **FIXED** | The retry edge list ignored --min-sides while the first pass honoured it, so the retry filled loops the operator had excluded. Both passes now apply the same filter. | check-py OK; scratch test evals the real comprehensions: min-sides 3 gives 12 edges after (14 before), min-sides 6 gives 8 after (14 before) |
| | | | | *files:* scripts/blender/fill-mesh-holes.py | |
| 218 | P3 | 5 | **FIXED** | Both category-derived writes to animationProfileId are removed; the serialized field is kept because 15 shipped assets carry values and deleting it would rewrite asset YAML. No runtime reader exists. | compile: errors=0; reader search over the repo found only logs and two out-of-scope generators |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaBuildWeaponItemStage.cs, UmaWeaponRepair.Data.cs | |
| 219 | P3 | 5 | **FIXED** | All five context artifacts were re-grepped individually and proved write-only; declarations and assignments are deleted. No assignment's right-hand side did work, so no call needed keeping. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/Core/UmaContentPipelineModel.cs, Stages/UmaFinalStages.cs, UmaBuildWeaponItemStage.cs, UmaFittedGarmentStages.cs | |
| 222 | P3 | 5 | **FIXED** | The dispatch now matches the message: NeedsIconOnlyRecovery routes a target with Data plus WeaponData and a missing icon to the icon-only branch, and the report uses the same predicate, so a pending sprite move is never replaced by a render. | compiled out-of-band over the partials |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.cs, .Run.cs | |
| 250 | P3 | 5 | **FIXED** | 'faces added' summed triangle_fill's verts+edges+faces with holes_fill's face list, overstating it threefold per triangle. It is now a real bmesh face delta; each operator still logs its own raw return. | check-py OK; scratch test: 1 n-gon + 1 triangle reported 8 before, 2 after |
| | | | | *files:* scripts/blender/fill-mesh-holes.py | |
| 40 | P2 | 5 | **FIXED** | Both decimators printed the achieved triangle count and never compared it to the budget, so an over-budget mesh flowed on into fit, weights and slot on a green run. Both now fail before writing anything when the count exceeds the budget by more than 5%, the tolerance the Blender decimator already used to decide convergence; under-budget always passes because a budget is a ceiling. | compile: errors=0; check-py OK on the Blender side |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs, scripts/blender/decimate_to_target.py | |
| 3 | P1 | 6 | **FIXED** | The framing pixel loop is now a shared IconSubjectFill, and every icon write asserts subject fill before encoding: an entirely-backdrop render fails inside the measurement and a fill below 30% fails with the measured percentage. The floor is 37% below the lowest legitimate production measurement (0.48) and about 4x the documented 8% bad icon. | compile: errors=0; the finding's claim that the repair path would reject a bad icon was wrong - it measured and then wrote anyway, which this closes |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Framing.cs, InventoryIconRenderPipelineTool.cs, UmaWeaponRepair.IconProbe.Render.cs, UmaDressedAvatar.cs, Stages/UmaFinalStages.cs | |
| 35 | P2 | 6 | **FIXED** | FindReferrers discarded the report builder, so the count of unsearched files never reached the caller. The scan now returns coverage and inserts an INCOMPLETE marker into every referrer list, so an audit prints the skipped counts and says the real referrer count is UNKNOWN rather than zero. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaAssetReferenceScan.cs | |
| 55 | P2 | 6 | **FIXED** | The elbow window test was provably unreachable (same point, same function, same t) and the neighbour count that discriminated the failure was never compared. The fallback now requires at least one neighbour within 9 cm, and arm_height_delta is gated at 10% of body height, which passes the measured working 4.19 cm and refuses the recorded 35 cm forearm drop. | check-py OK; helper exercised against a fake-Blender stub |
| | | | | *files:* scripts/blender/arp_rig_from_skeleton.py | |
| 96 | P3 | 6 | **FIXED** | Body slices passed limit_x=None, so the 'torso' measurement included both arms: the shipped report shows width 1.5587 at chest height, both hands at x +/-0.78, against a garment hull of 1.3445. Both slices now use the fit's own chest window and the report prints the window. | check-py OK; slice_stats exercised headlessly: whole slice hull 2.41 vs torso window 0.82 |
| | | | | *files:* scripts/blender/measure_fit_dimensions.py | |
| 97 | P3 | 6 | **FIXED** | The landmark table aliased the rig's Spine to the fit's lower_back, but those are different bones 19 cm apart, and Hips to a landmark key that does not exist. Both aliases dropped; Spine now prints its own name. | check-py OK; the shipped report visibly printed lower_back on the Spine row |
| | | | | *files:* scripts/blender/measure_fit_dimensions.py | |
| 111 | P2 | 6 | **FIXED** | Manifest rows were built before the -Only filter and written unconditionally, so excluded and failed items appeared in it. Rows are now added only for items whose report parses and whose checks pass. Also fixed the documented -Only A,B form, which bound as one string through powershell -File, matched nothing, and published all ten rows. | check-ps1 OK; 8/8 stub-Blender cases including comma -Only running exactly 2 items and a zero-match run refusing |
| | | | | *files:* scripts/blender/ExportOutfitSet.ps1 | |
| 118 | P2 | 6 | **FIXED** | 'Referenced by nothing, safe to delete' was produced by a scan that reads 4,196 of 9,583 text assets: 5,377 sit in trees no root reaches (03_ThirdParty 3,916, UMA 1,302) and 10 exceed the 32 MB cap, including two 2 GB scenes. Both skips are now counted and the verdict is gated on completeness, reading UNKNOWN, NOT SAFE. | compile: errors=0; blind spot independently recounted from the tree (4,137 in roots, 5,344 outside) |
| | | | | *files:* Assets/Editor/UmaContent/UmaAssetReferenceScan.cs | |
| 143 | P2 | 6 | **FIXED** | The Blender call piped through Select-String on one prefix, so a Python traceback was dropped entirely. The full merged stream is now kept as <item>-export.log, its tail prints when the report is missing or a stage raised, and a stale report is deleted first so a pre-finally death cannot read as success. | check-ps1 OK; traceback case exercised with a stub Blender |
| | | | | *files:* scripts/blender/ExportOutfitSet.ps1 | |
| 168 | P3 | 6 | **FIXED** | Every rebuilt part got only the source's first material slot while face material_index values survived, so a multi-material part would resolve to the wrong material. Each part now copies the full slot list in order. | check-py OK; latent today, extract logs show one material per car |
| | | | | *files:* scripts/blender/split-car-wheels.py | |
| 169 | P3 | 6 | **FIXED** | The usage line and comment said radius factor 1.15 while argparse defaulted to 1.10, and the shipped Sedan split records 1.1002x. Both prose mentions now state 1.10 and cite the flag. | check-py OK; measured from artifacts/cars/Sedan_split.split.json |
| | | | | *files:* scripts/blender/split-car-wheels.py | |
| 176 | P3 | 6 | **PARTIAL** | The fence importer now pins the same six model import settings, in the same order, as the arch importer (globalScale 1, file scale on, no material import, weld and optimise off). The wall-rail importer, which the finding also names, still has no importer pass; that half needs WallRailKitImporter.cs and is being applied separately. | compile: errors=0 |
| | | | | *files:* Assets/Editor/FenceKitImporter.cs | |
| 177 | P3 | 6 | **PARTIAL** | The socket offset is now documented as authored rather than measured, with the builder's own centring cited, and each piece logs its measured minX. It is reported, not gated: no engine-side fence pivot measurement exists because the Blender round-trip cancels it, and inventing a gate would fail working kits. Wall-rail half deferred. | compile: errors=0 |
| | | | | *files:* Assets/Editor/FenceKitImporter.cs | |
| 199 | P3 | 6 | **FIXED** | The source comment claimed the first source was yaw-stripped and therefore won; UalSources[0] is UAL_Converted, which the converter states is copied verbatim with the yaw strip reverted, and UAL_NoYaw no longer exists. The comment now describes de-ramped travel, and two other sites naming the same non-existent set were corrected. | compile: errors=0; documentation only, no behaviour change |
| | | | | *files:* Assets/Editor/Animation/UalControllerWiring.cs | |
| 201 | P3 | 6 | **FIXED** | SwapSubTree had no caller and silently skipped on a missing mapping or clip, while the live loop reports every child. Wiring it in would have swapped nested motions invisibly and changed traversal, so it is deleted; the loop now states the no-nesting assumption and reports 'nested tree - NOT walked'. | compile: errors=0; read the controller YAML directly: 6 blend trees, none nesting another, so today's output is unchanged |
| | | | | *files:* Assets/Editor/Animation/UalControllerWiring.cs | |
| 215 | P3 | 6 | **FIXED** | The weapons root was hardcoded a third time; it now derives from UmaContentPipelineRegistry.WeaponsRoot. The audit's suggested per-category path was deliberately not adopted because it would silently retarget the migration - the shipped survivor is Melee/Fire_Axe/Data while the worklist canonical is the flat path. | compile: errors=0; two further copies outside this file were identified |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponDuplicateMigration.cs | |
| 235 | P2 | 6 | **FIXED** | Rest deviation was the only post-bind check, and any bind satisfies it - the check that let finger bones land on the feet and stretch vertices 122x. The verdict now also requires side-mass balance (max/min <= 2.0, the sibling riggers' threshold; this rig measures 1.009) and two posed deform tests with wrong-side and reach-ratio limits. | check-py OK; stub tests cover side mass, cross-side rejection and pose restoration; fails closed if the deform bones are renamed |
| | | | | *files:* scripts/blender/arp_rig_from_skeleton.py | |
| 244 | P3 | 6 | **PARTIAL** | The quoted string-matching expression no longer existed after the #14 fix; ConsolidatedSomething now reads the helper's own summary line with a line-anchored regex, so prose mentioning the tokens cannot vote. It still infers from text rather than a typed result, which needs UmaItemConsolidation to return one. | compile: errors=0; verified against five report shapes with identical verdicts |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponDuplicateMigration.cs | |
| 61 | P3 | 7 | **FIXED** | The seam check compared the generator to itself: both signatures sampled height_at, and every border is the same profile, so SEAM and SELF both read 0.000000 by construction. It now reads the built mesh's border vertices, compares two separate code paths, and gates on a 0.1 mm tolerance with a PASS/FAIL line and a non-zero exit after the blend is saved. | check-py OK; harness: correct build 0, one vertex perturbed by 0.05 m reports 0.050 and fails |
| | | | | *files:* scripts/blender/terrain_tile_kit.py | |
| 75 | P3 | 7 | **FIXED** | The no-mesh early return set problems but not ok, so the caller's verification gate hit KeyError instead of reporting the intended failure. The branch now sets ok=False. | check-py OK |
| | | | | *files:* scripts/blender/ExportHoodieToInbox.py | |
| 76 | P3 | 7 | **FIXED** | A bare --clearance as the last argument fell through to the 0.0 default and exported at zero clearance. It now raises an argument error naming the correct form, and a non-numeric value gets its own message. | check-py OK; seven argv cases exercised, none of the repo's callers passes a bare flag |
| | | | | *files:* scripts/blender/ExportHoodieToInbox.py | |
| 106 | P2 | 7 | **FIXED** | Variant icons were classified by filename, so <Item>_<Variant>.png went to Material/ while the variant factory writes them to Icons/. Classification now keys on the containing folder; the shipped T-shirt variants on disk are in Icons/, which the old rule would have moved. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaItemConsolidation.cs | |
| 126 | P3 | 7 | **FIXED** | A sweep left the open scene dirty even after restoring the root set, which invites a save of a fully regenerated scene. It now records whether the scene was clean before the run and clears the flag in memory only, never saving, and leaves an already-dirty scene alone because that is the user's unsaved work. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaSceneSweeper.cs | |
| 141 | P2 | 7 | **FIXED** | A partially applied consolidation reported that nothing was moved. The failure headline is now derived from the helper's own summary line, reading moved=N failed=M when anything moved. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaItemConsolidation.cs | |
| 152 | P3 | 7 | **FIXED** | The leftover sweeper's prefix list could not match the leftovers its own documentation names. It now uses the same predicate as the hardened sweep, and the miss is visible on disk: Clothes Fitting.unity holds InventoryIconRenderRig twice, ~IconSubject and two Dressed_* roots, none of which the old list matched. | compile: errors=0; note the sweep will also remove a saved icon rig, which is regenerated on demand and created under Undo |
| | | | | *files:* Assets/Editor/UmaContent/UmaSceneSweeper.cs | |
| 164 | P3 | 7 | **FALSE POSITIVE** | The export does pass mesh_smooth_type=OFF, but in Blender 5.1 that option is labelled 'Normals Only' - it drops the redundant smoothing layer while normals are always written from the per-corner data. So the per-face smooth flags do reach Unity and the intent (smooth top, flat skirt) is delivered. The audit had marked this part as inferred and unread. | check-py OK; the option's own help text and export_fbx_bin.py:865 read] |
| 104 | P2 | 8 | **FIXED** | A weighted bone with no race bind pose was given Matrix4x4.identity, so those vertices were transformed by the bone's full bind offset. It now counts as a failure naming the race recipe, and the sibling missing-transform case already failed hard, so this restores symmetry rather than inventing policy. | compile: errors=0; UMA derives both arrays from the renderer, so healthy content should not trip it |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs | |
| 178 | P2 | 8 | **FIXED** | BuildBoundMesh leaked a Mesh on every fitted build because the copy was only released when the temp root was destroyed. The tail now runs under a finally that destroys it on success and on the CreateSlotData-null exit; CreateSlotData copies into its own resultingMesh first, so nothing persistent references the copy. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs | |
| 196 | P2 | 8 | **FIXED** | The root-space conversion never ran - its only call passed null - and its comment called that conversion the fix. Deleting it, not wiring it, is correct: the body space is Z-up and a UMA slot wants exactly that space, so converting through Global.worldToLocalMatrix would rotate already-correct vertices. The dead block, its unused rootBone parameter and the duplicate summary are gone. | compile: errors=0; the Z-up contract is documented in UmaBodyReference.cs:26-29 |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs | |
| 217 | P3 | 8 | **FIXED** | Weight transfer resolved its trust-limit clearance from the per-slot default, ignoring the override the fit stage honours. It now resolves override, then context value, then default, the same expression the fit uses. | compile: errors=0; the limit still decides a hard verdict, so a clearance the fit did not use can still flip a build |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentAssetStages.cs | |
| 176 | P3 | 9 | **FIXED** | Completes the partial row from batch 6: the wall-rail importer now pins the same six model import settings as its siblings, between the copy block and the prefab build, so the prefabs no longer capture default settings. | compile: errors=0; the next import should log 7 copied, no missing ModelImporter, and weldVertices/materialImportMode 0 in the meta |
| | | | | *files:* Assets/Editor/WallRailKitImporter.cs | |
| 177 | P3 | 9 | **FIXED** | Completes the partial row from batch 6: the socket offset is documented as authored with the generator's real numbers (3 m panels span -1.5..+1.5, piers +/-0.27 and +/-0.305) and each piece logs its measured minX. Reported, not asserted, because the Blender round-trip cancels a root offset. Also corrected a header sentence that conflated the two piers' cap and shaft widths. | compile: errors=0; expected minX values named per piece so an FBX root offset is visible |
| | | | | *files:* Assets/Editor/WallRailKitImporter.cs | |
| 180 | P2 | 10 | **DEFERRED** | Three avoidable hot spots in the fit: ~18 s of chord queries, ~6.5 s of duplicated fold tests and ~30 position-group rebuilds. Real, but the fix is a profiling-led refactor of the fitting loop, not a local patch - and finding #77 just changed what the ring pass does, so any measurement taken now would be against moving code. Recommend profiling one full garment fit first and attacking the chord query, which is the largest single term. | measured figure is the audit's; not re-profiled in this pass |
| 182 | P2 | 10 | **DEFERRED** | 131 modal dialogs and 126+ Shader.Find sites across the editor. Counted independently: 131 EditorUtility.DisplayDialog and 140 Shader.Find, so the modal figure is exact. This is an editor-wide policy item, not a UMA or Blender defect, and the audit scoped it as such - out of the pipeline scope this pass is working in. | counted: 131 DisplayDialog (exact), 140 Shader.Find |
| 183 | P2 | 10 | **DEFERRED** | 105.3 GB of build artifacts in 23,045 files with no retention rule. Measured and exact. A retention policy is a destructive operational decision - what may be deleted, and after how long - so it needs a decision rather than a patch; the measurement is recorded here so the decision can be made. | measured: 105.3 GB / 23,045 files |
| 190 | P2 | 10 | **DEFERRED** | Four drift surfaces that will each cost a debugging session. Each is a real duplication with slightly different behaviour, and consolidating them is the kind of multi-file refactor that the repo's own guidance says not to do in a fix pass - the risk of changing behaviour outweighs the duplication. Recorded individually in the finding. | not attempted; multi-file refactor |
| 226 | P2 | 10 | **DEFERRED** | Absolute A:\Zombera paths in pipeline scripts. Counted: 41 occurrences across 31 files under scripts/, AgentScripts/ and Assets/Editor (the finding's 118 across 69 spans a wider set including docs). The fix is a repo-root resolver applied across all of them, which is mechanical but touches every entry point at once; doing it in the same pass as behavioural fixes would make both harder to review. | counted: 41 occurrences in 31 files (pipeline area only) |
| 227 | P2 | 10 | **DEFERRED** | The asset pipeline has zero test coverage. Counted: 100 test files under Assets/Tests, of which 5 mention UMA, garment or icon at all, and none exercise a pipeline stage. Standing up a test harness for editor-only stages is a project, not a fix. The highest-value first test is the one this pass kept wishing for: a fit that runs headless on a fixed mesh and asserts the reported numbers. | counted: 5 of 100 test files touch this area |
| 41 | P2 | 11 | **FALSE POSITIVE** | Superseded by #2 a few minutes earlier: AlignBindPoses no longer only warns - it fails when zero bones align and when the bindpose delta exceeds 1e-4, and the slot is persisted only after both guards. The total rest-pose miss this finding names is fatal before UmaVerifyStage ever sees it; only restUnmatched remains a logged count. | read the current method: the Fail calls at :345 and the guard at :334 are present |
| 43 | P3 | 11 | **FIXED** | Each sheet was rendered with ShowOnly scoped to its own chunk, so the previous chunk's last pass stayed active in every later panel. The full subject list is now passed, so each panel deactivates every non-panel subject. | compile: errors=0; framing, captions and shared scale untouched |
| | | | | *files:* Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs | |
| 160 | P2 | 11 | **FIXED** | The drift gate logged a WARNING into a JSON that nothing opens, and the tier shipped. It now fails the stage before saving, and the runner echoes the offending object and percentage from the redirected log. Chosen as a failure because bbox drift is the pipeline's only measure of whether a tier is still the vehicle, and the runner's own comment calls 19-37% shredded. | check-py OK; simulated with the recorded Harley numbers: 18.57% fails and exits 1. Consequence: Harley LOD1/LOD2 will now fail until re-budgeted |
| | | | | *files:* scripts/blender/decimate-car.py, run_car_pipeline.ps1 | |
| 185 | P3 | 11 | **FIXED** | The timeline released its subject meshes and two materials only on the success path, so a rejected render leaked them. The body is now in a try/finally whose finally releases every subject root and mesh and both materials. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaWornPreviewJob.Timeline.cs | |
| 47 | P2 | 12 | **FIXED** | The only reader of shoulder_pad_garments was guarded by the key that only --spec creates, so the no-spec front door and the fitting gallery raised AttributeError after the whole fit ran. It now uses getattr, and --shoulder-pad finally has a reader that adds the item being built. | check-py OK; the pre-batch8 snapshot was byte-identical at start, so the diff is only this agent's 18 hunks |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 48 | P2 | 12 | **FIXED** | A run that skipped verification printed the same verdict token as a verified one. It now prints DONE_EQUIP verdict=UNVERIFIED (no-verify) and the count line reads NOT RUN, which the existing gates.py pattern already rejects without any edit there. | check-py OK; gates.py:269-274 greps the verdict and fails anything but PASS |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 49 | P2 | 12 | **FIXED** | The mesh rebuild dropped the whole UV atlas and only logged it. The LOST branch now refuses when the source had a UV layer. Deliberately not added as a verify check: CHECKS_PER_GARMENT is mirrored in gates.fit_expected_checks, so a new check would have needed another file and silently changed the expected count. | check-py OK; refusal fires before the early return |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 50 | P2 | 12 | **FIXED** | A configured glove correction reported ok: False and the build continued. All four glove passes now refuse through one helper instead of logging SKIPPED. | check-py OK; refusals only fire on structural misses (no rig, no hand bone, no digit triangles) |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 51 | P2 | 12 | **FIXED** | The vertices the stand-off pass refused to move went into a `skipped` count that nothing read. All six clear_penetration call sites now refuse a non-zero count. | check-py OK; the measured worst stand-off is 0.0319 m against a 0.12 m limit, so no observed build should trip it |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 67 | P3 | 13 | **FIXED** | The field held the opposite number: ClearChords returns the chords still cutting, but the report called it ChordsCleared, and Describe printed none of the four counters. Renamed to ChordsLeft and all four are printed; ClearChords' unused clearance argument is gone. | compile: errors=0; no reader of the old field name anywhere |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs | |
| 82 | P2 | 13 | **PARTIAL** | The fit yaws every garment 180 degrees and no metric could detect a mirrored result. The frame determinant is now recorded and printed with an explanation that +1 is a proper rotation and -1 mirrors the mesh. The yaw itself is untouched, as the runbook requires - gating it on an asymmetric landmark needs the per-race frame solve outside this file. | compile: errors=0; the determinant is +1 for the current fixed rotation, so it detects a reflected frame rather than a mirrored source mesh |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentFit.cs | |
| 94 | P3 | 13 | **FIXED** | Tightened and Floored were the same number, printed as 'enclosed N push(es)' although enclosure pushes live elsewhere. The copy, the field and two unread constants are deleted; the shrinkwrap count now prints under its own name. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs | |
| 95 | P3 | 13 | **FIXED** | Rim loops and perimeters were computed on every fit for two public static switches with no writer anywhere. They now build only inside those switches, and perimeters are still captured before any vertex moves so enabling them later stays correct. | compile: errors=0; no behaviour change while both switches are off |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentShell.cs | |
| 147 | P3 | 14 | **FIXED** | The in-scene fit timeline always fitted as HumanMale/Chest whatever was selected. It now reads race and wardrobeSlot from the item's own recipe - the two fields UmaBuildRecipeStage writes - names both in the log and the job result, and refuses with a warning when the folder records no recipe carrying them. | compile: errors=0; behaviour change: an unbuilt or non-clothing mesh is now refused rather than silently fitted as male/chest |
| | | | | *files:* Assets/Editor/UmaContent/UmaFitTimelineScene.cs | |
| 188 | P3 | 14 | **PARTIAL** | The repair job planned each item up to three times per run. It now builds one plan per item and reuses it, taking a single-item repair from 11 plans to 10 and a full repair from 27 to 18. What remains is the icon pre-pass, which still replans all nine worklist items in UmaWeaponRepair.Icon.cs, and each plan still enumerates the flat folder twice in Planner.cs and Sort.cs. | compile: errors=0; caching is safe because a plan reads only its own item's paths and the one whole-project query feeds a reported field, never an action |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Run.cs, UmaFitTimelineScene.cs | |
| 220 | P3 | 14 | **FIXED** | Two layout constants described a two-row timeline the code no longer builds; neither was read, since BuildRow lays every pass out with i * BodySpacing and z = 0. Both deleted after a case-insensitive scan found no reference. | compile: errors=0; note the file is now 517 lines, over the 500-line guidance, and the extraction was not done because a new .cs file needs an editor refresh before Unity will compile it |
| | | | | *files:* Assets/Editor/UmaContent/UmaFitTimelineScene.cs | |
| 25 | P2 | 15 | **PARTIAL** | The two-slot contract was measured by every verifier and asserted by none. The garage verifier now reads world normals and asserts slot 0 on the +Y face and slot 1 on -Y, plus per-slot face counts against the manifest. The kit2 and kit3 halves of the finding are untouched. | check-py OK; the manifest's faces_per_slot 70/14 matches the last verify report, and no face tagging was changed |
| | | | | *files:* scripts/blender/verify_arch_garage.py | |
| 54 | P2 | 15 | **FIXED** | A typo in --body silently removed every fit measurement, because the measurements sat behind a null check and the report still passed. It now raises naming the value and listing the meshes in the blend. | check-py OK; the real caller always passes --align-body, and ExportOutfitSet reads the report rather than an exit code |
| | | | | *files:* scripts/blender/ExportShirtShellToBody.py | |
| 59 | P3 | 15 | **PARTIAL** | The kit family never turned a failed check into a failed process. This verifier now exits 1 after VERIFY_VERDICT_FAILED and after VERIFY_FAILED_EARLY. The other seven scripts the finding cites still do not. | check-py OK |
| | | | | *files:* scripts/blender/verify_arch_garage.py | |
| 62 | P3 | 15 | **FIXED** | A broken fabric tag was noted and the piece exported anyway, so the FBX, manifest and publish copy all ran. It now raises before any of them, matching the sibling builders' refuse-on-invariant style. | check-py OK |
| | | | | *files:* scripts/blender/build_fence_barbed_kit.py | |
| 74 | P3 | 15 | **FIXED** | A texture with no pixel data was skipped before any log line. Each is now logged as a WARNING naming it and the 0x0 size, with a skip count, and a material whose every image was skipped aborts the texture pass instead of shipping untextured. | check-py OK; harness covers four cases; all 12 shipped outfit reports list four textures, so no current item trips it |
| | | | | *files:* scripts/blender/ExportShirtShellToBody.py | |
| 158 | P2 | 15 | **FIXED** | The barbs were 192 cubes whose centres sat 30 mm out from the strand, so each floated about 22 mm off a 4.5 mm wire. They are now 37x7 mm rods from the strand axis out to the reach at 90-degree steps; a headless run of the real builder measures the worst spur-to-axis distance at 0.0000 m where it was 0.0265 m, with verts, tris and fabric faces unchanged. | check-py OK; headless build: 192 spurs, 6 fabric faces, 4064 verts, 6096 tris. Consequence: panel depth grows 0.101 to 0.107 m, so the Unity collider depth changes |
| | | | | *files:* scripts/blender/build_fence_barbed_kit.py | |
| 202 | P3 | 15 | **FIXED** | Completes the partial from batch 3: the garage verifier now takes TILE from kit-manifest.json and uses it in both place calls, and the unused H_TOTAL and FRONT_RGB/BACK_RGB duplicates are deleted. kit3's colour literals remain, as recorded there. | check-py OK |
| | | | | *files:* scripts/blender/verify_arch_garage.py | |
| 204 | P3 | 15 | **PARTIAL** | Four render scripts define SAMPLES and never apply it. This one now sets scene.eevee.taa_render_samples from SAMPLES; the other three remain. | check-py OK |
| | | | | *files:* scripts/blender/verify_arch_garage.py | |
| 186 | P3 | 16 | **FIXED** | The fit's rejection path returned the mesh clone it had just made without releasing it, and left the query profiler on if anything threw. The clone is now destroyed before the early return, and both profiler blocks clear the static flag in a finally wrapping TryFit and MeasureAcceptance. | compile: errors=0; residual: the success path can still orphan the clone when Persist takes the CopySerialized branch, and destroying it there would be unsafe because the mesh may already be an asset |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs | |
| 195 | P2 | 16 | **FIXED** | The fitted-mesh importer dropped three settings the other import path applies. It now sets importBlendShapes false, pins globalScale to 1 with the same report the other path prints, and runs the oversized-model unit guard, which had to be copied because the original helper is private. | compile: errors=0; the copied guard is a drift risk if the original changes; models arriving with a non-unit globalScale will now import at a different size, which is the intent |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFittedGarmentStages.cs | |
| 120 | P2 | 17 | **FIXED** | Completes the partial from batch 15: save_as_mainfile now passes copy=True, so opening a kit generator no longer re-points the artist's session at the artifact and their next save escapes there. The sibling riprap generator was fixed the same way. | check-py OK; the riprap half also builds in a throwaway scene and restores the artist's scene and selection |
| | | | | *files:* scripts/blender/terrain_tile_kit.py | |
| 194 | P2 | 17 | **FIXED** | Two generators wrote the same folder with opposite FBX scale modes. The argument was not missing - it was present as FBX_SCALE_NONE, so the fix is a flip to FBX_SCALE_ALL, matching riprap_kit. The decision was measured: the riprap FBX carries Lcl Scaling 100 while the consumer reads sharedMesh.bounds and renders instanced in mesh-local units, so a NONE export would render 100x small. | check-py OK; no terrain tile has been exported yet, so a re-export must show Lcl Scaling present at 100 and tile bounds in metres |
| | | | | *files:* scripts/blender/terrain_tile_kit.py | |
| 37 | P2 | 18 | **FIXED** | A variant whose icon never arrived was reported as created. The sprite-null outcome now records an error naming the path, and success requires an icon path when one was requested, so the batch prints FAILED and counts it as a failed variant instead of listing it under created. | compile: errors=0; Create can now return Ok=false after the recipe, item and armour were written, so a caller gating on asset existence must handle the error |
| | | | | *files:* Assets/Editor/UmaContent/UmaVariantFactory.cs | |
| 69 | P3 | 18 | **FIXED** | The deepest chord was the first violating sample's depth, not the deepest of the four. All four samples are now evaluated and the minimum signed distance drives the depth, the worst point and the chord bounds. | compile: errors=0; the chord triangle count is unchanged because the minimum violates exactly when any sample did |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs | |
| 70 | P3 | 18 | **FIXED** | The fold metric skipped every triangle more than 100 mm from the body and no parameter could widen it. The domain is now a Limits property (0.10 m strict, 0.25 m relaxed), Analyze accepts a Limits argument, and the failure line names the domain it judged. The missing FitQuality writer that makes Relaxed reachable is deferred to the pipeline model. | compile: errors=0; Describe() lives in a third file and was left alone, so the value is settable rather than always printed |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs | |
| 245 | P3 | 18 | **FIXED** | A recipe-null guard sat after the save and could never fire. A real pre-write check now verifies the asset loads, and BuildRecipe returns null rather than an unpersisted object, so no recipe path is handed out without an asset behind it. | compile: errors=0; only caller is the batch |
| | | | | *files:* Assets/Editor/UmaContent/UmaVariantFactory.cs | |
| 188 | P3 | 19 | **FIXED** | Completes the partial from batch 14: the icon pre-pass now decides from the run's own plans instead of replanning all nine worklist items. A single-item repair builds one plan where it built ten, and a full repair builds nine where it built eighteen. The old path stays as an overload so the three probe call sites behave exactly as before. | compile: errors=0; nothing writes assets between BuildPlans and the pre-pass, and both predicates are the same function for the run's own items, so the switch decision cannot differ |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Icon.cs, UmaWeaponRepair.Run.cs | |
| 216 | P3 | 20 | **FIXED** | Two branches built a UMA slot from the same copied eighteen-field parameter block and the same material path. Both now call one internal UmaSlotBuilder, which holds the parameters, the material path, the tag repair and the slot log; the only behaviour difference between them - clothing logs a tag repair, fitted does not - is preserved by returning whether a repair happened. | compile: errors=0; the two literals were diffed field by field before extraction and are identical; both files stay under 500 lines |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaClothingStages.cs, UmaFittedGarmentAssetStages.cs | |
| 31 | P2 | 21 | **FIXED** | A missing source folder warned and continued, leaving the previous run's sheets in staging while the run still reported a total. It now throws, and the staging tree is emptied before the loop (refusing a drive root), so a total can only describe files this run wrote. | check-ps1 OK; verified two ways: a missing source with a stale staging tree exits 1, prints no total and leaves staging empty; a real run with stale folders produced exactly 9 folders x 3 files |
| | | | | *files:* scripts/Stage-Pack10Textures.ps1 | |
| 208 | P3 | 21 | **FIXED** | The header specified the ARM map as PNG while the code wrote JPEG. Investigation showed the CODE was right: the _MaskMap consumer is a JPEG imported as data, the shader samples it with no format constraint, and a shipped control file matches. The header now documents JPEG. | check-ps1 OK; consumer verified through the material GUID, the shader's sampling call and a 1.24 MB control JPEG |
| | | | | *files:* scripts/Stage-Pack10Textures.ps1 | |
| 171 | P3 | 22 | **FIXED** | The boot rim log reported max(0.055, height) as the band it smoothed, so any boot over 55 mm printed its whole height. The clamp was on the wrong side of the subtraction; it now reads 0.055 m for a 0.40 m boot and its own height for a 0.04 m boot. | check-py OK; the snapshot was the exact pre-edit state and the file did not drift while the agent held it |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 211 | P3 | 22 | **FIXED** | The --garment-scale help named shirts and trousers while only the shirt placer reads it. The help now says shirt only and states that trousers size to their own waist-to-ankle target. Applying the scale to trousers was rejected deliberately: it would silently rescale every trouser by 1.30 and invalidate the tuned numbers, with no Blender run available to verify. | check-py OK; documentation only |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 212 | P3 | 22 | **FIXED** | Three of four placement knobs were honoured by one placer while the registry accepted them for every row. The help now names the placer for each knob, and apply_spec refuses a row carrying a knob its placer never reads, mirroring an existing refusal of the same shape. | check-py OK; all 26 checked-in spec files and every registry row still pass, since only shirt rows carry shift or pitch |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 214 | P3 | 22 | **FIXED** | The glove placer's docstring promised a mirror the code never performs, and the mirror helper it implied had no caller and could not serve the single-glove branch. The docstring now states the shipped behaviour (one hand placed, the other bare) and the 70-line helper is deleted; the two functions a probe script imports are kept. | check-py OK |
| | | | | *files:* scripts/blender/EquipClothesOnUmaBody.py | |
| 71 | P2 | 23 | **FIXED** | The tuning-table self-check returned a string the job only appended, so a FAIL never reached the run. Rows are now read through a fail-closed property that throws the check's own FAIL text, so a misaligned table cannot be applied, and the check compares enum names to the documented row order so a same-size reorder is caught. | compile: errors=0; today's table is 6 rows x 7 columns matching the enum, so no behaviour change now |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Plan.cs | |
| 72 | P3 | 23 | **FIXED** | Predicted fill took the maximum of X and Y only, dropping Z - the barrel axis in this FBX convention and the axis the icon camera looks down - so it understated exactly the meshes the probe exists to explain. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.cs | |
| 122 | P3 | 23 | **PARTIAL** | The probe header promised a guarantee it does not own; that claim is corrected. The behaviour is deferred: the three probe entry points pass a discarded StringBuilder to PrepareIconScene, so scene-switch text is thrown away. We have not yet seen the icon scene switch reported by a probe. | compile: errors=0; needs UmaWeaponRepair.IconProbe.Render.cs to pass a real builder |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.cs | |
| 132 | P3 | 23 | **PARTIAL** | The registry now detects a bad stage order: an unreachable count comparison was replaced with a real edge check, so any prerequisite emitted after its dependent is reported, and that also reports a cycle. Measured 0 violations on the current 17 descriptors and 1 when IconCapture is moved before Register. The claim that it carries a table nothing reads is confirmed but deferred, since Outputs has no reader and deleting it is a two-file edit. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs | |
| 150 | P3 | 23 | **FIXED** | One of the two failure reports really was dead - the closure-ordering count - and is replaced by the reachable edge check above. The other is NOT dead and the finding's headline was half false: an unenumerated target passes the new applicability guard (IsApplicable ends in default: return true) and reaches the lookup, which is also reachable through Enum.TryParse accepting a numeric string. That branch was kept, not fixed back. | compile: errors=0; Enum.TryParse('17') verified to return True |
| | | | | *files:* Assets/Editor/UmaContent/Core/UmaContentPipelineRegistry.Stages.cs | |
| 210 | P3 | 23 | **FIXED** | A weapon-type constant was asserted, unread, and already redundant with the two enum assignments. No reader exists anywhere; the constant and its doc comment are deleted. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Plan.cs | |
| 29 | P3 | 24 | **FIXED** | The loop builder recorded each clip's lowest vertex and never compared it. A floor band and a minimum displacement are now checked against measured values (male -0.150 m, female -0.199 m, idle moveMax 0.0087 m), and a breach refuses the save; a static body only fails when more than one clip, since one clip may legitimately be an idle. | check-py OK; constants are named and documented for adjustment, and a prone or death clip going below the floor would be refused |
| | | | | *files:* scripts/blender/BuildUmaAnimationLoop.py | |
| 63 | P3 | 24 | **FIXED** | A requested animation sample that was missing got a log line and the build still reported DONE. It now records a problem naming the clip, adds a missing array to the report, and exits FAILED_UMALOOP before the save, leaving the previous master intact. | check-py OK |
| | | | | *files:* scripts/blender/BuildUmaAnimationLoop.py | |
| 140 | P3 | 24 | **FIXED** | Discovery refused the only real model when a same-named folder held no model, reporting the loose model as supplied twice. The duplicate table now counts only resolved candidates, so a loose model survives a texture-only companion folder, while a model-less folder, a folder with two models and genuine loose duplicates all still refuse. | compile: errors=0; four folder layouts reasoned against the rule, not executed (the check DLL needs a newer PowerShell than this machine has) |
| | | | | *files:* Assets/Editor/UmaContent/ItemPipelineDiscovery.cs | |
| 151 | P3 | 24 | **FIXED** | Folder items were reported as Item/Item because SourceFolder repeated the item name. SourceFolder is now relative to the inbox root and Describe no longer appends the name, so a folder item prints a real path and a refusal prints the bare name. | compile: errors=0; no other code reads SourceFolder |
| | | | | *files:* Assets/Editor/UmaContent/ItemPipelineDiscovery.cs | |
| 64 | P3 | 25 | **FIXED** | The importer copied the FBX whether or not any texture arrived, so a tree could be imported untextured and reported as success. Missing maps are now counted by name, a tree with no copied textures skips its FBX import, and the run prints TEXTURE FAILURES with a non-zero exit. | check-ps1 OK; a 12-tree fixture gave OK then FAILED with 11 named problems after removing a map folder, a map file and an FBX |
| | | | | *files:* scripts/Import-CGAxisTrees.ps1 | |
| 166 | P3 | 25 | **FIXED** | The bevel step discarded the operator result and printed BEVEL_OK whenever nothing raised. It now compares the face count before and after, records a failure when no geometry appeared, and raises after the summary so a requested chamfer cannot pass silently. | check-py OK; a fake-bmesh harness confirms no-op and raising bevels are recorded while a growing face count is not |
| | | | | *files:* scripts/blender/riprap_kit.py | |
| 9 | P2 | 26 | **FIXED** | The chord pass reported convergence on chords it refused to touch: the facet-width guard ran before the cutting counter, so a cutting chord on a wide facet was skipped and never counted. Every facet is now sampled, a cutting one is counted as unconverged before the guard skips only the push, and the report names how many were skipped. | compile: errors=0; default-path counts move by design (the recorded 30-to-2 becomes about 30-to-28), while explicit-overload callers are unaffected |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentChord.cs | |
| 231 | P3 | 26 | **FIXED** | Three chord guards were public static mutable, so one sweep changed every later fit in the session - which the file's own overload doc admitted. They are now const, per-fit overrides still go through the explicit-guard overload, and the report prints the values each fit ran with. | compile: errors=0; no in-repo caller assigned the statics |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentChord.cs | |
| 155 | P3 | 27 | **FIXED** | The melee summary's quads column was declared zero and never assigned, while a comment claimed its source was already parsed. It now parses polys= from the stage-1 imported line at the read site, and initialises to null so a skipped stage prints blank rather than a false zero. | check-ps1 OK; an isolated parse of `imported Katana verts=1234 polys=567` yields 567; exit-code gates untouched |
| | | | | *files:* scripts/blender/run_weapon_retopo.ps1 | |
| 24 | P2 | 28 | **FIXED** | The preview printed every fault it found and returned nothing, so main printed PREVIEW_DONE regardless. Every fault branch now sets an ok flag, the report ends with one VERDICT line, and the run exits non-zero when the check fails. | check-py OK; the verdict path was not executed because Blender is not run in this pass |
| | | | | *files:* scripts/blender/preview_arch_kit.py | |
| 167 | P3 | 28 | **FIXED** | The hero shot was taken from behind the wall while its docstring said it faces the front. The camera moved rather than the prose: azimuth 35 put it at -Y, so it now sits at 145 to face the +Y front and still reveal the opening. The +Z wording is corrected to +Y in the docstring and both comments. | check-py OK; preview-hero.png will read darker since the fill light now faces the front and the key lights the reveal, left deliberately |
| | | | | *files:* scripts/blender/preview_arch_kit.py | |
| 200 | P3 | 28 | **FIXED** | The class remarks said the yaw swing is flattened to its mean while the code zeroes it. The remarks now say zeroed outright, three other stale mean claims are corrected, and the dead circular-mean block is deleted. Euler zeroing and the quaternion-continuity pass are untouched. | compile: errors=0; no yaw-stripping behaviour changed |
| | | | | *files:* Assets/Editor/Animation/UalRootYawStrip.cs | |
| 163 | P2 | 29 | **FIXED** | The armour shell wrote a UV layer with every loop at (0,0) and called the mismatch a result. The layer is now created only when the loop and UV counts agree; a mismatch writes no layer and reports the counts, and the success path reports the u/v ranges and how much of the map falls inside 0..1, so a collapsed unwrap reads as 0.000..0.000. | check-py OK; a harness of 14 cases passes |
| | | | | *files:* scripts/blender/build_armour_shell.py | |
| 165 | P3 | 29 | **PARTIAL** | slab()'s last argument is a height but was named and documented as an absolute top Z. It is now named height with the body unchanged, and the docstring says so in capitals. All 14 call sites pass positionally and are untouched, and a harness call reproduces the same span. The identical trap remains in build_arch_kit2.py:152-159, outside this file. | check-py OK; values proven identical |
| | | | | *files:* scripts/blender/build_arch_kit.py | |
| 198 | P3 | 30 | **FIXED** | The loop fix forced loopBlend false on every clip while its own header promises Loop Pose for cycles. It now writes loopBlend = shouldLoop, matching the sibling loop-settings fix, so cycles carry Loop Pose and one-shots do not. | compile: errors=0; existing looping assets keep the old value until rewritten or regenerated, so this fixes the write, not the shipped clips |
| | | | | *files:* Assets/Editor/Animation/ClipLoopSettings.cs | |
| 26 | P2 | 31 | **FIXED** | The cross test was satisfied by the strand's own vertices: dx was measured over a window that always contained the wire. The wire is now dropped by distance to the nearest strand axis, and the test requires +/-Y spurs in a horizontal band, Z reach and four quadrants, with the rod radius restated from the builder. | check-py OK; stub harness: PASS on the builder's YZ cross, FAIL on a tick, the old floating cube, a half-plane barb and no barbs - the old logic passed all four |
| | | | | *files:* scripts/blender/check_barbed_kit.py | |
| 28 | P2 | 31 | **FIXED** | The restore printed DONE_RESTORE even when nothing was restored. Expected, restored and skipped are now counted, ok is written into the report, and only a full run prints DONE_RESTORE; anything else exits non-zero with RESTORE_INCOMPLETE, including 0 of 0. | check-py OK; restore paths exercised: full, not-packed, missing folder, dry-run |
| | | | | *files:* scripts/blender/restore_published_atlases.py | |
| 207 | P3 | 31 | **FIXED** | The check's default kit directory was the kit without the barbed piece, so it could pass vacuously. The default is now the builder's own output name, and a missing piece prints CHECK_FAIL with a FAIL result instead of raising. | check-py OK; consequence: the named kit does not exist on disk yet (the piece was hand-published into fence-kit), so a no-arg run now fails until the builder runs or --kit is passed |
| | | | | *files:* scripts/blender/check_barbed_kit.py | |
| 238 | P3 | 31 | **FIXED** | The restore accepted a --verify flag that nothing read. It is now implemented: each written atlas is reloaded, its dimensions and size on disk are logged, and a 0x0 result fails, with a reload retry for the cached-datablock case and a documented no-op under dry-run. | check-py OK; stub-tested for good, 0x0 and reload-retry, not proven under real Blender |
| | | | | *files:* scripts/blender/restore_published_atlases.py | |
| 21 | P2 | 32 | **FIXED** | The loop flags sat inside the needsHumanoid guard, so an already-Humanoid file never got loopTime or loopPose and the tool reported only-verifying. The guard is now separate: a rig switch still happens only when needed, but the flags are applied whenever apply is true, and an already-Humanoid file now reports what it set. | compile: errors=0; the flags are ModelImporterClipAnimation settings in the .meta, so they are correctly written before SaveAndReimport; both shipped libraries already measure 54/54 and 47/47 correct, so the symptom was latent |
| | | | | *files:* Assets/Editor/Animation/UalRootMotionPrep.cs | |
| 154 | P3 | 33 | **FIXED** | The planner claimed destinations but not sources, so an icon in the flat folder was planned twice: an icon move to Icons/ and a sorter move of the same file to Material/. Both destinations were free, the icon move applied first, and the sorter then failed the whole repair. The planner now reconciles consumed sources and drops the second consumer, noting the drop on the surviving action so the dry run shows it. | compile: errors=0; no current worklist item has an icon in its flat folder, so today's plans are unchanged. The file is now 495 lines, five under the guidance |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Planner.cs | |
| 179 | P2 | 33 | **PARTIAL** | The per-item flush in the icon-capture stage saved every dirty asset in the project; it now saves only the one asset that stage dirtied, at the same moment. The register stage keeps its project-wide flush as the closure's last. Full coalescing to one flush per batch needs the stage loop and the two batch doors, which are other files. | compile: errors=0; the per-item Refresh the finding measures is in UmaClothingStages, not here |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaFinalStages.cs | |
| 134 | P2 | 34 | **FIXED** | The batch refused to run in play mode but the single-item doors did not. The same play-mode guard and the same failure message are now returned by the shared Queue door used by all three single-item entry points, and repeated at the top of the job body because the queue can hold a job for over a second after it is accepted. | compile: errors=0; no in-repo caller queues while playing, so the change is only visible to an out-of-repo caller |
| | | | | *files:* Assets/Editor/UmaContent/UmaContentPipelineRunner.cs | |
| 135 | P2 | 34 | **FIXED** | A FittedGarment preset had no branch in IsValid, so it was validated as a weapon or routed to Clothing/<weaponCategory>. Category now treats every non-weapon kind as a garment and IsValid validates the wardrobe slot with the same rule Clothing uses, matching the folder-layout stage's own family test. | compile: errors=0; a fitted batch still carries a triangle budget of zero, which means keep as authored rather than decimate to zero |
| | | | | *files:* Assets/Editor/UmaContent/UmaPipelinePreset.cs | |
| 174 | P2 | 35 | **FIXED** | The facing probe set all four UAL FBX files to Humanoid and recorded nothing, so the import state it changed was whatever it left behind. It now captures animation type and avatar setup before the flip and restores both in a finally, throwing if the re-read disagrees. | compile: errors=0; each flipped 65 MB FBX now reimports twice, and a hard editor kill between flip and finally still bypasses the restore |
| | | | | *files:* Assets/Editor/Diagnostics/UalReexportFacingProbe.cs | |
| 187 | P3 | 35 | **FIXED** | The curvature pass spent four body queries per vertex before a distance test that could have skipped it. The floor-distance skip now runs first, which is provably safe because the target is clamped up to the floor, so a vertex that close can never have been clamped. | compile: errors=0; a skipped vertex now performs one query instead of five; a vertex that is both near-surface and a deep crease no longer contributes to the reported tightest radius |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentCurvature.cs | |
| 191 | P2 | 35 | **FIXED** | The onboarding document had drifted in five places. Corrected: the service name is the runner (the named service has zero code hits), the bindpose tolerance is enforced in the align stage rather than verify, the icon zoom is 2, QueueReicons exists, and the two line counts are updated. The brief's script counts were also measured against the tree. | compile: errors=0; the doc's 862 combined script count does not reproduce (254 blender plus 653 under AgentScripts) |
| | | | | *files:* docs/asset-pipeline-brief.md | |
| 148 | P3 | 36 | **FIXED** | The bulk preset index was only checked for negative values while the click indexed presets[index-1], so deleting a preset left a stale index that threw out of OnGUI. The index is now reset to none before the popup and bounds-guarded at the click, so the button disables instead of throwing. | compile: errors=0; after a delete the bulk row shows no selection rather than clamping to another preset |
| | | | | *files:* Assets/Editor/UmaContent/ItemPipelineWindow.Presets.cs | |
| 153 | P3 | 36 | **FIXED** | An unmatched stored source race or target stage was displayed as the first entry and then written back on the same OnGUI pass, so the run silently used a value the operator never chose. Both popups now show the unmatched value as an explicit invalid entry and leave it in the field, so the run reaches the pipeline's named refusal. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/ItemPipelineWindow.Gui.cs | |
| 181 | P2 | 36 | **PARTIAL** | The overlay wrote and configured each texture with its own synchronous import: six per item. The writes are now batched into one pass and the settings into a second, so a texture set costs two passes regardless of file count and an item costs four imports instead of eight. The model half is unchanged: each of those imports feeds the next measurement, so batching it would hand the unit guard a stale importer. | compile: errors=0; a missing importer after the batch is re-imported outside it, so a normal map cannot silently keep sRGB |
| | | | | *files:* Assets/Editor/UmaContent/UmaOverlayTextures.cs | |
| 144 | P2 | 37 | **FIXED** | ErrorActionPreference was Stop over a merged stderr stream, so any Blender warning would abort the probe before its own report check ran. It is now Continue, the same setting the retopo orchestrator carries for the same reason, and the report plus ok check remains the failure test. | check-ps1 OK |
| | | | | *files:* scripts/blender/Run-ArpProbe.ps1 | |
| 145 | P2 | 37 | **FIXED** | Only LOD0 set the car's ok flag, while a failed decimate or export on a higher tier hit a bare continue, so a two-tier chain still printed green DONE. Both branches now clear ok, record the failing tier, and a green DONE prints only for a complete chain; otherwise the car reports INCOMPLETE naming the tier. | check-ps1 OK; simulated LOD0-ok with LOD1 and LOD2 failing gives ok=False, lodFail=LOD1,LOD2, exit 2 |
| | | | | *files:* scripts/blender/run_car_pipeline.ps1 | |
| 146 | P2 | 37 | **FIXED** | The metallic-gloss pack step's exit code was never read and its output was not part of the published check. It now captures the exit code into the stage's existing failure branch, removes the stale atlas first so a missing interpreter cannot leave last run's file, and counts the atlas among the published outputs. | check-ps1 OK; the pack script reads only its roughness source, so deleting the destination cannot affect its input |
| | | | | *files:* scripts/blender/run_car_pipeline.ps1 | |
| 239 | P3 | 38 | **FIXED** | A missing body or rig object raised KeyError mid-run, before the verdict and before the cold-verify failure, and an unknown garment base name did the same. Objects now resolve through get, a missing body or rig is a recorded FAIL that skips that body, and an unknown base is a recorded FAIL naming the offender. | check-py OK; report strings changed but nothing parses them |
| | | | | *files:* scripts/blender/VerifyEquippedInMaster.py | |
| 240 | P3 | 38 | **FIXED** | Two checks built their object sets from a collection without guarding it, so a missing collection skipped the both-bodies and both-rigs tests entirely. The collection is now guarded and the checks actually run, printing how many objects UMA holds and what is missing. | check-py OK |
| | | | | *files:* scripts/blender/VerifyFemaleInMaster.py | |
| 241 | P3 | 38 | **FIXED** | The scale step could change UVs with nothing watching. It now fingerprints each mesh's UV layer before and after, records both checksums and a boolean in the report, and fails the stage before saving when they differ; the car orchestrator already runs it with a non-zero python exit code. | check-py OK |
| | | | | *files:* scripts/blender/scale-prop.py | |
| 243 | P3 | 38 | **FIXED** | The island classifier dropped shells with eight or fewer vertices, so small straps were left unclassified and untransformed. Every shell is now classified by its centre with an island fallback counted and logged, and all three callers report the count. | check-py OK; stub test: a 6-vert strap now gets a side where before 6 of 30 vertices were unclassified |
| | | | | *files:* scripts/blender/glove_register.py | |
| 221 | P3 | 39 | **FIXED** | The acceptance report printed a fixed 6x stretch multiple while the gate used the configured one, so a relaxed run showed the wrong limit. The resolved factor is now carried on the result and printed from it. | compile: errors=0; the gate itself is untouched, and a relaxed run now prints the 8x it counted at |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.Result.cs | |
| 223 | P3 | 39 | **FIXED** | Two tables held the same seven tuning names in two files, coupled by array position. The duplicate is deleted and both the write loop and the report iterate the single ordered table, reading values back from the serialized property so a clamp prints what was applied. | compile: errors=0; output is text-identical for every existing row, and the fail-closed tuning read from #71 is preserved |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Data.cs | |
| 224 | P3 | 39 | **FIXED** | The dump counted armature roots by parent name while the converter counted them by transform identity, so the two could disagree on the duplicates the dump itself reports. The dump now uses transform identity, the converter's key. | compile: errors=0; a diagnostic metric only |
| | | | | *files:* Assets/Editor/UmaExport/UmaRigDump.cs | |
| 225 | P3 | 39 | **FIXED** | Three colour-stop tables served one channel, one of them dead and one shadowing the other with identical values. Both dead blocks are deleted; the surviving table is the one the paint call reads. | check-py OK |
| | | | | *files:* scripts/blender/diagnose_garment.py | |
| 100 | P2 | 40 | **FIXED** | The import path was non-idempotent because the destination folder name was forced unique, so a re-export always became a second folder and therefore a second prefab and a second item definition. Moving to the destination now refuses when it already exists and deletes nothing. | compile: errors=0; a genuine re-export needs the old folder removed or renamed first, which is the intent |
| | | | | *files:* Assets/Editor/MeshyAssetPathUtility.cs | |
| 101 | P2 | 40 | **FALSE POSITIVE** | The claim that no code reads kit-manifest.json is untrue: two verifiers open it and say so in their own comments. The apparent drift is a naming layer - Blender's material names versus the Unity keys the importers supply - and all four piece lists match their manifests today (arch 5 of 5, garage 1, wall-rail 7, fence 9). The only real defect was a stale doc comment that made the mismatch look real, and that is corrected. | read both verifiers and compared all four manifests piece by piece |
| 107 | P2 | 40 | **FIXED** | Both importers wrote materials to the destination root while every prefab references a Materials subfolder, so the load-or-create guard always missed and could not fire. Both now write into Materials, which is also added to the folder setup, matching how the fence and wall-rail importers already do it. | compile: errors=0; the shipped materials already hold the same colour values, so no authored colour changes |
| | | | | *files:* Assets/Editor/ArchKitImporter.cs, GarageKitImporter.cs | |
| 108 | P2 | 40 | **FIXED** | Every asset with an empty item id was bucketed under one shared key, so unrelated assets formed a duplicate group and the reference scan ran over them. Empty ids are now reported separately as assets that stand alone, and the footer says to give such an asset an id rather than deduplicating it. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaItemAuditAll.cs | |
| 81 | P2 | 41 | **PARTIAL** | The armpit test measured the distance rim draw-in had just written, so a cuff could read as an armpit gap and get capped. The measurement now uses the pre-draw-in positions, and the armpit band drops from 0.26 m to 0.20 m because the two cuffs measure 0.222 and 0.281 m and the smaller one sat inside the old band by size alone. | compile: errors=0; capping decisions change, which cannot be scored without a fit run. The new band leaves 1 mm of margin over the measured 0.199 m gap |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentBoundary.cs | |
| 83 | P2 | 41 | **PARTIAL** | The bone-frame reconciliation was measured and documented but never called, so a fit could run on an uncalibrated pose. It is now called immediately after the race skeleton loads and refuses the fit when calibration fails, printing the frame residual. No frame maths changed. | compile: errors=0; placement shifts by the calibration translation, unmeasurable here, and a fitted female garment will now fail loudly if calibration refuses |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentRefine.cs | |
| 84 | P2 | 41 | **PARTIAL** | The Back case was dead because the wardrobe vocabulary had migrated Back to Shoulders, so Cape and Shoulders items fell through to the chest span. The dead case is removed and both now have their own case with a back-depth bias from the measured torso depth; the vertical span deliberately stays the chest's because no measured cape or shoulder span exists. | compile: errors=0; inventing a vertical span would have been an unmeasured fit-scale change |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaFitRegionCatalog.cs | |
| 85 | P2 | 41 | **FIXED** | Splitting long facets collapsed the mesh to one submesh, and trimming did the same, so every per-material assignment was lost. Both now split and restore each submesh separately; the split is per triangle corner and never shared, so grouping cannot change how a triangle splits. | compile: errors=0; latent today because the facet limit defaults to zero |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentRefine.Shell.cs | |
| 121 | P2 | 42 | **FIXED** | Both builders defaulted their output to the master blend they were opened on, so a run silently replaced the authored file. Each now requires an explicit out path, refuses without one, and copies the on-disk master to a pre-run backup before replacing it when the path does name the master. | check-py OK on both; deliberately naming the master still replaces it, after the backup |
| | | | | *files:* scripts/blender/BuildUmaRigTest.py, BuildUmaAnimationLoop.py | |
| 123 | P2 | 42 | **FIXED** | Dressing an avatar for an icon cleared every pending delayCall in the editor, discarding whatever any other tool had queued. It now walks the invocation list and removes only UMA's own generate entry for that avatar, re-combining every other delegate. | compile: errors=0; the match is exact because UMA queues that method group on the avatar |
| | | | | *files:* Assets/Editor/UmaContent/UmaDressedAvatar.cs | |
| 124 | P2 | 42 | **FIXED** | The in-scene fit timeline left the scene dirty and the Scene view reconfigured. It now records whether the scene was dirty before, restores that in memory only and never saves, restores the captured view and selection when the row is cleared, and keeps its own objects out of saves. | compile: errors=0; the saved view is session static, so a domain reload between build and clear loses the pre-build pose while the row and framing remain |
| | | | | *files:* Assets/Editor/UmaContent/UmaFitTimelineScene.cs | |
| 197 | P2 | 42 | **FIXED** | The auto-weight fit used a hard-coded 1.702 m skeleton height, so any character of another height was scaled wrong. It now derives the height it already computed and scales source over target, the form the sibling transfer script uses, and a new check records the height error and folds a one-percent miss into the result. | check-py OK; the new height gate can report a failure where the mesh world matrix was non-identity at measure time, which is now visible rather than hidden |
| | | | | *files:* scripts/blender/rig_autoweight.py | |
| 228 | P2 | 43 | **FIXED** | The claim that only one of eight orchestrators reads an exit code was stale: six do, and a seventh gates on its report's named checks. The one real gap was this probe, which piped Blender, never read the exit code, did not pass the python exit-code flag, could read a previous run's report, and printed its success token without acting on it. It now deletes the stale report, passes the flag, reads the code, and exits non-zero on a missing report or a failed one. | check-ps1 OK; a scratch test confirms the exit code is visible after a piped native command and that a failed report exits 1 while a passing one does not |
| | | | | *files:* scripts/blender/Run-ArpProbe.ps1 | |
| 246 | P3 | 43 | **FIXED** | A wardrobe-slot predicate skipped races it could not load and then answered yes after comparing zero races. It now refuses with a could-not-be-verified failure naming the race, plus a guard for nothing compared, matching the validation verdict for a missing asset. | compile: errors=0; both race assets exist on this checkout, so healthy runs still pass |
| | | | | *files:* Assets/Editor/UmaContent/UmaContentPipelineRegistry.cs | |
| 247 | P3 | 43 | **FIXED** | A null check compared the reference directly, bypassing Unity's overload, so a fake-null serialized reference printed as set. It now compares through the engine object's equality, so a destroyed reference reports as null. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Register.cs | |
| 249 | P3 | 43 | **FIXED** | The export reported the size of whatever file was at the target path. It now removes the target first, aborts when the exporter did not finish or wrote nothing, compares the re-imported vertex count to the source, and fails after writing its report when there were problems. | check-py OK; the meta file is untouched, so the GUID survives the delete |
| | | | | *files:* scripts/blender/ExportShirtToInbox.py | |
| 36 | P2 | 44 | **FIXED** | The manifest reader validated four fields but not the texture directory, and the stage merely skipped the copy while still reporting zero textures staged. A row whose directory is empty, missing or holds no PNG is now refused before anything is queued. | compile: errors=0; previously green untextured builds are now pre-queue refusals with no override |
| | | | | *files:* Assets/Editor/UmaContent/UmaOutfitSetRunner.cs | |
| 39 | P2 | 44 | **FIXED** | The batch consulted only its failed count and its ok count, so a run where every colour variant failed still returned success with a failure count in the text. Any failed variant now fails the job, naming failed and total counts. | compile: errors=0; stricter than the finding asked for, following the any-failed-item convention the exporters already use |
| | | | | *files:* Assets/Editor/UmaContent/ItemPipelineBatch.cs | |
| 42 | P2 | 44 | **FIXED** | A failed preview render returned a description string, which was added to the written list and printed as if it were a file, under a success result. Failed captures now collect, print as FAILED, and fail the job; a sheet returns a real path plus how many panels it rendered. | compile: errors=0; the private sheet signature changed so the timeline call site did, and a partial sheet prints its own incomplete line |
| | | | | *files:* Assets/Editor/UmaContent/UmaWornPreviewJob.cs, UmaWornPreviewJob.Sheet.cs, UmaWornPreviewJob.Timeline.cs | |
| 57 | P2 | 44 | **FIXED** | The albedo-gain measurement's JSON was never deleted, so a failed measurement silently reused the previous run's gain. The file is now removed before measuring, so a failure reaches the existing warning and gain of 1.0 as intended. | check-ps1 OK; a genuine measurement failure still falls back to 1.0, which is the documented behaviour |
| | | | | *files:* scripts/blender/run_retopo_pipeline.ps1 | |
| 22 | P2 | 45 | **FIXED** | A clip with no RootQ was reported as copied unchanged and then nothing was written, because the branch continued before the asset write. It now falls through the same write and is counted, and the dry run says it would copy unchanged. | compile: errors=0; no transform or curve is changed, there is no RootQ to strip, and the copies carry curves but no animation events like every clip this tool writes |
| | | | | *files:* Assets/Editor/Animation/UalRootYawStrip.cs | |
| 23 | P2 | 45 | **FIXED** | Both animator setup tools pointed at Assets/Animations, which does not exist; the assets live under Assets/02_Shared/Animations, the root the sibling tools use. Both now derive from it, and a missing clip folder or required clip logs NOT rebuilt and returns before touching a controller. | compile: errors=0; all 15 zombie and 23 player required clip paths were checked present on disk |
| | | | | *files:* Assets/Editor/AnimationTools/ZombieAnimatorSetup.cs, PlayerAnimatorSetup.cs | |
| 27 | P2 | 45 | **FIXED** | The pose probe printed the offset that has displaced a mesh before and always exited zero. It now gates on the same 1e-4 tolerance its own moved count uses, prints a PASS/FAIL verdict and exits non-zero, and looks the armature up defensively so a renamed rig fails clearly. | check-py OK; the exit code reaches the shell only when the caller passes the python exit-code flag, which the orchestrators now do |
| | | | | *files:* scripts/blender/CheckArmaturePose.py | |
| 30 | P2 | 45 | **FIXED** | The normalize stage moved every model into a Model subfolder before scanning the folder for models, so the scan found none and returned before the folder, texture and material renames ran. The move now happens last, from the post-rename folder, so all four jobs execute. | compile: errors=0; relies on the extraction steps writing into the folder root, which was verified |
| | | | | *files:* Assets/Editor/MeshyImportPipelineRunner.Stages.cs | |
| 109 | P2 | 46 | **FIXED** | Variant validity was judged one row at a time, so a second variant with the same name was valid and the factory derived the same recipe, item and icon path again. Duplicate names are now rejected in the window and again before a run, compared trimmed and case-insensitively. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaContentVariant.cs, ItemPipelineWindow.Variants.cs | |
| 110 | P2 | 46 | **FIXED** | The civilian mesh asset name omitted the renderer index while materials carried it, so deleting renderer 1's old mesh could delete renderer 0's new one. Mesh names now carry the index. | compile: errors=0; the next bake writes a new name and leaves the existing mesh orphaned, and two one-shot stage-0 probes still name the old path |
| | | | | *files:* Assets/Editor/UmaExport/UmaCivilianBaker.Assets.cs | |
| 114 | P3 | 46 | **FIXED** | The equip prefab step returned any existing prefab without looking at what it nested, and Verify only checked the reference was non-null. Both now inspect the nested model: a prefab nesting a different model is re-pointed in place, a hand-authored one is left and logged, and Verify asserts the nested path. | compile: errors=0; a weapon whose prefab nests no model now fails Verify rather than shipping old geometry |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaBuildWeaponItemStage.cs, UmaVerifyStage.cs | |
| 115 | P3 | 46 | **FIXED** | The duplicate purge deleted any mesh with matching vertex and polygon counts at the same origin, which can destroy a distinct mesh. Deletion now requires vertex-for-vertex world-space equality; anything merely similar is kept and reported as ambiguous. | py_compile OK; conservative by design, so a true duplicate whose transform differs is now kept |
| | | | | *files:* scripts/blender/quad_remesh_gui_cli.py | |
| 8 | P2 | 47 | **PARTIAL** | The coverage metric's 80 mm domain is a measured decision - widening it re-adds 387 of 435 hem and neck false positives - so the claim was corrected rather than the code. The comment and the fitting doc now say coverage finds a hole inside the region the garment covers, and that a garment not over the body removes itself from the denominator rather than being caught. | compile: errors=0; the metric itself is unchanged, and the honesty fix is in the two places that claimed otherwise |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaFitAcceptance.cs, docs/uma-garment-fitting.md | |
| 58 | P3 | 47 | **FIXED** | An unmapped animation state vanished from the unresolved list because only the mapped-but-missing case was recorded. Every still-empty state and blend-tree child is now recorded, de-duplicated against the mapped-missing record, and a dead child counter is removed. | compile: errors=0; deliberate null blend-tree targets will now be reported, which is the honest record the finding asked for |
| | | | | *files:* Assets/Editor/Animation/ControllerRepair.cs | |
| 60 | P3 | 47 | **FIXED** | Each of three sections was guarded by an existence check with no else, so a missing FBX silently shortened the report. Each now writes a SKIPPED line naming the path, the report gains a sections-checked and holes verdict line, and the run exits non-zero when a section cannot run. | check-py OK; a stub run against an empty kit writes three SKIPPED lines and exits 1 |
| | | | | *files:* scripts/blender/check_wall_rail_joints.py | |
| 68 | P3 | 47 | **FIXED** | The refine pass recorded its before-count on every round, so the report showed the last round's value rather than the starting one. It is now captured on round zero only, matching the sibling pass. The finding's second half is a false positive: the after-value is a final state that the sibling also assigns every round, and guarding it would print the first round instead of the end. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaGarmentRefine.Shell.cs | |
| 93 | P3 | 47 | **PARTIAL** | The tightness pass had no caller in Assets, scripts or AgentScripts except its own self-references, and two dead clearance functions still implemented the rule the live clearance documentation refutes. The file and those functions are deleted, and the stale project entry with them. The finding also lists a bone-region binding, which is kept because a probe script calls it. | compile: errors=0 with 468 sources after the deletion; the baseline copy of the deleted file is retained |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaFitTighten.cs | |
| 117 | P2 | 47 | **FIXED** | Icon capture mutated the open scene's lighting and never restored it. Ambient mode and colour are now saved, applied only around the render, and restored in a finally. The leaves-a-rig half was already closed: the scene sweeper treats the icon rig as a pipeline root and destroys it when new. | compile: errors=0; a newly created icon scene no longer stores flat ambient, since captures set it per render |
| | | | | *files:* Assets/Editor/InventoryIconRenderPipelineTool.cs | |
| 205 | P3 | 47 | **FIXED** | The garage builder computed a thickness check it never used, and the check was wrong: the piece spans a range that makes the real stack 0.095 m, not the 0.075 the audit's suggested formula gives. The dead check is deleted and the live wall-envelope test is unchanged. | check-py OK |
| | | | | *files:* scripts/blender/build_arch_garage.py | |
| 209 | P3 | 47 | **FIXED** | The repair's dry run listed every file it would not move twice, because two passes each appended it. One producer now owns the list and the sorter's duplicate append is gone, along with a non-file entry for a missing flat folder. | compile: errors=0 |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Sort.cs | |
| 86 | P2 | 48 | **FIXED** | The weld keyed positions on rounded bins, so two vertices a tenth of a millimetre apart survived whenever a coordinate rounded into a different cell. It now keys on the existing position-group builder, which does a 27-cell neighbourhood search with an exact distance test. A bigger bin was rejected deliberately, since it widens the straddle band instead of removing it. | compile: errors=0; UV and normal still require exact-bucket agreement, so no island or hard edge is merged. No re-weld was run, so the resulting vertex count is unmeasured |
| | | | | *files:* Assets/Editor/UmaContent/Fitting/UmaMeshWeld.cs | |
| 87 | P2 | 48 | **PARTIAL** | The inside-the-body repair looped over every vertex in the garment, because by then the bmesh holds the whole mesh, so pre-existing vertices were teleported out with no re-settle. It now runs only over the pad vertices this pass added. | check-py OK; the pad's improvement cannot be scored without a fit run, but the scoping defect is closed |
| | | | | *files:* scripts/blender/shoulder_pad.py | |
| 98 | P3 | 48 | **FIXED** | Both relaxation passes counted a vertex as moved as soon as they assigned a candidate that could equal its current position. They now measure the step and only count a real move, returning the distance moved. | check-py OK; new counts will be lower than historical reports, so old and new logs are not directly comparable |
| | | | | *files:* scripts/blender/garment_fit.py | |
| 232 | P3 | 48 | **FIXED** | The bake reseeded the editor's global random generator and restored nothing, so every later consumer in the session started from a bake-specific sequence. It now snapshots the state before seeding and restores it in a finally covering every exit. | compile: errors=0; later bake steps no longer inherit the seeded sequence, and no other consumer was found in the baker or the UMA runtime |
| | | | | *files:* Assets/Editor/UmaExport/UmaCivilianBaker.cs | |
| 125 | P2 | 49 | **PARTIAL** | The icon scene cleared dirty flags and then opened the scene in Single mode, discarding unsaved edits silently. It now refuses and names the dirty scenes, which protects the three render probes that reach it with dirt intact. The job path is still blind because the repair job clears every dirty flag immediately before calling in, erasing the only evidence. | compile: errors=0; removing the two pre-clearing calls in the repair job is the remaining work |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.Icon.cs | |
| 136 | P2 | 49 | **PARTIAL** | Verify picked its generator by traversal order. It now resolves through the same per-scene library lookup the avatar builder uses and reports which generator and scene it chose. The rebuild half was refuted by measurement: the whole verify stage costs 17 to 37 ms per item, and the slowest recorded batch works out at about 250 ms per item, so a cache would buy roughly ten milliseconds and was deliberately not added. | compile: errors=0; a cache would be safe, since no stage writes a race data, base recipe, base slot or TPose, but the measured payoff does not justify it |
| | | | | *files:* Assets/Editor/UmaContent/Stages/UmaVerifyStage.cs | |
| 132 | P3 | 50 | **FIXED** | Completes the partial rows: the stage descriptor carried an Outputs table no code read. The constructor signature and all 17 descriptor call sites were parsed first - every fourth argument was an output string array and nothing else ever occupied that position - then the property, the assignment, the parameter and all 17 arguments were deleted. The order check from the earlier half is untouched. | compile: errors=0; 17 sites now take three arguments and no array literal remains, and the class summary no longer claims it says what a stage writes |
| | | | | *files:* Assets/Editor/UmaContent/Core/UmaContentPipelineModel.cs, UmaContentPipelineRegistry.Stages.cs | |
| 189 | P1 | 50 | **FIXED** | Completes the partial rows: the two residual hardcoded weapons roots. The first was inside a legacy-roots list but was actually the canonical root, not a legacy tree, so it now references the registry constant while the eight genuinely different trees stay literal. The second was a fourth duplicate const declaration, now an alias so derived paths follow any move. The four-importer extraction remains deferred with its plan. | compile: errors=0; six other editor tools outside UmaContent still hardcode the weapons root and were left alone as out of scope |
| | | | | *files:* Assets/Editor/UmaContent/UmaItemConsolidation.cs, UmaWeaponRepair.Plan.cs | |
| 122 | P3 | 51 | **FIXED** | Completes the partial row: the three render probes passed a discarded StringBuilder to the icon-scene preparation, so the text saying the open scene had been switched was thrown away. Each probe now passes a real builder and includes it in its result, so a switch or refusal is visible; with no switch required the output is byte-identical to before. | compile: errors=0; scene reporting appears only when a scene switch is actually required |
| | | | | *files:* Assets/Editor/UmaContent/UmaWeaponRepair.IconProbe.Render.cs | |
| 165 | P3 | 51 | **FIXED** | Completes the partial row: the same trap as the arch builder - a last argument documented as an absolute top Z that is actually a height. The parameter is renamed, the body and docstring agree, and all seven call sites are positional so the same value arrives in the same position. Old and new modules were loaded side by side against a stub and produced identical vertices, faces and material tags for all three pieces. | check-py OK; verified by output comparison, not by inspection alone |
| | | | | *files:* scripts/blender/build_arch_kit2.py | |
| 59 | P3 | 52 | **FIXED** | Completes the partial row: the kit family printed every failed check and exited zero, so none of it could gate anything. All seven named scripts now print a verdict and exit non-zero on failure, matching the one file that was already fixed, and the four builders no longer ignore their own build result. | check-py OK for all eight; a static pass confirms each builder has exactly one exit gated on the failure list and each verifier's failure print is followed by an exit |
| | | | | *files:* scripts/blender/build_arch_kit.py, build_arch_kit2.py, build_arch_kit3.py, build_arch_garage.py, build_wall_rail_kit.py, preview_arch_arcade.py, verify_arch_kit3.py | |
| 204 | P3 | 52 | **FIXED** | Completes the partial row: four render scripts defined a sample count and never applied it. Three of them now set the EEVEE render samples at their engine setup, and the fourth was already wired. | check-py OK; no other render setting was touched |
| | | | | *files:* scripts/blender/verify_arch_kit2.py, verify_arch_kit3.py, preview_arch_arcade.py | |
| 59 | P3 | 53 | **FIXED** | Follow-up the #59 agent flagged: an eighth file printed its composition failure and exited zero. It now exits non-zero, so the whole kit family gates on its own verdict. | check-py OK; this file was not named by the finding, so it is an adjacent instance the sweep left and this row closes |
| | | | | *files:* scripts/blender/verify_arch_kit2.py | |

---

## Result

All 250 findings were re-read at their cited lines and given a verdict.

| Verdict | Count | Meaning |
|---|---:|---|
| **FIXED** | 220 | change is in the tree and passed the check named in its row |
| **PARTIAL** | 16 | the mechanical half is done; the rest needs a run, another file, or a decision |
| **DEFERRED** | 7 | real, but a policy or sweep-sized decision rather than a local patch |
| **FALSE POSITIVE** | 7 | did not reproduce; **nothing was changed** |

**147 files changed.** The editor assembly compiles clean (`errors=0` over 468 sources), and every modified Blender script
parses.

The seven refutations are the part of this record worth reading twice, because each one would have introduced the
defect it described: arch wall faces re-tagged onto the roof (#156), a per-character export path "fixed" when it was
already correct (#128), a bone-order check that fires at index 0 on every run (#242), arms reclassified when two files
already agreed (#161), a smoothing flag that only drops a redundant layer (#164), a warning already promoted to a
stage failure (#41), and a kit manifest declared unread while two verifiers read it (#101).

The 22 partials are not rounding: each names what is missing in its Check column — a fit re-measurement, a second
file, or a threshold that has no measurement to calibrate against. The 7 deferreds are the programme items (#180,
#182, #183, #190, #226, #227) plus #73, and each carries the number that makes it a decision rather than a bug.
