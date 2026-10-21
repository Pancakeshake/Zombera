# Clothes source — remesh + re-UV + bake batch

Source: the `Clothes Source` collection in
`C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Master\Master_with_UMA.blend`
(305 MB). Each garment is **extracted** to its own working file first, so no stage ever opens the
master for writing.

Chain (the one documented in `docs/zombie-retopo-pipeline.md`, decoupled from `D:\Downloads\Clothes.blend`):
`extract` → Quad Remesher → Smart UV Project → Cycles bake → measured albedo gain → island padding
→ proof renders. Driver: [run_clothes_source_remesh.ps1](A:\Zombera\AgentScripts\run_clothes_source_remesh.ps1).

## Result — all five

| garment | budget | verts / polys | quad % | UVs in [0,1] | atlases | fit med / max | proofs |
|---|---|---|---|---|---|---|---|
| **Backpack** | 1000 | 2524 / 2346 | 95.5% | 100% | 4 × 2048², 0.00% black | 0.64 / 28.5 mm | 12 |
| **Camo_boots** | 500 | 517 / 499 | 98.8% | 100% | 4 × 2048², 0.00% black | 0.17 / 6.5 mm | 12 |
| **Camo_Hat** | 500 | 478 / 478 | **100%** | 100% | 4 × 2048², 0.00% black | 0.47 / 5.4 mm | 12 |
| **Camo_Pants** | 500 | 507 / 484 | 97.5% | 100% | 4 × 2048², 0.00% black | 0.30 / 7.4 mm | 12 |
| **White_Shirt** | 500 | 481 / 438 | 99.5% | 100% | 4 × 2048², 0.00% black | 0.92 / 17.1 mm | 12 |

"fit" = distance from every remeshed vertex to the source surface. Every garment is under 1 mm median.

* `work/<g>_500_padded.blend` (Backpack: `work/Backpack_1000_padded.blend`) — the deliverables.
* `textures-q500/` and `textures-q1000/` — padded basecolor / normal / roughness / metallic.
* `final-proof-q500/<g>/` and `final-proof-q1000/Backpack/` — source vs result, textured and clay.

Metallic bakes flat at 0.0039 for every garment: these are fabric sources whose Metallic input is a
constant, so the map is carried for shape-consistency and nothing more.

## Three things this batch hit, each of which produced a plausible-looking wrong result

**1. Forced X symmetry can wreck a multi-part mesh.** `Camo_boots` is two boots (plus two lace bits).
At `--symmetry X` Quad Remesher stretched one boot from 0.43 m to **1.156 m** — a 0.76 m deviation —
while the other came out perfect. `--symmetry none` fixed it completely (median 0.17 mm, max 6.5 mm,
all 4 islands intact). The bake guard caught this, which is the only reason it was not shipped.

**2. A bounding-box check is a proxy, and it fails legitimate shapes.** `Camo_Hat` was refused for
"mesh sizes differ by >5% on Z" — its brim rounds off, so the box shrinks 7.6%. The surfaces actually
coincide to **5.4 mm max** on a 0.95 m object. `qr_bake_textures.py` now takes
`--fit-tolerance METRES`, which replaces the box proxy with a measured nearest-surface distance:

```
--fit-tolerance 0.002   ->   FIT tolerance=0.00200 target->source median=0.00047 p99=0.00446 max=0.00539
```

Default behaviour is unchanged when the flag is absent, so no existing caller moves.

**3. `BVHTree.FromBMesh(temp)` crashes Blender.** The first version of that measurement built the tree
from a temporary bmesh and took the hat bake down with `EXCEPTION_ACCESS_VIOLATION`, exit 11: the
temporary is freed at the end of the statement while the tree still reads it. Both bmeshes are now held
in named variables and freed in a `finally`.

## Non-obvious: the backpack's quad budget is not honoured

`--quads 1000 --exact` produced **2346** polys; `--quads 500` produced 2006. It is not a bug in the
call: the source has **41 disconnected islands** (body, straps, buckles, flaps) and the engine
distributes the budget across parts. 45 islands came back. Raise `--quads` expecting roughly 2.3× the
number you ask for on this mesh, or accept the count.

The angular "shredded" ribbons on the straps are **in the source**, not introduced by the remesh —
compare `final-proof-q1000/Backpack/source_threequarter_textured.png` against
`retopo_threequarter_textured.png`. A surface-distance metric cannot see this class of thing; the clay
render can.

## Running it again

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File AgentScripts\run_clothes_source_remesh.ps1 -Quads 500
```

`-ExecutionPolicy Bypass` is required here: the default policy on this machine refuses an unsigned
`.ps1` with *"cannot be loaded … is not digitally signed"*, which the repo's documented
`powershell -File scripts\...` form does not account for.

Per-garment override used for this batch (the driver has no flag for it):

```powershell
blender --background --factory-startup --python scripts\blender\qr_bake_textures.py -- `
  pants-remesh\work\Camo_Hat_500.blend Camo_Hat Camo_Hat_source pants-remesh\bake-q500 2048 16 --fit-tolerance 0.002
```

## Not done

* The master's objects are untouched — nothing was written back into `Master_with_UMA.blend`.
* Nothing under `Assets/`; none of these are UMA slots or wardrobe items yet.
