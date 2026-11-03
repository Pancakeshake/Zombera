# Grass design — research only

Status: design brief, no code and no scene edits. Evidence is from `A:\Zombera` (read-only) plus the external sources at the end.
Labels: **[E]** estimate, not profiled here; **[U]** unverified. Unlabelled project facts are cited by path:line.

## Recommendation

**Use Unity Terrain detail grass for v1, not a custom GPU-instanced renderer, and keep the painted MicroSplat ground beyond the detail distance.** Add a per-cell grass state (cut, height, regrow-at-hour) on each WorldState tile so the visual detail layer and the harvest/stealth data share one grid.

Why: the GPU is the limiter — 24.3–24.4 ms of a 29.5 ms built-player frame (`docs/playtest-loop.md:188-193`) — so the cheapest option that already has a distance cull and a density API wins. Terrain detail gives both without a new renderer: `detailObjectDistance` culls by camera distance and `detailObjectDensity` scales density (Unity manual, Terrain Settings). It also fits the existing 1 km terrain tiles and the 512-cell detail grid already allocated (`Assets/02_Shared/ScriptableObjects/World/Profiles/TerrainGridProfile.asset:18-21`; `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Tiles/WorldTerrainGridAllocator.cs:61-68`).

A GPU-instanced path is the upgrade, not the starting point: it is the only way to get per-instance LOD, per-ring density and a 60 m draw at high quality, but it needs a custom cull/stream path. The project's content streamer keeps tile content active out to 1500 m (`Assets/01_Game/02_World/Streaming/WorldTileContentStreamer.cs:40-46`), so naive instanced grass under the normal tile roots would render far beyond its useful range.

## 1. Rendering on our Unity Terrain world

**Project facts.**
- The active surface is Unity Terrain, not MapMagic (`AGENTS.md:7,9`). MapMagic legacy graphs still contain `GrassOutput200` nodes, e.g. `Assets/01_Game/02_World/Terrain/Graphs/Grasslands.asset:2186`, but those graphs are not the active world builder.
- Tiles are 1000 m (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Profiles/WorldMapSizeSettings.cs:13`). The shipped grid profile is heightmap 513, alphamap 512, vertical size 1600 m, sea-level offset −200 m, detail 512 at 16 samples/patch (`Assets/02_Shared/ScriptableObjects/World/Profiles/TerrainGridProfile.asset:15-21`); terrain base Y is `seaLevelWorldY + seaLevelOffsetY` (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Profiles/TerrainGridProfile.cs:27-28`). 512 detail cells over 1000 m is ~1.95 m per cell, which is the natural harvest/regrow cell size.
- For detail, the allocator sets only `SetDetailResolution`; it creates no detail prototypes and no detail layers (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Tiles/WorldTerrainGridAllocator.cs:61-68`). A scoped search of `Assets/01_Game` and `Assets/Editor` found no `DetailPrototype` or `SetDetailLayer` call, so the active runtime path adds no grass detail. Pre-authored detail in the baked `World` scene is **[U]** (the scene is a 1.78 GB binary).
- MicroSplat is bound as the terrain alphamap sync backend (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Core/WorldBuilderStackBootstrap.cs:40`), so it shades the ground; it does not add grass geometry.

**MicroSplat modules actually installed (all v3.9.0).**
alpha-hole, anti-tile, core, decal, global-texture, low-poly, mesh-terrain, mesh-workflow, procedural-texture, scatter, snow, streams, terrain-blending, tessellation, texture-clusters, trax, triplanar, urp6p3, wind (`Packages/com.jbooth.microsplat.*/package.json:2-4`).

**There is no MicroSplat grass/detail module installed.** There is no `com.jbooth.microsplat.grass` package under `Packages`. Core does contain an optional Vegetation Studio grass-map shader path — “Enable texturing of distant grasses” (`Packages/com.jbooth.microsplat.core/Scripts/VegetationStudio/Editor/MicroSplatVegetationStudio.cs:55`) — but Vegetation Studio itself is not installed (no package under `Packages`), so it is not active. The two nearest installed modules are not grass renderers:
- **Scatter** paints extra texture layers onto the terrain shader — “debris and other effects … an extra 32 textures” (`Packages/com.jbooth.microsplat.scatter/package.json:21`). It is per-pixel texturing, not blades.
- **Winds and Glitter** is a surface wind-particulate/glitter feature (`Packages/com.jbooth.microsplat.wind/package.json:20`; feature defines `_WINDPARTICULATE`, `_WINDSHADOWS`, etc. at `Packages/com.jbooth.microsplat.wind/Scripts/Editor/MicroSplatWindsAndGlitter.cs:31-52`). It is not grass wind.
- MicroSplat's `RestorePrototypes` restores `TerrainLayer` assets in the editor (`Packages/com.jbooth.microsplat.core/Scripts/MicroSplatTerrain.cs:325-436`); it does not create detail prototypes.

