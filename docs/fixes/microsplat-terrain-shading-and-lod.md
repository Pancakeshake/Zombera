# MicroSplat terrain — shading, white-out, black lines, and the distance "green LOD"

**Date:** 2026-09-14
**Result:** Whole-map overview renders real terrain colours (no green LOD); white-out gone;
compile errors from Surface Gradient fixed; black contour bands resolved.

Companion doc: [`lot-terrain-hardscape-sharp-edges.md`](lot-terrain-hardscape-sharp-edges.md) (control-map sharpness).

---

## 1. Symptom → cause → fix

### A. Terrain rendered blown-out **white**

* **Cause:** Global Texturing was enabled with **no textures assigned**. `_GlobalTintBlends = (1,1,1,1)`
  (extra tint layers 2–5 at *full* blend) and `_GlobalTextureParams = (0.5, 0.5, 0.5, 0.5)`
  (tint / global normal / SAOM). An unassigned 2D texture samples **white**, and the tint uses a
  Multiply2x blend ⇒ `albedo × 2` everywhere.
* **Fix:** `_GlobalTextureParams → (0,0,0,0)`, `_GlobalTintBlends → (0,0,0,0)` in `MicroSplat.mat`.
* **Rule:** never leave a global-map feature **on** with an unassigned texture and a non-zero blend.

### B. Distance **"green LOD"** — the whole map looked uniformly green

Two independent distance systems, both wrong:

| System | Was | Cause | Now |
|---|---|---|---|
| `Terrain.basemapDistance` | **5 m** | `MicroSplatTerrain.Sync()` derives it from the material's **Detail Noise → Fade Distance** (`_DetailNoiseScaleStrengthFade.z`), whose shipping default is `5`. Beyond 5 m the terrain drops to the cheap base shader. | patched floor of **20000 m** |
| `_SplatFade` (Splat Fade Distance) | `(200, 400, idx 0)` | Past the end distance MicroSplat stops sampling splat maps and cross-fades to **one** array slice. Index 0 = `grass_ground_68_22` ⇒ everything >400 m was grass. | `(20000, 30000)` |

* **Why it kept coming back:** raising `basemapDistance` by script is useless on its own — the next
  `Sync()` recomputes it from that material property. Verified: after raising to 2000 on all 144
  terrains, a later pass found 143 back at 5.
* **Durable fix (applied):** `Packages/com.jbooth.microsplat.core/Scripts/MicroSplatTerrain.cs:301`

  ```csharp
  // was: terrain.basemapDistance = basemapDistance > 0 ? basemapDistance : 99999;
  terrain.basemapDistance = Mathf.Max(basemapDistance, 20000f);
  ```

  Verified after the patch: `SyncAll()` leaves `min = max = 20000` across all 144 terrains.
* **UI-only alternative** (if the package patch is ever lost): material → *Settings* → **Detail Noise →
  Fade Distance** = `20000`. That is literally the value MicroSplat reads.

### C. **Black contour lines** across rock and grass

Eliminated by controlled A/B renders on the **live instance material** (see §5 for the method):

| Test | Result |
|---|---|
| `_Diffuse` (albedo array) = NULL | bands **unchanged** (brightness 97.5 → 108 ⇒ render did respond) |
| `_NormalSAO` = NULL | bands unchanged |
| `_PerTexProps` = NULL | bands remain |
| geo blend → 0, `_Contrast` → 0.02, noise strengths → 0, `_TriplanarUVScale` → 0.05/0.02, `basemapDistance` → 100000 | bands remain |

⇒ **not** texture data and **not** any splat-path feature. The remaining input is the
**lighting / terrain-normal path**:

* `MicroSplat` core doc: the per-pixel normal map *"must be updated whenever the terrain topology
  changes"* — and the WorldBuilder regenerates heights, so a stale bake
  (`Assets/00_Scenes/MicroSplatData/Main Terrain_normal.tga`) would shade along **old** contours.
* Terrain self-shadowing (bands were densest on steep faces; sun `Sun/Moon Directional Light`,
  `Soft`, bias 0.05, normalBias 0.4; URP asset `Zombera_HighQuality_URPAsset`).

