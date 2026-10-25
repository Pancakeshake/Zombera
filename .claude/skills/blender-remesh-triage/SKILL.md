---
name: blender-remesh-triage
description: Diagnose a remeshed garment whose bake stage fails with "meshes are not co-located" or a fit-tolerance error, and repair a single spiked vertex on a copy. Use after a Quad Remesher result is rejected by qr_bake_textures.py.
---

# Remesh triage: why the bake gate failed, and the one-vertex repair

`qr_bake_textures.py` compares the remesh (`<Garment>`) with its pre-remesh copy (`<Garment>_source`)
before baking and refuses if they do not line up:

- centre of the world bounding boxes differs by more than **2% of the largest side**, or
- the Z size differs by more than **5%**, or
- (optional `--fit-tolerance`) the median surface distance is too large.

The failure line is `meshes are not co-located (delta 0.0239)`; the log prints `TARGET`/`SOURCE` bounds
and `CENTRE_DELTA`. **The gate is correct to refuse.** A misaligned bake lands textures in the wrong place.

## 1. Diagnose, read-only (cap 3-4 minutes)

Do not guess "shifted vs stretched". Measure, in world space, for both objects:

- min/max per axis, and the top/bottom 5% of vertices by Z (which END of the garment grew?);
- target-to-source surface distance for every remesh vertex (BVH `find_nearest`): median, p99, max,
  and the 10 worst vertices with positions;
- object state that could fake an offset: `matrix_world`, parent, modifiers, shape keys;
- whether `target_zmin - source_zmin` and `target_zmax - source_zmax` match (a pure shift) or only one end moved.

Worked example (White_Shirt, 500 quads): hem identical to 6 decimals, X/Y within 0.7 mm, and the
whole 47.8 mm of extra height was **one boundary vertex (282) on the neck-hole rim**, 87 mm off the source
surface, forming a 2-triangle fin on the X symmetry plane. The "centre delta" 0.0239 was exactly half that spike.
Median distance of the other 542 vertices was 0.25 mm. Cause is **inferred**, not proven: Quad Remesher
mishandling an open neck rim with `symmetry: X`.

Rule of thumb: if p99 is a few mm but max is tens of mm, it is outlier vertices, not a bad remesh.

## 2. Repair: snap the outlier on a COPY

Only when the diagnosis shows a handful of outliers and the rest of the mesh matches.

1. Copy `<Root>\work\<Garment>_<N>.blend` into a **new root's** `work\` folder (the pipeline reads
   `<Root>\work\<Garment>_<N>.blend`). Never edit the original.
2. Run a headless Blender script on the copy that:
   - asserts the vertex index is still at its recorded world position (+/- 0.5 mm) and aborts if not;
   - moves ONLY that vertex to the closest point on the source surface (BVH nearest);
   - asserts every other vertex is bit-identical, and the changed count is exactly 1;
   - prints old/new position, the vertex's edge lengths before/after, and whether its face normals still point outward;
   - recomputes the gate numbers (centre delta, per-axis size delta, Z ratio) and prints pass/fail;
   - saves the copy only.
3. If the numbers still fail the gate, stop. Do not run the pipeline.

Measured result: centre delta 0.0239 -> 0.0016, Z ratio 0.9959, one vertex changed, normals outward.

**Caveat:** nearest-point snapping can move the vertex off the symmetry plane (8.5 mm here) and
shorten an edge sharply (-83 mm). It passes the gate but may leave a visible bump; look at it after the bake.

## 3. Re-run from the bake

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File AgentScripts\run_clothes_source_remesh.ps1 `
  -Garments <Garment> -Quads <N> -Root <NewRoot> -Stages 2,2b,verify
```

Judge by `<NewRoot>\last-batch.txt` (`baked=True padded=True`), not the exit code.

## Stage 2b padding: slow-read bug (fixed) and timings

`pad_baked_textures.py` used to run **over 10 minutes** and never finish on White_Shirt (35.6% atlas
coverage, four 2048^2 maps). Sampling the main thread showed 100% of a 28 s window in
`lum_percentiles()`: it read ~60,000 single values via `img.pixels[i]`, and on an 8-bit packed image each
indexed read converts the whole buffer (**21.7-23.9 ms per read**, about 1,300 s per call, 8 calls).
Fixed by reading the pixels once (`img.pixels.foreach_get` into a numpy buffer); equivalent to the old
result (max difference 6e-8, float32 summation). **Never index `img.pixels[i]` in a loop**; use `foreach_get`.

After the fix, stages 2b + verify on White_Shirt took **101 s** (gain 3.9 s, pad 95 s, verify 1.1 s). Per
image: setup + reach measurement 8-16 s (the first image pays ~8 s extra for the coverage raster), then
`dilate_image` 10-14 s (pure-Python BFS filling 2.7M texels), save about 0.1 s. Result: no black texels
left (0.0% of texels; 64.4% were empty before), 543 verts / 508 polys / 500 quads, `UVMap`, padded
`.blend` written, `last-batch.txt` shows `baked=True padded=True`.

Still expect ~100 s for padding one garment. If it runs past ~5 minutes something is wrong; stop it
(kill only your own PIDs) and keep the unpadded bake. Do not ship unpadded textures as final.

Cosmetic: the verify stage's `DISK_ATLASES` block prints `MISSING ...White_Shirt_<chan>_2048.png`
because it looks for names without the `.001` the datablocks carry; the padded files exist as
`...png.001.png` and the pad's own on-disk `VERIFY` lines pass. Ignore that block when it appears.

## Do not

- Edit `qr_bake_textures.py` to loosen the gate.
- Run triage or repair against `pants-remesh` or `clothes-fit`.
- Pass `--background` to stage 1.