So “use MicroSplat grass” is not an available option in this project. MicroSplat stays the ground shader; grass geometry is a separate decision.

### Option comparison

| Option | Quality | Draw distance / wind | Per-frame cost | 1 km tiles, y = −200, terrain edits |
|---|---|---|---|---|
| **Unity Terrain detail grass** | Low–medium. Uniform clumps, one prototype LOD, no per-instance LOD. Good for lots, verges and parks; weak for hero-level tall grass. | `detailObjectDistance` is a single global cull distance; `detailObjectDensity` scales density. Terrain wind uses Speed/Size/Bending/Grass Tint (Unity Terrain Settings). Proposed 35–45 m, density scale 0.6–0.8. | **[E]** 1.5–3.0 ms GPU and 0.3–1.0 ms CPU at 45 m, one or two prototypes, no shadows. The active runtime creates no detail layers today, so this is additional; baked-scene detail is unverified. | Detail layers live on each TerrainData and are only drawn near the camera; y is automatic. Density does **not** know building/road footprints, so clear hooks are required. Height edits move the blades with the surface. |
| **GPU-instanced grass** (`DrawMeshInstancedIndirect` + compute/Burst cull) | High. Per-instance LOD, per-ring density, shader wind, exact fade. Best tall-grass look. | 0–60 m with rings: 0–10 m 20 clumps/m², 10–25 m 8/m², 25–45 m 2/m², 45–60 m fade, 60 m hard cull. Wind in the vertex shader, no CPU per blade. | **[E]** 1.5–4.0 ms GPU and 0.2–0.8 ms CPU for ~28 k visible clumps and ~172 k triangles (full circle; ~14 k/~86 k in a 180° view), no shadows, 60 m. Cost scales with visible instances and overdraw. `DrawMeshInstancedIndirect` and chunk/frustum/occlusion culling are the documented architecture in the Unity Grass Instancer reference. | Needs one instance buffer per tile/chunk, its own ~60 m streamer, and explicit Y refresh after height edits. y = −200 is harmless if every instance samples `Terrain.SampleHeight` + terrain origin. |
| **MicroSplat grass/detail** | **Not available.** Scatter is texture blending; Wind is particulate. No blades, no harvest state, no grass LOD. | N/A | N/A for grass. Scatter/Wind add terrain-shader work, not a grass draw. | N/A |

**Measured vs estimated.** The only measured frame numbers here are 24.3–24.4 ms GPU on 29.5 ms (`docs/playtest-loop.md:188-193`); the grass costs above are engineering estimates, not an outside benchmark. I did not find a comparable grass/meadow GPU benchmark for this project’s GPU and URP setup, so I did not borrow one. The 28 k / 172 k figure is a full-circle worst case for the ring plan, not a survey of the actual lots; sparse lots will be lower.

### GPU budget against 24 / 29.5 ms (targets are **[E]**; the 24/29.5 baseline is measured)

- 30 fps boundary is 33.3 ms; the measured frame is 29.5 ms, so there is about **3.8 ms** of frame headroom.
- A 2.0 ms grass target leaves ~1.8 ms for variance. A 3.5 ms grass cost still fits under 33.3 ms. A 4.0 ms addition reaches ~33.5 ms and loses 30 fps if the added cost is serial. **[E]**, because frame cost is not strictly additive.
- Recommendation: target **≤2.0 ms GPU** and **≤0.5 ms CPU** for grass; treat 3.5 ms as the absolute cap. Do not ship a 60 m, shadow-casting, high-density field without first freeing GPU time elsewhere.

### 1 km tiles, y = −200, and runtime edits

