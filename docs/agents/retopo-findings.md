# Retopo Findings

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

### Retopologising + rigging a character — read the runbook first

Turning an existing character mesh into a game-ready asset (retopo → UV/bake → rig → export) is a solved,
reproducible pipeline:

```powershell
powershell -File scripts\blender\run_retopo_pipeline.ps1 -Character Nurse   # ~68 s, five stages
```

**Read [`docs/zombie-retopo-pipeline.md`](../zombie-retopo-pipeline.md) before touching it.** Five
findings there each broke the pipeline *silently* and cost runs to find — do not re-derive them:

1. **Auto-Rig Pro mis-detects limbs on a garment mesh** — its finger bones landed on the **feet**
   (`c_index3.l` head z = −0.923) and animated vertices stretched **122x**, because hand markers were seeded
   against an assumed pose. This character is near **T-pose** (hand at z=1.290, hip 0.988) and every
   silhouette-based seed landed on the skirt.
2. **The FBX armature imports at object scale 0.01**, so mesh and bones sit 100× apart in the modifier's space.
3. **The armature imports POSED, not at rest** (`Hips matrix_basis` ≈ (−0.30, 1.85, 0.25)). An armature
   modifier evaluates pose *minus* rest, so this displaced the mesh **2.07 m** on a 1.9 m character. Clearing
   the pose is what produced `rest deviation 0.000000`.
4. **Blender's auto-weighting fails one-sided here** — bone heat gave `left-mass 901.1 / right-mass 25.8`
   (ratio 34.95) and envelope weighting assigned nothing. Copying the **authored** weights across with a Data
   Transfer gives ratio 0.94.
5. **A coarse retopo mesh covers only ~28% of its texture atlas**, so the bake leaves ~72% of each texture
   black and mipmapping averages that black into the model — measured every mip level **97.8% too dark**,
   which reads as blotchy dark patches. Stage **2b** pads each island's colour outward; skipping it produces
   a visibly wrong model. Pad by nearest-colour flood fill, not repeated averaging (averaging decays in
   brightness and still measured `p05=0.000` after 24 passes).

**Do not retarget animations in Blender for a Unity-Humanoid target** — Unity retargets through the Avatar,
so one Humanoid clip drives any Humanoid character. The **skeleton** is still required (Unity builds the
Avatar from bone positions), but the clip is not. `Nurse_Zombie.fbx` and `ExtractedClips` are already
Humanoid; `UAL1/UAL2.fbx` are now Humanoid too (see the animation-source table above).

Also: **every long-running Blender script here quits by default** unless passed `--keep-open`. A window that
"collapsed" is usually that, not a crash — check the log's last line for `Blender quit` before believing in
a crash, and compare `%LOCALAPPDATA%\Temp\*.crash.txt` timestamps.
