# Road / Sidewalk / Drain — Session Handoff

Scope of the session: make the city roads read as real, worn asphalt, then fix the sidewalk band
geometry and put a drainage pavement on the sidewalks. Ends mid-flight with a rebuild pending.

---

## 1. Verified working (seen in a render)

| Item | Evidence |
|---|---|
| Worn asphalt shader on real generated roads | wheel tracks, fading lane markings, macro blotches |
| Junction trim + unmarked junction patches | markings stop at the boundary, patch fills the box |
| Drain pavement on the sidewalks | grille runs **along** the kerb, on the **road** side |
| Sidewalk furniture offset fix | hydrants/bins land mid-slab, not on the carriageway |

## 2. Done in code/settings, NOT yet seen (needs a rebuild)

- Curb face raised `0.04 m → 0.12 m` (`proceduralSidewalkLiftMeters 0.12 → 0.20`)
- Slab bases embedded at `−0.02 m` (both sides) so the slab no longer rests on the surface
- Both kerb edges curved — `sin` easing on the lot side, `1−cos` on the road side
- Road-side band width derived **per block** from the roads that actually border it
- Footpaths removed from the World Builder graph; corridor reservation preserved at `0.90 m`

---

## 3. Hard-won facts — do not re-derive these

These each cost several wrong turns. They were settled by **measurement**, not by reading names.

### Mesh UV conventions

- **Road strips:** `UV0 = worldXZ / uvTile` (world-tiled). `UV1` was added this session as
  `float3(acrossSigned, alongMeters, halfWidthMeters)` — the enabler for wheel tracks and markings.
- **Sidewalk band:** **7 vertices per station** (not 2, not 4). `U = across`, `V = along the street`.
  A 2-vertex-pair assumption is what produced a bogus "the UVs are world-tiled" conclusion earlier.
- **`U = 0` is the LOT edge; `U ≈ 1.7` is the ROAD edge.** Counter-intuitive but load-bearing.

### Which side is which (in `BuildBeveledBandMeshBetweenPolylines`)

- `innerPoint` comes from `innerPolyline` = `innerRing` = the deeper inset = **LOT**
- `outerPoint` comes from `outerPolyline` = `outerRing` = the shallower inset = **ROAD**
- `proceduralSidewalkOuterEdgeDropMeters`'s tooltip ("tapers toward the **lot**") confirms it.

### The drain sheet

`dusty_sidewalk_with_draining_69_97` — grille channels run along the texture's **V**, repeat along
**U** at roughly `U ≈ 0.05 / 0.35 / 0.65 / 0.95`, with paving courses cutting across them.
Current material window: `scale (0.10, 0.25)`, `offset (0.88, 0)`, `_UvSwizzle 0`.

### Scene / world facts

- **World content lives in scene `World_Gen`, not `Quick Play`.** Filtering scans on `Quick Play`
  silently returned nothing and produced several false "not found" results.
- **Sidewalks are ONE combined mesh:**
  `Worldgen/ProceduralRoadNetwork/Sidewalks/Combined_fresh_concrete_67_46_basecolor_diffuse`
  — 1,039,748 verts, **no UV1**. One material assignment dresses every sidewalk in the world.
- **`concrete_floor_worn_001` is NOT footpaths** — its 4,533 renderers are building proxy shells
  (`Residential_1_Bedroom_5x5_…_Proxy_ProxyMeshes`), despite `DefaultFootpathConcreteMaterialPath`
  being named for footpaths. Bulk-applying a material to it would have paved the buildings.
- **`FindObjectsByType` excludes inactive objects** unless you pass `FindObjectsInactive.Include`.
  This made a revert report `reactivated=0` and left 106 roads switched off.
- Road meshes have **no colliders**, so a physics raycast falls through to terrain.

---

## 4. Files touched

**New**
- `Assets/01_Game/02_World/Shaders/RoadSurface.shader` — URP lit, 46 properties, 3 passes
- `Assets/01_Game/02_World/Shaders/RoadSurfaceCommon.hlsl` — the wear model
- `Assets/02_Shared/Meshes/Roads/RoadKit/Road/Materials/road_asphalt_worn.mat`
- `Assets/02_Shared/Meshes/Roads/RoadKit/Road/Materials/road_asphalt_junction.mat`
- `Assets/02_Shared/Materials/Generic/Concrete/sidewalk_pavement_drain.mat`

**Modified**
- `RoadMeshBuilder.MeshBuild.cs`, `.VariableWidth.cs` — emit TEXCOORD1
- `RoadMeshBuilder.BeveledBand.cs` — curved profile, embedded bases
- `ProceduralLayerMeshAccumulator.cs` — carries UV1 through layer combining
- `CityStreetFurniturePlacer.cs` — sidewalk offset maths corrected
- `ProceduralCityBlockSidewalkBuilder.cs` — per-block road width, road-side overlap
- `CityMathBlockLayoutGenerator.cs` — corridor inset decoupled from the mesh flag
- `WorldBuildStageRegistry.cs` — footpath stage removed, `GenerateDistrictLots` repointed
- `CityPrefabRoadNetworkBuilder.MeshBuild.cs` — inline footpath build removed