- **1 km tiles.** A detail layer is per-TerrainData; a 512×512 byte density layer is ~256 KB raw per tile, but only tiles near the camera are drawn. A GPU-instanced implementation must build per-tile/chunk buffers, not one world buffer, and must use its own short-range streamer; the normal content streamer activates at 1500 m (`Assets/01_Game/02_World/Streaming/WorldTileContentStreamer.cs:40-46`).
- **y = −200.** Never assume y = 0. Existing placements resolve ground as `Terrain.SampleHeight(worldPos) + terrain.transform.position.y` (`Assets/01_Game/02_World/CityPipeline/Roads/Scripts/CityStreetLampPlacer.cs:36-37`). Terrain detail does this internally. GPU instances must do it explicitly.
- **Runtime edits.** The world mutation service batches height/alphamap writes and calls `SyncHeightmap` (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Terrain/WorldTerrainMutationService.cs:9,157`). Runtime structure placement rewrites heights with `SetHeightsDelayLOD` (`Assets/01_Game/07_Building/Construction/RuntimePlacedStructureFixer.Processing.cs:206`). Detail density is independent of height: a slab placed on grass does not erase the detail layer, so every height/flatten footprint must also clear density or cut state. GPU instance positions need an explicit rebuild of the affected chunk.
- **Landscaping.** Not in live yet, so this research could not see it: `StructureRegistryHost` waits for it (`Assets/01_Game/02_World/Building/StructureRegistryHost.cs:3-5`) and `JobColumns` reserves its `landscape` column (`Assets/01_Game/00_Framework/Core/Jobs/JobColumns.cs:15`). It exists on branch `claude/terrain-landscaping-l4` and rewrites heights at runtime (dig, raise, flatten, smooth) as a squad job, pending its Unity slot. It saves per-tile height deltas and reapplies them when a tile streams in. So it is a second runtime height owner beside `RuntimePlacedStructureFixer`: a committed landscaping write must clear grass density and cut state in the same cells, and a reapplied delta must too. That hook belongs in landscaping's commit path; it is a later integration, not a v1 dependency. (`DiggingSystem` writes alphamaps, not heights: `Assets/01_Game/01_Core/Interaction/DiggingSystem.cs:95-99`.)

## 2. Where grass goes

Placement belongs in the World Builder, never in `World.unity`. Stage order is the registry DAG (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Core/WorldBuildStageRegistry.cs:178-351`; `docs/world-builder-pipeline.md:3-21`). `World.unity` is a 1.78 GB binary scene, so re-saving it is the wrong tool (`docs/playtest-loop.md:236`).

### Existing data that already knows each footprint

| Target | Existing data | Evidence |
|---|---|---|
| City lots and yards | `LotState.boundsXZ` / `outlineXZ`; `LotSubZone.Grass`; yard layer picks | `Assets/01_Game/02_World/CityPipeline/WorldBuilder/State/WorldGeographyState.cs:54-66`; `Assets/01_Game/02_World/CityPipeline/City/Scripts/LotSubZone.cs:10-13,41-42`; `Assets/01_Game/02_World/CityPipeline/Roads/Scripts/DistrictLotTerrainLayout.cs:94-99,132-165` |
| Parks | `CityDistrictType.Park` named areas; `BuildParks` | `Assets/01_Game/02_World/CityPipeline/City/Scripts/CityDistrictClusterPlanner.Parks.cs:40`; `Assets/01_Game/02_World/CityPipeline/Roads/Scripts/CityPrefabRoadNetworkBuilder.Parks.cs:30-66` |
| Fields | I found no dedicated field record. Derive from grass-family alphamap weight, as nature placement already does | `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Content/WorldNaturePlacer.SurfaceGates.cs:10-17,168-183`; `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Surfaces/WorldSurfacePainter.Blends.cs:228-243` |
| Verges | Road polyline width + sidewalk width / footpath offsets | `Assets/01_Game/02_World/CityPipeline/Roads/Scripts/RoadNetworkRuntime.cs:6-13`; `Assets/01_Game/02_World/CityPipeline/Roads/Scripts/CityFootpathPlacer.cs:31-34`; `Assets/01_Game/02_World/CityPipeline/Roads/Scripts/RoadNetworkSettings.cs:198-207` |
| Clear under roads | `RoadNetworkRuntime.Roads`; road stamp and infrastructure paint | `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Stages/StampInfrastructureTerrainStage.cs:43-46,71-83`; `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Stages/SyncInfrastructureSurfacesStage.cs:40`; `Assets/01_Game/02_World/CityPipeline/Roads/Scripts/RoadTerrainStamper.cs:172-181` |
| Clear under city buildings | `BuildingState.footprintXZ`; marker footprint | `Assets/01_Game/02_World/CityPipeline/WorldBuilder/State/WorldBuildingState.cs:22`; `Assets/01_Game/02_World/CityPipeline/City/Scripts/CityBuildingStreetFacingMarker.cs:16-17` |
| Clear under player/base pieces | `StructureRegistryHost` footprints; runtime flatten | `Assets/01_Game/02_World/Building/StructureRegistryHost.cs:40-55`; `Assets/01_Game/02_World/Building/PlayerStructureFixup.cs:118-134`; `Assets/01_Game/07_Building/Construction/RuntimePlacedStructureFixer.cs:71-104` |
| Clear under water | `HydrologyPlan.FootprintPlan`; water footprint features/points | `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Hydrology/HydrologyPlan.cs:110-111`; `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Hydrology/InlandWaterFootprintPlan.Core.cs:17-19,258-268`; `Assets/01_Game/02_World/CityPipeline/WorldBuilder/Stages/StampInfrastructureTerrainStage.cs:107-119` |

