---
name: blender-unattended-remesh
description: Run garment stage 1 (headless class presets by default, Quad Remesher as the last resort) from an agent or DeepSeek with no one at the keyboard, into an isolated output root, and verify the quad count. Use when a garment needs retopology from a script.
---

## Default since A13: headless, QR is the last resort

`run_clothes_source_remesh.ps1` defaults to `-Engine headless`. It runs `scripts/blender/headless_garment.py`, which
picks the A12 class preset: shirts cs10, pants and shorts kr20f6, shoes and boots hs12, caps hb1, and gloves gs500
(a shell built from the body's hand, baked from the fitted `<g>_M` glove, so no QR mesh is used). The same command
below runs it, with no GUI window. Garments with no preset (helmets, armour, backpack) fall back to Quad Remesher.
TODO: move those classes to headless. Jackets stay hand-edited. Pass `-Engine qr` to run Quad Remesher on purpose;
the rest of this file covers that path.

# Unattended Quad Remesher (stage 1)

Quad Remesher's engine refuses `blender --background` (`HostApp com failed`, "no main window") and
works only when hosted by a real GUI Blender. `quad_remesh_gui_cli.py` opens that window itself,
remeshes, and quits, so it **works unattended from a headless DeepSeek or Claude process** (measured:
a window opens briefly, then closes). It needs a logged-in desktop session and internet for the
licence check. Background and traps: `docs/quad-remesher-cli.md` section "The one hard constraint".

## Run it

**Run every command below from the repo root `A:\Zombera`.** The paths are relative.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File AgentScripts\run_clothes_source_remesh.ps1 `
  -Garments White_Shirt -Quads 500 -Root A:\Zombera\artifacts\<trial-root> -Stages extract,1
```

- **Always pass a fresh `-Root`.** The default root `A:\Zombera\pants-remesh` holds earlier
  results; `clothes-fit\...` is gitignored and unrecoverable. A new root is the isolation.
- `-Stages extract,1` stops after the remesh. Later stages are `2` (re-UV + bake), `2b` (gain + pad),
  `verify`, `proof`.
- Never pass `-Clean`/`-Weld` unless that is the task. Do not edit the script.
- Measured cost: **about 6-7 s** end to end on two garments. Cap a delegated run at 60-120 s.
- "Fresh `-Root`" isolates what the pipeline *writes into the repo*. The engine and Blender also write
  transient files outside it: `%LOCALAPPDATA%\Temp\Exoside\QuadRemesher\Blender\` (`inputMesh.fbx`,
  `retopo.fbx`, `progress.txt`) and `%LOCALAPPDATA%\Temp\quit.blend`. That is normal; ignore it.

## Verify (do not trust exit codes)

`run_clothes_source_remesh.ps1` exits **0 even when a garment fails**. Judge by:

1. `<Root>\last-batch.txt` shows `remesh=True`. On a stage-1-only run the same line also reads
   `baked=False padded=False proofs=0`; that is expected, not a failure.
2. `<Root>\work\1-retopo-<Garment>.log` contains `Remeshing Succeded !` (sic) and `DONE phase=done ok=True`;
   its `.log.err` is 0 bytes. A `HostApp com failed` line means no GUI host.
3. Count quads headless:

```powershell
& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" --background --factory-startup `
  --python scripts\blender\qr_verify_output.py -- "<Root>\work\<Garment>_500.blend" <Garment>
```

Expect `QUADS` near the target and `UV_LAYERS []` (stage 1 has no UVs). The count is a hint, not a
guarantee, and varies by garment. Measured: White_Shirt 500 quads of 508 polys (98.4%), Camo_Pants
494 of 510 (96.9%, 16 tris). Treat roughly +/-5% of the target and 0 ngons as a normal result; a large
miss or any ngons deserves a look. The output `.blend` holds two objects (`<Garment>` and the pre-remesh
`<Garment>_source`, so `SCENE_OBJECTS 2`), and the material gains a `.002` suffix; both are normal.
The log lines are prefixed (`00:04.265  operator         | Remeshing Succeded !`), so search for a substring.

## Next

Stage 2 will refuse a result whose bounds drift from the source. If it fails with
`meshes are not co-located`, use the `blender-remesh-triage` skill.

## Do not

- Pass `--background` to the remesh CLI, or expect Quad Remesher to run from a service/scheduled session.
- Treat the transient Blender window as a bug.
- Kill `blender.exe` by name: the user may have their own project open. Kill only the PID chain you started.