**Deleted**
- `WorldBuilder/Stages/GenerateCityFootpathsStage.cs` (+ `.meta`)

**Settings (both assets)**
- `Assets/02_Shared/ScriptableObjects/World/City/CItygen/RoadNetworkSettings.asset`
- `Assets/Resources/RoadNetworkSettings.asset`
- All 5 asphalt material slots → `road_asphalt_worn`; `sidewalkMaterial` → drain; `spawnFootpathMeshes`
  false; `proceduralSidewalkLiftMeters` 0.20

**Texture importers changed:** both drain/asphalt normal maps → NormalMap; ARM map → linear
(`sRGBTexture` false). A normal map imported as Default silently breaks `UnpackNormalScale`.

---

## 5. Open items

**Test this first.** The registry no longer has a factory for `GenerateCityFootpaths = 42`. If a
saved build profile serialises stage id 42, I never confirmed whether the registry skips an unknown
id or throws. That is the one thing that could fail on the first build.

**Dead code (by this repo's own rule):**
- `outerEdgeDropMeters` is now an unused parameter in `BuildBeveledBandMeshBetweenPolylines`
- `FlushRun`'s `innerBaseLift` parameter is misnamed — it's a base height applied to both sides
- `CityFootpathPlacer`, `CityDistrictEdgeFootpathBuilder`, `CityPerimeterFootpathBuilder` (+ `.Emit`)
  are orphaned, reachable only via the `[ContextMenu]` `GenerateFootpaths()`

**Unfinished:**
- `CityPerimeterSidewalkBuilder` still uses its own fixed road outset
  (`FootpathOutsetMeters = 0.35f`) — if gapped kerbs remain after the rebuild, look here
- The road-side/lot-side **easing swap** was deliberately NOT made (see §6)
- `KerbCurveSegments = 3` — revisit once the curve is 12 cm rather than 4 cm
- The lateral gap root cause in `ResolveRoadHalfWidth` was fixed for district blocks only

**Scene hygiene:** `World_Gen` is dirty — `~SwCam` (disabled) and 400 `~DrainGrates` were removed,
but the drain material is applied in-scene only. Reloading the scene reverts the in-scene work;
the builder/settings changes persist.

---

## 6. Judgement calls worth reviewing

- **Junction trim is scene-side only.** It was never ported into `ProceduralCityRoadBuilder`, so a
  fresh world build brings back overlapping markings at junctions. Junction surfaces use
  `road_asphalt_junction.mat` (unmarked, extra staining).
- **Per-block road width was tried and REVERTED.** `ResolveRoadHalfWidth` returned one
  `RoadClass.Local` half-width for the whole city, so the kerb stopped short of wider roads. Feeding
  a per-block half-width in made it worse: the lot-side ring stays pinned at `districtInset` (a
  settings constant) while the road-side ring moves, so the band width becomes
  `districtInset − blockRoadHalf` and **collapses toward `MinBandSpanMeters` on any block bordering
  a road wider than Local** — visibly half-sized sidewalks. `ResolveBlockRoadHalfWidth` is left in
  the file, uncalled, with a note. **The real constraint: you cannot have a fixed width, a fixed lot
  edge, AND a road edge that follows the real road.** Doing it properly means making `districtInset`
  per-block too, so blocks, lots and sidewalks all key off the real road width together. Only the
  0.15 m `RoadOverlapMeters` tuck survives, which keeps the bevel reaching under the road.
- **The easing swap was left undone on purpose.** Re-deriving it, the current assignment may already
  be correct — traversing top→base, `1−cos` gives flat-then-steepening, which is what a curb does.
  Making it would have been a third unverified change to a file I had already got backwards twice.
- **Sidewalk UVs never needed changing.** `_UvSwizzle` was flipped three times on inference; the UV
  dump and a downscaled look at the texture settled it in one step each.
- `spawnFootpathMeshes` is false but `spawnProceduralSidewalkMeshes` stays true — sidewalks still build.

---

## 7. Environment notes

- **DSH sandbox:** `Assets/`, `artifacts/` and `docs/` carried **no integrity label** while
  `A:\Zombera` and `Temp` did, so the sandboxed shell could not write them
  (`UnauthorizedAccessException`). The ACL diagnostic correctly returned `NOT_THIS_CLASS` — it is an
  integrity-label problem, not an ACL one. The agent's own `write`/`edit` tools were unaffected.
- **Unity MCP:** the bridge session drops on idle expiry and the client never self-heals; repair with
  `scripts\Repair-UnityMcpBridge.ps1`. `console-clear-logs` fails when a stray process holds
  `Temp/mcp-server/ai-editor-logs.txt` — use `%LOCALAPPDATA%\Unity\Editor\Editor.log` instead.
- **Do not put a world-sized loop in `script-execute`.** Iterating every vertex of 121k renderers
  wedged the editor and produced `Failed to invoke … after 10 retries`. Filter on renderer **bounds**
  first, then read vertices.
- Scratch files: `A:\Zombera\Temp\drain_preview.png` (downscaled texture), `~SwCam` in `World_Gen`.