### Where a grass stage would sit (registry unchanged)

**Proposed slot: after `FinalizeTerrainTiles`, before `GroupContentByWorldTile`.** `FinalizeTerrainTiles` stitches neighbours, flushes heightmaps and marks tiles ContentReady (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Stages/FinalizeTerrainTilesStage.cs:32-52`); grass must use those final heights. `GroupContentByWorldTile` is what lets the streamer turn tile content on/off (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Stages/GroupContentByWorldTileStage.cs:8-12`; `Assets/01_Game/02_World/Streaming/WorldTileContentStreamer.cs:18-21`), so grass must be indexed before it.

Hard prerequisites would be `SyncInfrastructureSurfaces`, `PlaceBuildings`, `GenerateLotTerrain`, `BuildParks`, and `FinalizeTerrainTiles` (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Core/WorldBuildStageRegistry.cs:282-283,302-305,308-309,327-328`). `GroupContentByWorldTile` would need the grass stage as a hard prerequisite — that is a registry change and is **not made in this brief**. No stage order is invented here; the registry remains the source of truth.

## 3. Harvestable grass

**Job board.** One grass job per harvest cell (or small cluster), posted with `JobSpec` (`Assets/01_Game/00_Framework/Core/Jobs/JobSpec.cs:7-27`), `JobBoard.Post` (`Assets/01_Game/00_Framework/Core/Jobs/JobBoard.cs:91-120`), and an owner handler implementing `IJobWorkHandler` (`Assets/01_Game/00_Framework/Core/Jobs/IJobWorkHandler.cs:7-14`). Register it through `WorkManager.RegisterOwnerHandler` (`Assets/01_Game/03_Characters/Work/WorkManager.Owners.cs:26-45`). Reuse the existing `harvest` type mapping to the `farm` column (`Assets/01_Game/00_Framework/Core/Jobs/JobColumns.cs:105-108`); do not add a new column for v1. A 1–4 worker job with a `WorkAmount` proportional to cut biomass fits the fixed claim array (`Assets/01_Game/00_Framework/Core/Jobs/JobRecord.cs:15-37`) and repeat flag (`Assets/01_Game/00_Framework/Core/Jobs/JobSpec.cs:20-27`).

**Crafting.** Grass yields two new stackable materials: `mat_fibre` and `feed_hay`. The item model already supports id, display name, stack size, tags and economy value (`Assets/01_Game/06_Inventory/Items/ItemDefinition.cs:74-76,124-128,164-165`). Recipes are tag-based in `Assets/Resources/Zombera/Crafting/recipes.json` (e.g. rope takes 3 × `cloth`, `Assets/Resources/Zombera/Crafting/recipes.json:336-350`), and `CraftingRecipe` supports tagged inputs, outputs and work time (`Assets/01_Game/06_Inventory/Crafting/CraftingRecipe.cs:9-23`). Add a fibre recipe (or let `mat_fibre` carry the `cloth` tag) and a hay feed recipe; do not silently rewrite the existing rope recipe.

**Horses and livestock.** `HorseSaveData` stores id, position, health, stamina, owned and kind — no hunger/feed field (`Assets/01_Game/00_Framework/Core/Riding/HorseSaveData.cs:13-21`). I found no livestock system. Hay therefore has no consumer until one is added; that is a gameplay decision, not a grass-renderer feature.

**Save per tile.** The world state already has per-tile partitions (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/State/WorldState.cs:14,46-49`) whose `TerrainChunkState` carries detail resolution and modifications (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/State/WorldTerrainState.cs:8-21`). The whole world state is saved as one compressed payload (`Assets/01_Game/01_Core/Systems/SaveData/WorldSaveData.cs:10-28,48`). Put grass cut/height/regrow-at-hour in a per-tile grass block there; this is cheaper and more coherent than a second save provider. If a standalone binary store is preferred, `StructureTileStore` is the existing deterministic per-tile pattern (`Assets/01_Game/00_Framework/Core/Building/Structures/StructureTileStore.cs:9-14,105-124`; `Assets/01_Game/02_World/Building/Save/PlayerStructureSaveProvider.cs:33-48`). Jobs are already persisted by `JobSaveProvider` (`Assets/01_Game/09_SaveSystem/Providers/JobSaveProvider.cs:13-30`), so grass jobs need no extra job save.

**Time.** Use the existing scaled/absolute clock, not `Time.time`. `GameEnvironment` publishes `Hour`, `DayNumber`, `GameHoursAdvanced` and `ClockJumped` (`Assets/01_Game/00_Framework/Core/Environment/GameEnvironment.cs:14-18,53-60,86-108`). The world simulation advances by whole game hours (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Simulation/WorldStateSimulationService.cs:25-38`) and is synchronised to `DayNightController` by `WorldStateSimulationBridge.SynchronizeToDayNight` (`Assets/01_Game/02_World/Simulation/WorldStateSimulationBridge.cs:69-80`; `Assets/01_Game/01_Core/Environment/DayNightController.cs:108-112`). Regrow on the hourly tick; store `regrowAtHour` and apply clock jumps explicitly.

