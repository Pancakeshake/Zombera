# Zombera Godot 4.7.2 — Native GDExtension Roadmap (Milestones G8–G10)

**Scope:** Post-Gate-3 native C++/Rust GDExtensions layered cleanly onto the existing **Godot 4.7.2 (.NET 10 / C# / Forward+ / Jolt Physics)** architecture with **zero custom engine forks**. All gameplay, survival, base building, economy, and UI stay in C# (`SimCore`, `UnityCore`, `WorldSim`, `ZomberaGodotSpike`); GDExtensions are adopted strictly where native GPU/voxel/SDK/SIMD throughput unlocks capabilities beyond pure C#.

---

## Architecture Principles

- **Zero Engine Recompile:** Every extension ships as a standard `.gdextension` manifest + signed Windows x64 DLL under `tools/godot-spike/addons/<ext>/bin/`.
- **Thin Typed C# Facades:** Never scatter dynamic `ClassDB` / `Call(...)` strings across gameplay scripts. Wrap each native extension behind a `< 250`-line C# facade implementing an interface with a headless-safe `Null*` fallback so `--smoke-test` and CI remain 100% deterministic without external runtimes.
- **Measure Before Migrating:** Only move hot loops out of `.NET 10` when real 1440p benchmarks prove a sustained CPU bottleneck.

---

## Milestone G8 — Diggable & Modifiable Terrain (Hybrid `Terrain3D` + `godot_voxel`)

### Technology Comparison

| Capability | `Terrain3D` (Clipmap Heightmap) | `godot_voxel` (Transvoxel SDF) | **Chosen Hybrid** |
|---|---|---|---|
| 4–16 km macro streaming & 32-layer splatmaps | Native GPU clipmap (`< 0.4 ms`) | Heavy RAM/meshing at 16 km | **`Terrain3D` macro shell** |
| Surface trenches, foxholes, bomb craters, road grading | Direct heightmap texture write + hole mask | Supported, higher triangle cost | **`Terrain3D` runtime edit** |
| True overhangs, tunnels, subterranean bunkers & basements | Impossible (single-value heightfield) | Native smooth Transvoxel SDF | **`godot_voxel` local volumes** |
| Jolt Physics runtime collider sync | Fast regional `HeightMapShape3D` patch | Async per-chunk `ConcavePolygonShape3D` | **Both, region-budgeted** |

### Hybrid Design & Seam Handoff

0. **Tier-1 Direct Reuse (Already Compiled in `ZomberaOrchHub.UnityCore`):** Zombera's entire 40-file pure-C# landscaping engine (`Assets/01_Game/00_Framework/Core/Landscaping/` — `BrushShape`, `ConstraintPipeline`, `ProtectionMask`, `TileDeltaStore`, `JobPlanner`, `VolumeMeter`, `YieldModel`, `LandscapeSaveData`, `LandscapeWorkHandler`, `TerrainEditQueue`) is **already linked into `ZomberaGodotSpike.csproj`**. Godot only implements the 34-line `Zombera.Landscaping.ITerrainTileSurface` + `ITerrainSurfaceSource` adapter (`ReadHeights`, `WriteHeightsDelayLod`, `SyncHeightmap`, `PaintDirt`, `RemoveTreesInside`) backed by `Terrain3D` + Jolt + async `NavigationServer3D` — zero landscaping logic rewritten!
1. **Macro World (`Terrain3D`):** Streams the seeded Zombera terrain (`terrain.bin`) and supports live surface sculpting (`DigTrench`, `ApplyCrater`, `FlattenPad`) plus exact `1 m` clipmap visibility holes (`control_map` hole bit) wherever a basement, bunker hatch, or mine shaft pierces the surface.
2. **Subterranean Volumes (`godot_voxel`):** `VoxelTerrain` with `VoxelMesherTransvoxel` (`16×16×16` chunks, `0.5 m` voxel size) activates ONLY inside registered underground bounding boxes (player-dug bunkers, house basements, road underpasses, caves). Surface-to-voxel rims are collared with modular concrete/timber retaining lip meshes so the heightfield hole seam is invisible.
3. **Jolt Physics Synchronization:**
   - Surface edits queue a dirty `32×32` height sub-grid rebuild on `GodotPhysicsAndNavSystem`'s Jolt `StaticBody3D` (`<= 1.2 ms` budget per edit) and trigger a local `NavigationServer3D` patch bake (`±24 m`).
   - Voxel edits rebuild only touched `16³` chunk colliders on worker threads and swap Jolt `ConcavePolygonShape3D` shapes capped at **`<= 2` chunk swaps/frame** to eliminate frame-time spikes.
4. **Save-Delta Serialization (`world-deltas.ztd`):**
   - Base terrain remains purely seed-reproducible (never serialize untouched terrain).
   - Store surface edits as a compact append-only op log (`{op, x, z, radius, depth, holeFlag}`), and voxel edits as Zstd-compressed SDF delta blocks keyed by chunk `(cx, cy, cz)` — keeping multi-hour base excavation saves `< 2 MB`.

**G8 Exit Gate:** Player digs a 4 m defensive trench + excavates a 2-room underground bunker beneath a safehouse, zombies path around/into the trench via updated NavMesh + Jolt colliders, save/reload restores exact geometry in `< 400 ms` with `1% low >= 60 FPS` at 1440p.

---

## Milestone G9 — `GodotSteam` C++ GDExtension (Co-op Networking & Workshop)

### Integration Plan

1. **Drop-In Binary:** Install prebuilt `GodotSteam` GDExtension (`addons/godotsteam/godotsteam.gdextension` + `libgodotsteam.windows.*.dll`) matching Godot 4.7.x ABI — zero Godot source build required.
2. **C# Facade (`scripts/Net/GodotSteamFacade.cs`):**
   - Wraps `Engine.GetSingleton("Steam")` behind `IZomberaOnlineService` with automatic `NullOnlineService` fallback when Steam client is absent or `--smoke-test` is active.
   - Pumps `Steam.Call("run_callbacks")` once per `_Process` tick (zero per-frame allocations).
3. **Co-op Transport Parity (Replacing Unity NGO + Relay):**
   - **Lobbies:** `createLobby(FRIENDS_ONLY / PUBLIC, 4)`, lobby metadata (`seed`, `day`, `outbreakStage`, `modsHash`), Steam overlay join invites.
   - **P2P Relay & NAT Punchthrough:** `SteamNetworkingSockets` SDR (Steam Datagram Relay) wired as a custom `MultiplayerPeer` backing Godot's `SceneMultiplayer` for listen-server host + 3 clients, syncing player transforms, combat hits, container loot, and G8 terrain delta ops.
4. **Steam Workshop Mod Loader:** Queries subscribed UGC items via `getSubscribedItems()`, validates `zombera-mod.json` manifests (weapons, garments, props, maps), and overlays them cleanly onto `ZomberaAssetPaths` / `InteriorPropBindingsCatalog` without mutating base game files.

**G9 Exit Gate:** Two machines (or loopback test accounts) join a Steam lobby via SDR relay with `< 5 ms` relay overhead, sync combat + barricade placement + G8 terrain edit deltas, and load a sample Workshop prop pack cleanly.

---

## Milestone G10 — Rust/C++ Native Crowd & Flow-Field Worker (`gdext` / `godot-cpp`)

### Explicit Profiling Trigger (No Premature Rewrite)

Stay in `.NET 10` C# + `System.Numerics.Vector<float>` SIMD for all standard hordes (`<= 1,500` zombies). Promote to a native GDExtension **only when telemetry meets either trigger:**
- In-process crowd/steering CPU exceeds **`> 3.5 ms` p95** at **`5,000+` active zombies**, OR
- 1440p `1% low FPS` drops below **`60 FPS`** attributable to C# GC pause or `MultiMesh` transform marshaling overhead.

### Native Worker Architecture (`addons/zombera_crowd/`)

1. **Toolchain Choice:** Prefer **Rust (`gdext` + `rayon`)** for memory-safe lock-free parallel job scheduling (or **C++20 `godot-cpp`** if reusing existing C++ build infra).
2. **Multi-Goal Flow Fields & Spatial Hash Boids:**
   - Maintains a `2 m` grid Dijkstra/Eikonal flow field updated asynchronously when player/noise/barricade goals shift (`< 0.6 ms` on background threads across `256×256` active cells).
   - Computes agent advection, local spatial-hash separation, and obstacle sliding in Structure-of-Arrays (SoA) AVX2 loops across all `5,000–20,000` active agents.
3. **Zero-Copy GPU Handoff (`RenderingServer.MultimeshSetBuffer` + VAT):**
   - Worker writes directly into a double-buffered `PackedFloat32Array` matching Godot's exact `MultiMesh` stride (`12` floats `Transform3D` + `4` floats `CUSTOM_DATA`: `{vatClipRow, animPhase, bloodMask, tintSeed}`).
   - Main thread performs a single `RenderingServer.MultimeshSetBuffer(multimeshRid, frontBuffer)` call per frame (`< 0.15 ms`, zero managed heap allocations, zero per-instance Godot API calls).
   - Vertex shader decodes pre-baked **Vertex Animation Textures (VAT)** exported headlessly from Blender 5.1 (`scripts/blender/`) for full horde locomotion, hit stagger, and death collapse in **1 draw call per LOD tier**.

**G10 Exit Gate:** `5,000` animated horde zombies navigating live city streets + carved barricades sustain **`<= 2.5 ms` crowd CPU**, **`<= 10` extra draw calls**, and **`>= 60 FPS` 1% low** at `2560×1440` Forward+.

---

## Packaging & CI Checklist

- [ ] Pin exact GDExtension ABI compatibility (`compatibility_minimum = "4.7"`) in every `.gdextension` file.
- [ ] Keep all native binaries out of Unity `Assets/` (strictly under `tools/godot-spike/addons/`).
- [ ] Run `Run-GodotMarathonCycle.ps1 -UiSweep -QaSuite -RunCritic -AutoIngestCritique` with `gpuContenders == []` before signing off any G8/G9/G10 performance claim.
