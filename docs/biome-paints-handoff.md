# Handoff — biome paints on Zombera terrain (MicroSplat)

**Date:** 2026-09-14
**Read first:** [`docs/fixes/microsplat-terrain-shading-and-lod.md`](../fixes/microsplat-terrain-shading-and-lod.md) — the full investigation, root causes, patches and diagnostics recipes.

You are about to paint biomes onto the terrain. This is the state you are inheriting.

---

## 1. Scale and layout

| Thing | Value |
|---|---|
| Terrains | **144**, each `1000 × 1600 × 1000` at `(x, y, z)` tile positions |
| World | **12,000 × 1600 × 12,000**, centred on `(5000, 600, 5000)` |
| Layers / array slices | **32** (index == slice; consistent, verified) |
| `alphamapResolution` | **512** ⇒ ≈ **2 m per texel** on a 1000 m tile — the hard ceiling on biome-edge detail |
| Template material | `Assets/01_Game/02_World/Terrain/Materials/Microsplat/MicroSplat.mat` (`MicroSplat/ZomberaTerrain`) |
| Array config | `…/Microsplat/Microsplat_World.asset` — PBR / **Fastest** packing / Metallic, anti-tile array on, cluster mode **None** |
| Arrays | `Microsplat_World_{diff,normSAO,antiTile}_tarray.asset` (**DXT5**) |
| Per-texture values | `MicroSplat_propdata.asset` (`_PerTexProps`) — bound per terrain by `MicroSplatTerrainBinder` from `palette.MicroSplatPropData` |
| Keywords | `MicroSplat_keywords.asset` — **39** entries |

## 2. ⚠️ There is currently **no hardscape painted anywhere**

A full scan (all 144 terrains × 3 windows, layers 13–16 = asphalt/concrete/tiles) found **average weight 0.000**. City shapes seen in overview renders come from **lot meshes**, not terrain paint.

So: if you expect concrete/asphalt terrain, **District Lots → Buildings → Lot Terrain** has to run first. This also means the sharp-edge fix from `lot-terrain-hardscape-sharp-edges.md` is only **half-applied** (control maps already use point sampling; the blend keywords are deliberately off — see §5).

## 3. How to paint (don't roll your own)

- `Layer index == texture-array slice index`. Terrain layers come from the array config via
  `MicroSplatTerrainBinder.EnsureTerrainLayers(terrain, palette)` — do not hand-build layers.
- **`TerrainData.SetAlphamaps` alone is invisible.** It must be followed by
  `MicroSplatTerrainBinder.SyncControlTexturesOnly(terrain)` (push into MicroSplat's `_Control0..7`).
  See `MicroSplatAlphamapSyncBackend`, `WorldSurfacePainter`, `CityLotTerrainPainter` for the
  batched dirty-rect pattern.
- Use the existing owners: **`WorldSurfacePainter`** = natural surfaces, **`CityLotTerrainPainter`**
  = lots/districts (has `ControlSync`, `AlphamapStamp`, `UrbanErase`, `ControlWipe` partials).
  `RoadTerrainStamper`, `CityPadSeawardSurfaceStamp` and `DiggingSystem` also write alphamaps.
- **Material edits:** terrains render **runtime material instances**, not the `.mat` asset. Edit the
  template, then push with `JBooth.MicroSplat.MicroSplatTerrain.SyncAll()`.

## 4. Distances — do not touch these

| Setting | Value | Why |
|---|---|---|
| `basemapDistance` (all 144) | ≥ **20000** | Anything less and the whole map renders through the cheap base shader = the "green LOD". `MicroSplatTerrain.Sync()` is **patched** to floor this at 20 km. |
| `_SplatFade` | `(20000, 30000)` | Past the end distance MicroSplat cross-fades to **one** array slice (index 0 = grass). Pulling this back in = green world. |

Cost note: distant tiles now shade with the full splat path. Fine in the editor; looking across all
12 km in-game is real GPU work.

## 5. Gotchas that will bite you

1. **Never enable a global/geo map feature with an unassigned texture and a non-zero blend.** An
   unbound 2D texture samples **white**; the tint uses Multiply2x ⇒ `albedo × 2`. That was the
   original white-out. (Global Tint / Global Normal / SAOM / Geo are all **off** now — leave them off
   unless you are assigning real maps.)
2. **Do not switch Texture Blend Mode to Normalized Linear while the paint is many-layer.** Every
   layer with non-zero weight then contributes colour, and `grass_albedo` / the `grass_ground_68_*`
   layers carry pale speckle. Measured on a top-down render: sparkle **1.848 % → 0.000 %** when
   reverted to Height Blended. At the sampled spot five grass layers sat at 0.10–0.33 each.
   If you *want* crisp hardscape edges later: enable `_DISABLEHEIGHTBLENDING` + `_NORMALIZEWEIGHTS`
   **and** run MicroSplat's **Weight Limiting** tool (drops all but the dominant layer weights).
3. **`_UVScale` is dead while Triplanar is on** (verified: 45 → 200 changed nothing). Tiling is
   `_TriPlanarUVScale`, currently `(1,1)` = **one texture repeat per metre**.
4. **Wetness is on and wide**: `_WetnessParams = (0, 1)` (up to 100 % wet) and
   `_HeightWetness = (1, 0.1, 1, 1)` wets everything below ~1–2 m, with `_GlobalPorosity = 0.4`.
   `_GLOBALWETNESS` is **not** defined, so `Shader.SetGlobalVector("_Global_WetnessParams", …)` only
   works after enabling the "G" binding on that property. `_SNOWFOOTSTEPS` and `_TRAXSINGLE` are
   compiled in with default textures.
5. **Height Blended** is the active mode and `_CONTROLNOISEUV` is off (it warps control UVs and
   softens boundaries). Judging crispness? Check at gameplay distance, not from orbit.
6. **Package patches** (survive shader regeneration, **not** a `.unitypackage`/core update):
   anti-tile `)` typo, global-texture `geoNormal`→`geoNorm`, core `basemapDistance` floor, and the
   point-clamp control sampling in `microsplat_terrain_body.txt`. Re-apply if a module is updated.

## 6. Verifying your work (MCP recipes, see §5 of the fix doc)

- Shader health: `assets-shader-get-data` → assert `HasErrors == false`
  (`MicroSplat`, `_Base`, `_TerrainObjectBlend`).
- Feature reality: grep the generated shader for `#define _…` — `MicroSplat_keywords.asset` is the
  feature list, but runtime keywords on a material are a *subset*.
- Paint correctness: `terrainData.GetAlphamaps(x, z, w, h)`, average per layer, name via
  `terrainLayers[i].diffuseTexture.name`.
- Controlled render: temp camera + `cam.Render()` → `ReadPixels` → PNG into `artifacts/`.
  **Limitation:** it does not re-render lighting/shadow maps, so it is only valid for
  material/albedo questions. Destroy the temp camera in the same script.
- `script-execute` returns only `Success` — write findings to `A:\Zombera\artifacts\<name>.txt` and
  read the file back.

## 7. Open decisions (not blocking paints)

- `_WETNESS` / `_HEIGHTWETNESS` / `_TRAXSINGLE` / `_SNOWFOOTSTEPS`: keep, narrow, or disable?
- Texture arrays are **DXT5**; MicroSplat docs say High compression → **BC7** on PC.
- `alphamapResolution` 512 — raising it needs a memory/perf decision (it was a paint bottleneck at
  1024/2048, see `lot-pipeline-speed.md`).
- Re-apply Normalized Linear + weight limiting **after** hardscape exists, if crisp stamps are wanted.