**Base building and digs.** `RuntimePlacedStructureFixer` is the runtime owner that flattens terrain under a placed structure (`Assets/01_Game/07_Building/Construction/RuntimePlacedStructureFixer.cs:71-104`; `Assets/01_Game/07_Building/Construction/RuntimePlacedStructureFixer.Processing.cs:206`). It must call the grass clear in the same footprint, including the blend band. For player structures the footprint is already registered through `StructureRegistryHost` (`Assets/01_Game/02_World/Building/PlayerStructureFixup.cs:118-134`), so clearing can use the registry rather than colliders. Landscaping digs: see §1. Landscaping is not in live yet; when it lands, its commit and reapply paths clear grass in the cells they write.

## 4. Gameplay

| Change | Owner (change belongs there) | Existing hook / constraint |
|---|---|---|
| Tall grass hides units | **Stealth / Perception**, not the grass renderer | `PerceptionService` resolves visibility through `SightModel.Visibility` (`Assets/01_Game/00_Framework/AI/Scripts/Perception/PerceptionService.Observers.cs:180-196`), whose inputs are cone, distance, light, posture, motion, transmission and stealth (`Assets/01_Game/00_Framework/Core/Perception/SightModel.cs:73-93`). `TargetExposure` currently carries id/position plus posture, speed, stealth and light (`Assets/01_Game/00_Framework/Core/Perception/TargetExposure.cs:4-12`), built at `Assets/01_Game/00_Framework/AI/Scripts/Perception/PerceptionService.Observers.cs:248-260`; there is no grass/concealment term today. Add one there; do not put perception logic in the grass stage. Tall-grass volume should be a gameplay query, not a mesh raycast per observer. |
| Units and vehicles trample grass | **Unit movement / Vehicles**; horse trample already exists in **Riding** | The only trample implementation found is the horse path: `TrampleRules.CanTrample` requires canter/gallop and speed (`Assets/01_Game/00_Framework/Core/Riding/TrampleRules.cs:10-18`), and `RideableHorse.TickTrample` scans the padded front half (`Assets/01_Game/02_World/Riding/RideableHorse.Trample.cs:28-59`). Vehicles publish `VehicleHitEvent` (`Assets/01_Game/03_Characters/Vehicles/VehicleEvents.cs:57`) but there is no grass trample. Grass should expose a “trample at XZ/radius/intensity” receiver; each movement owner calls it. |
| Fire spreads through dry grass | **World state simulation / building fire**, already the fire owner | `WorldStateSimulationService` applies building fire (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Simulation/WorldStateSimulationService.cs:223-245`), ticks active fires (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Simulation/WorldStateSimulationService.cs:259-304`), and writes a `BurnArea` terrain modification expanded 2 m beyond the building footprint (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Simulation/WorldStateSimulationService.Helpers.cs:38-63`; `Assets/01_Game/02_World/CityPipeline/WorldBuilder/State/WorldStateSchema.cs:24-28`). `BuildingFireState` stores active/startedAtHour/intensity (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/State/WorldBuildingState.cs:69-75`). Grass fuel, dryness and spread are **not** implemented; extend this owner rather than inventing a second fire system. |