**Caveat:** the camera probe **cannot test lighting** — disabling the sun's shadows produced
byte-identical output (`cam.Render()` reuses the frame's light/shadow state). Confirmed resolved by
the user after normal-map/shadow work; not conclusively attributed by this investigation.

### D. Shader compile errors after switching **Normal Map Mode → Surface Gradient**

Two independent one-token codegen bugs in module fragments — both only compile in the
`_SURFACENORMALS` branch:

1. `com.jbooth.microsplat.anti-tile/.../microsplat_func_antitilearray.txt`
   `o.surfN += ConvertNormal2ToGradient(noiseN) * ... * strsN.x);` — **stray `)`**.
   Symptom: *syntax error: unexpected token ')'* in every pass.
2. `com.jbooth.microsplat.global-texture/.../microsplat_func_geomap.txt`
   uses `geoNormal` where the variable is declared `geoNorm` (the pair of errors
   *no matching 1 parameter function* + *undeclared identifier* at the same line).

Both fixed in the fragment **and** in the already-generated shaders (88 + 22 sites across
`MicroSplat.shader`, `_objects`, `_Base`, `_TerrainObjectBlend`).

---

## 2. How the material pipeline actually works here (important)

* Terrains render with **runtime material instances**, *not* the `MicroSplat.mat` asset:

  ```csharp
  terrain.materialTemplate          // non-persistent instance
  EditorUtility.IsPersistent(...)   // => False
  ```

* Template edits reach the instances through MicroSplat's own sync. From script the push is:

  ```csharp
  JBooth.MicroSplat.MicroSplatTerrain.SyncAll();   // reflection-safe from script-execute
  ```

* **Editing the `.mat` asset alone proves nothing** — verify on `terrain.materialTemplate`.
  (This invalidated a whole round of A/B tests early on: all renders were byte-identical.)
* Control maps (`_Control0..7`) are supplied from the terrain alphamaps;
  `MicroSplatTerrainBinder.SyncControlTexturesOnly(...)` pushes painted alphamaps.
* **`_UVScale` is dead while `_TRIPLANAR` is enabled.** Verified: `_UVScale` 45 → 200 changed
  nothing. With triplanar on, tiling comes from **`_TriplanarUVScale`** (currently `(1,1)` =
  *one texture repeat per metre*). The GUI hides Global UV Scale in that mode.
* Array config: `Microsplat_World.asset` — `textureMode = PBR`, `packingMode = Fastest`,
  `pbrWorkflow = Metallic`, `antiTileArray = 1`, `clusterMode = 0` (texture clusters off).

---

## 3. Patch inventory (survives shader regeneration, not package updates)

| # | File | Change |
|---|---|---|
| 1 | `microsplat.anti-tile/.../microsplat_func_antitilearray.txt` | removed stray `)` in 4 `_SURFACENORMALS` lines |
| 2 | `microsplat.global-texture/.../microsplat_func_geomap.txt` | `geoNormal` → `geoNorm` |
| 3 | `microsplat.core/Scripts/MicroSplatTerrain.cs` | `basemapDistance` floored at 20000 |

Re-importing any MicroSplat module `.unitypackage` overwrites 1 and 2; a core update overwrites 3.
Worth reporting upstream — 1 and 2 are outright typos.

---

## 4. Current canonical state

**Features compiled in** (from `#define` lines in the generated `MicroSplat.shader`):
`_SURFACENORMALS`, `_MAX32TEXTURES`, `_BRANCHSAMPLES`, `_TRIPLANAR` + `_PERTEXTRIPLANAR`,
`_DETAILNOISE`, `_DISTANCENOISE`, `_DISTANCERESAMPLE`, `_NORMALNOISE`, `_NOISEHEIGHT` + `_NOISEHEIGHTFBM`,
`_GEOMAP` + `_GEONORMAL`, `_GLOBALTINT` (**CrossFade**) + `_GLOBALNORMALS`, `_WETNESS`, `_DECAL`
(+`_DECAL_MAX4`, `_DECAL_STATICMAX512`), `_SPLATFADE`, `_PERTEX{CONTRAST,SATURATION,NORMSTR,SMOOTHSTR}`.

**Material values that matter** (template + instances):

| Property | Value | Note |
|---|---|---|
| `_SplatFade` | `(20000, 30000, 0, 0)` | distance, not quality — see §1B |
| `_GlobalTextureParams` | `(0,0,0,0)` | tint / normal / SAOM blends off |
| `_GlobalTintBlends` | `(0,0,0,0)` | extra tint layers off |
| `_GeoParams` | `(0, 0.01, 2, 0)` | geo blend 0 (placeholder texture) |
| `_GeoNormalStrength` | `0` | placeholder normal |
| `_Contrast` | `0.4` | height-blend sharpness |
| `_TriplanarUVScale` | `(1,1)` | **1 repeat / metre** — see §2 |

**Terrains:** 144 × `1000 × 1600 × 1000`, world bounds **12000 × 1600 × 12000**, centred (5000, 600, 5000).
`drawInstanced = True`, `shadowCastingMode = TwoSided`, `basemapDistance = 20000`.

**Placeholders still assigned** (safe only because their blends are 0):
`_GeoTex = microsplat_def_geomap_01`, `_GeoNormal = microsplat_def_geomap_norm_01`.
Unassigned: `_GlobalTintTex`/`…Tex2..5`, `_GlobalNormalTex`, `_GlobalSAOMTex`, all `_Decal*`.

**Cost warning:** with the basemap disabled, distant tiles shade with the full splat path. Fine in
the editor; looking across all 12 km in-game is real GPU work.

---

## 5. Diagnostics playbook (Unity MCP)

1. **Shader health** — `assets-shader-get-data` on the four generated shaders; assert
   `HasErrors == false` (`MicroSplat`, `_objects`, `_Base`, `_TerrainObjectBlend`).
2. **Which features are really on** — grep the generated shader for `#define _`:
   `grep MicroSplat.shader "#define _(PERTEX|GEO|GLOBAL|SPLAT|WETNESS|DECAL|TRIPLANAR|…)"`.
   Runtime keywords in `MicroSplat_keywords.asset` are **not** the feature list — features are
   `#define`s baked into the shader source.
3. **Instance vs asset** — always confirm what the terrain renders:
   `EditorUtility.IsPersistent(terrain.materialTemplate)`, and compare `GetInstanceID()`.
4. **Alphamap audit** (is the *painting* correct?) — `terrainData.GetAlphamaps(x, y, 32, 32)` and
   average per layer; report the dominant layers with `terrainLayers[i].diffuseTexture.name`.
5. **Controlled render / A-B** — temp camera + `cam.Render()` → `ReadPixels` → `EncodeToPNG` into
   `artifacts/`, then a row-mean high-pass "banding score". **Limitation: it does not re-render
   lighting or shadow maps**, so it is only valid for material/albedo questions. Destroy the temp
   camera in the same script.
6. `script-execute` returns only `Success` — write findings to `A:\Zombera\artifacts\<name>.txt`
   and read the file back.
7. Textures too large to `read_image` (>20 MB): downscale with `System.Drawing` in `pwsh` first.

---

## 6. Regression watch

* **`_DISABLEHEIGHTBLENDING` / `_NORMALIZEWEIGHTS` are absent deliberately** — blend mode is
  **Height Blended** (see §9; the linear modes were tried and reverted because they produced a
  sparkle artifact). `_CONTROLNOISEUV` is off. The 2026-08-24 sharp-edge fix is therefore only
  half-applied: re-apply those two keywords **when hardscape is actually painted**.
* `_TRIPLANAR` on silently disables `_UVScale` — any tiling tuning via Global UV Scale does nothing.
* Distant "green LOD" returns if either `basemapDistance` collapses or `_SplatFade` is pulled back in
  with fallback index 0 (grass) still selected.

## 7. Open items

* Texture arrays are **DXT5** (compression quality low/medium). MicroSplat docs: *High* maps to **BC7**
  on PC — worth doing for albedo/normal quality.
* `_WETNESS` and `_DECAL` are compiled in; decal maps are all `NULL` (pure cost). `_GLOBALTINT`
  (CrossFade) and `_GLOBALNORMALS` are inert at blend 0 — turn them off in the Features tab.
* Consider re-enabling **Splat Fade Distance** with a **neutral** fallback texture (rock/dirt, not
  grass) if distant shading cost becomes a problem.
* Re-bake terrain normal maps after any heightmap regeneration (§1C).

## 8. Related code / assets

| Path | Role |
|---|---|
| `Assets/01_Game/02_World/Terrain/Materials/Microsplat/MicroSplat.mat` | template material |
| `…/Microsplat/MicroSplat_keywords.asset` | runtime keywords (not the feature list) |
| `…/Microsplat/Microsplat_World.asset` | TextureArrayConfig (PBR / Fastest / Metallic) |
| `…/Microsplat/Microsplat_World_{diff,normSAO,antiTile}_tarray.asset` | 32-slice texture arrays |
| `…/Microsplat/MicroSplat_propdata.asset` (`_PerTexProps`) | per-texture values |
| `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Surfaces/MicroSplatTerrainBinder.cs` | binds terrains, syncs control textures |
| `.../Surfaces/MicroSplatAlphamapSyncBackend.cs` | dirty-rect alphamap → control flush |
| `Packages/com.jbooth.microsplat.core/Scripts/MicroSplatTerrain.cs` | `SyncAll()`, `basemapDistance` (patched) |
| `artifacts/` | scratch diagnostics from this investigation; safe to delete |

---

## 9. Update 2026-09-14 — feature regeneration (sharp edges restored + dead features pruned)

The shader was regenerated **through MicroSplat's own compiler** rather than by hand, so the
keyword set, the generated shaders and the per-terrain instances stayed consistent.

### How to regenerate programmatically

`script-execute` (reflection; `MicroSplatShaderGUI` is in the **global** namespace, not `JBooth.MicroSplat`):

1. find types `MicroSplatShaderGUI`, `MicroSplatUtilities`, `MicroSplatKeywords`,
   `MicroSplatTerrain`, nested `MicroSplatShaderGUI+MicroSplatCompiler`
2. `new MicroSplatCompiler()` → `Init()`
3. `MicroSplatUtilities.FindOrCreateKeywords(mat)` → `keywords` (List<string>)
4. per extension: `Unpack(keywords)` → change fields → `keywords.Clear()` → per extension: `Pack(keywords)`
5. re-add the render-loop keyword (`compiler.renderLoop.GetRenderLoopKeyword()`)
6. `compiler.Compile(mat, null)` → then `MicroSplatTerrain.SyncAll()`

### Keyword changes (52 → 41)

| Added | Removed |
|---|---|
| *(none — the two blend keywords below were tried, then reverted)* | `_CONTROLNOISEUV`, `_DECAL`(+`_MAX4`,`_STATICMAX512`), `_GEOMAP`, `_GEONORMAL`, `_GLOBALTINT`, `_GLOBALTINTCROSSFADE`, `_GLOBALNORMALS`, `_GLOBALSMOOTHAOMETAL`, `_GLOBALNOISEUV`, `_OBJECTSHADER` |

Net result **52 → 39 keywords**. (An intermediate pass added `_DISABLEHEIGHTBLENDING` +
`_NORMALIZEWEIGHTS`, taking it to 41; that was reverted — see the sparkle note below.)

Fields driven: `MicroSplatBaseFeatures.{blendMode=NormalizedLinear, controlNoiseUV=false}`,
`MicroSplatDecalModule.decals=false`, `MicroSplatGlobalTexture.{tintBlendMode,normalBlendMode,SAOMBlend,geoTexture=Off}`,
`MicroSplatObjectShaderModule.exportObjectShader=false`.

### Orphan removed

Turning off `exportObjectShader` stops regeneration but leaves the last file behind:
`MicroSplat_objects.shader` was deleted (its GUID was referenced by **nothing** — only its own
`.meta`). It had a pre-existing codegen error in its DepthNormals pass
(*Unrecognized sampler `sampler_objectshaderdiffuse`*) that the feature change exposed.

### Verified after regeneration

* `MicroSplat.shader` `HasErrors: false`, properties 115 → **55**, passes 8; both new defines present
  in all 6 pass copies.
* `_Base.shader` and `_TerrainObjectBlend.shader` also `HasErrors: false`.
* Whole-map render clean (`artifacts/sharp-wholemap.png`).

### Consequences to be aware of

* **Normalized Linear was tried and REVERTED — it caused a "shiny patches" artifact.**
  With `_NORMALIZEWEIGHTS`, *every* layer with nonzero weight contributes colour, where height
  blending let one texture win. At the sampled spot the alphamaps hold five grass layers at
  0.10–0.33 each, so their pale/speckled content mixed in as white sparkle.
  Measured on an orthographic top-down render (800×500, 240 m across, Terrain_7_3):

  | Blend mode | mean luma | pixels > 215 luma |
  |---|---|---|
  | Normalized Linear | 118.7 | **1.848 %** |
  | Height Blended | 100.0 | **0.000 %** |

  Ruled out as causes first (all byte-identical renders): `_WetnessParams`, `_HeightWetness`,
  `_GlobalPorosity` — and the white speckle's *scale* tracked `_TriplanarUVScale`, confirming it is
  a blended-in texture, not specular. Zeroing every noise strength only moved 1.848 → 1.549 %.
  **Re-apply `blendMode = NormalizedLinear` once hardscape/lot paint exists** (and consider
  MicroSplat's *Weight Limiting* tool at that point, which drops all but the dominant layer weights).
* Whole-map views still show a fine **distance-noise speckle** — that is `_DISTANCENOISE` /
  `_ANTITILEARRAYDISTANCE` working as designed at distance. Reduce the strength components
  (`_DistanceNoiseScaleStrengthFade.y`, and the array variants' `.y`) if it reads as noise from above.

### ⚠️ No hardscape exists in the alphamaps

A full scan (all **144** terrains × 3 windows, layers 13–16 = asphalt/concrete/tiles) found
**average weight 0.000 everywhere**. Nothing in the world currently has hardscape painted, so the
sharp-edge fix has nothing to act on until **District Lots → Buildings → Lot Terrain** is re-run
(see companion doc). City geometry visible in overview renders comes from lot meshes, not terrain paint.