## 5. Assets

**Already in the project.**
- Ground grass textures and layers: `Assets/01_Game/02_World/Terrain/Textures/grass_albedo.png`, `grass_normal.png`, `grass_roughness.png`, `grass_height.png`, `grass_ao.png`; `Assets/01_Game/02_World/Terrain/Layers/Grass_Sparse.terrainlayer`; `Assets/02_Shared/ScriptableObjects/World/Terrain/Terrain_Grass.asset`. These are ground albedo/normal/roughness sets, not grass cards.
- MicroSplat grass ground layers: `Assets/01_Game/02_World/Terrain/Materials/Microsplat/microsplat_layer_GrassGreen_0.terrainlayer`, `...GrassYellow_1`, `...sparse_grass_diff_2k_4`, and the `..._25` MeadowGrass layer. Again, terrain layers, not blade meshes.
- **No purpose-built lawn/tall-grass mesh or prefab was found.** `Assets/02_Shared/Prefabs/Props Library/Nature` contains three pine LOD prefabs and `SM_Bush Variant` (plus extra/retired tree prefabs); the lot decoration loader looks for foliage prefabs whose names contain “Grass” (`Assets/01_Game/02_World/CityPipeline/City/Scripts/CityLotDecorationCatalogLoader.cs:110-116`), but no prefab in that tree has “Grass” in its name.
- Legacy MapMagic demo grass: `Assets/03_ThirdParty/MapMagic/Demo/Grass/Meshes/Sedge.FBX` and `Assets/03_ThirdParty/MapMagic/Demo/Grass/Meshes/Nettle.FBX` (~27 KB each), with `Sedge.tif`, `Nettle.tif`, `Camomiles.tif` in the same demo folder. These are low-poly demo weeds, not a lawn system, and MapMagic is not the active terrain (`AGENTS.md:9`). Their licence is inherited from the MapMagic asset; **not separately verified** here.
- The active runtime allocator creates no grass detail prototypes (`Assets/01_Game/02_World/CityPipeline/WorldBuilder/Tiles/WorldTerrainGridAllocator.cs:61-68`), so there is no existing prototype to reuse; baked-scene prototypes remain **[U]**.

**What a pack adds.** Usable clump meshes with LODs, alpha-tested card textures, wind masks, density/season textures and prefabs. That is exactly what the project lacks for blades; the existing assets only cover the painted ground.

| Option | Price / licence (as read) | Fit |
|---|---|---|
| [Terrain & Grass Pack](https://assetstore.unity.com/packages/3d/environments/terrain-grass-pack-379910) (FlipGameDev) | **FREE**; Standard Unity Asset Store EULA; Extension Asset; 462.8 MB; URP compatible (Unity 6000.0.69) | Best free prototype candidate. Content not inspected, so mesh quality/count is **[U]**. |
| [Flora Grass & Flowers Terrain Detail Vegetation Green Pack](https://assetstore.unity.com/packages/3d/vegetation/flora-grass-flowers-terrain-detail-vegetation-green-pack-327160) (NAKO ASSETS) | **$11.99**; Standard EULA; Extension Asset; 193.9 MB; Built-in/URP/HDRP compatible (Unity 6000.0.44) | Closest art-only fit for terrain-detail grass; pack contents not inspected **[U]**. |
| [Advanced Grass System [URP]](https://assetstore.unity.com/packages/vfx/shaders/advanced-grass-system-urp-388948) (The Vayuputra) | **$9.99**; Standard EULA; Extension Asset; 8.8 MB; URP compatible (Unity 6000.0.67) | Shader/system, not an art pack; evaluate only if detail grass fails. |
| [URP GPU Instanced Grass & Vegetation](https://assetstore.unity.com/packages/tools/terrain/urp-gpu-instanced-grass-vegetation-fast-instanced-renderer-337682) (Ragnox) | **$79.99**; Standard EULA; Extension Asset; 4.7 MB; URP compatible (Unity 6000.3.1) | Renderer only; a possible Phase-3 shortcut, not a v1 purchase. |
| [Realistic Meadow Grass Pack](https://assetstore.unity.com/packages/3d/environments/landscapes/realistic-meadow-grass-pack-game-ready-foliage-356976) (KryxenForge) | **$15**; Standard EULA; Extension Asset; 948.4 MB; page says **URP not compatible** | Reject for this URP project as-is. |

**Asset recommendation.** Start with the free Terrain & Grass Pack for the Phase-2 look test. If it is not good enough, buy the $11.99 Flora pack before spending $79.99 on a renderer. Do not spend on MicroSplat modules for grass: none of the installed modules renders blades.

## Phased plan

**Phase 1 — offline proof (no code change).** Build a spreadsheet/whiteboard proof for one 1 km tile: eligible lot/verge/park area, detail cell count at 512, density, visible area at 45 m, estimated triangles/overdraw, and the 2 ms/3.5 ms budget. Separately, use the already-built player and existing probe flags (`-zomberaProbe=nodetails`, `halfres`, `noshadows`) to measure the current terrain-detail contribution (expected ~zero if no detail layers are authored) and establish the available GPU headroom (`docs/playtest-loop.md:244`). No code, no scene edit, no `World.unity` edit.

**Phase 2 — Unity slot (prototype, not pipeline).** One residential block and one road verge, one detail prototype, 35–45 m distance, density scale 0.6–0.8, no shadow casting. Measure `gpuMs`, `cpuMs` and frame time with the same built-player path. Accept only if grass is ≤2.0 ms GPU and the frame stays under 33.3 ms; 3.5 ms is the absolute cap. This is the go/no-go for Terrain detail.

**Phase 3 — World Builder integration.** New stage after `FinalizeTerrainTiles` and before `GroupContentByWorldTile`, with the hard prerequisites listed in §2; add the stage to `GroupContentByWorldTile`'s prerequisites. Clear density under roads, buildings, base pieces and water. Add a grass-owned short-range streamer only if the GPU path is chosen.

**Phase 4 — Harvest and persistence.** Per-tile grass state, `harvest` jobs on the farm column, `mat_fibre`/`feed_hay`, hourly regrowth, base-building clear hook. Add horse feed/livestock only after a consumer exists.

**Phase 5 — Gameplay.** Perception concealment input, unit/vehicle trample receivers, and grass fuel/dryness in the existing world-state fire owner. Each is an owner change, not a grass-renderer change.

## Sources

- Unity Terrain Settings (legacy 4.6.2 manual; detail distance/density and wind definitions still match the current API): https://docs.unity3d.com/462/Documentation/Manual/terrain-OtherSettings.html
- Unity Grass Instancer reference (indirect draws, compute buffers, chunk/frustum/occlusion culling): https://github.com/MangoButtermilch/Unity-Grass-Instancer
- Asset Store pages cited in §5; prices/licences/URP compatibility as read on those pages.
- Project evidence is cited inline by path and line.

## Consumers agreed after the review (2026-11-03)

- **Wildlife:** `feed_hay` carries the tag `feed` and no nutrition value. A grass-height query at world XZ comes later, for penned
  grazing that cuts grass; v1 wild grazing is animation only, and penned animals eat feed items.
- **Farming-Cooking** owns `livestock.json` (feed kg/day per species) and the list of items that count as feed.
- **Farming-Cooking (2026-11-03):** lists `feed_hay` by id at 1.0 kg of feed per unit, so the `feed_hay` item weighs 1 kg.
  Its own `mat_animal_feed` also takes the `feed` tag.
