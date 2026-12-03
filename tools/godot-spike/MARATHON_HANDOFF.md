# Godot 4.7.2 (.NET / C#) Zombera Marathon Handoff

## 1. Mission & Strategic Goal

Build and harden **Zombera’s Godot game**, located under `tools/godot-spike/`. Godot 4.7.2 runs C# on .NET 10 with Forward+ rendering and Jolt physics. The runtime uses the project’s existing .NET simulation libraries in-process. The directory and project names are historical. See the root `AGENTS.md` for the active checkout and standard game launch.

**Marathon target.** Measure 60 FPS open-world performance and visual quality in the integrated Godot game, including horde encounters, vehicles, buildings, weather, day/night transitions and imported character models. The inventory and timings below describe the original baseline.

---

## 2. Hard Isolation & Repo Guardrails

1. **ZERO edits to Unity `Assets/` or `ProjectSettings/`.** Reference `SimCore`, `UnityCore`, and `WorldSim` strictly read-only via `<ProjectReference>`.
2. **Artifact isolation:** Store ALL Godot marathon state, screenshots, telemetry JSON, logs, and Codex visual critiques strictly under **`A:\Zombera\artifacts\godot-factory\`**. NEVER touch `artifacts/factory/`, `artifacts/combat-factory/`, `artifacts/vfx-factory/`, `artifacts/outbreak-factory/`, `artifacts/sandbox-factory/`, `artifacts/factions-factory/`, `artifacts/ui-factory/`, or `artifacts/asset-factory/`.
3. **Code discipline (`AGENTS.md` §2 & §5):**
   - Keep every `.cs` file **< 500 lines** and every method **cognitive complexity < 15**.
   - **Zero per-frame allocations** (no LINQ, `ToList`, string churn) in `_Process` / `_PhysicsProcess`.
   - Batch large entity sets via `MultiMeshInstance3D` / `RenderingServer` instead of per-entity `Node3D` thrashing across the C#↔C++ boundary.
   - Never add `using UnityEngine;` in Godot scripts (`ZomberaOrchHub.WorldSim` defines `UnityEngine.Vector2/Vector3` shims that clash with `Godot.Vector2/Vector3`). Use `Godot.Environment` explicitly (clashes with `System.Environment`).

---

## 3. Verified Toolchain & Environment

| Item | Verified Value |
|---|---|
| **Godot Version** | `4.7.2.stable.mono.official.ed1daf0bf` (`.NET` / C# edition) |
| **GUI Binary** | `%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe` |
| **Console Binary** | `%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe` |
| **CLI Shims (User PATH)** | `%LOCALAPPDATA%\Programs\Godot\bin\godot.cmd` and `godot-gui.cmd` |
| **Offline NuGet Feed** | `tools/godot-spike/nuget.config` → `%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\GodotSharp\Tools\nupkgs` (`Godot.NET.Sdk/4.7.2`) |
| **.NET SDK** | `10.0.203` (`<TargetFramework>net10.0</TargetFramework>` builds cleanly with `Godot.NET.Sdk/4.7.2`) |
| **GPU** | **AMD Radeon RX 6800 XT** (`Vulkan 1.4.315 - Forward+` and `D3D12` both verified) |
| **Physics Engine** | `Jolt Physics` enabled in `tools/godot-spike/project.godot` |

---

## 4. Current Project Inventory (`A:\Zombera\tools\godot-spike\`)

- **Project & Solution:** `project.godot`, `ZomberaGodotSpike.csproj`, `ZomberaGodotSpike.sln` (classic `.sln` format), `nuget.config`, `.gitignore`
- **Linked Pure `.NET` Dependencies (Read-Only):**
  - `tools/offline-world/simhost/SimCore.csproj` (`Zombera.Sim`, 243 `.cs` files)
  - `tools/orch-hub/src/ZomberaOrchHub.UnityCore/ZomberaOrchHub.UnityCore.csproj` (776 `.cs` files)
  - `tools/orch-hub/src/ZomberaOrchHub.WorldSim/ZomberaOrchHub.WorldSim.csproj` (60 `.cs` files + linked Traffic, Crowd, Road geometry)
- **Scene & Shader:**
  - `scenes/Main.tscn` (6 lines — thin root attached to `ZomberaMain.cs`)
  - `shaders/terrain_splat.gdshader` (72 lines — procedural grass/dirt/rock/sand + macro/micro noise + rain wetness shader)
- **C# Runtime Scripts (all < 500 lines):**
  - `scripts/ZomberaWorldLocator.cs` (108 lines) — auto-resolves repo root, best `scene.json` + `terrain.bin`, and GLB assets
  - `scripts/ZomberaSceneBuilder.cs` (403 lines) — Forward+ `PhysicalSkyMaterial`, 4-split CSM `DirectionalLight3D`, SSAO/Glow/VolumetricFog, `GpuParticles3D` storm rain, procedural terrain mesh, `RoadMeshStreamBuilder` `ZRM1` binary mesh loader (9 floats/vert: `pos, norm, rgb`), grounded batched `MultiMesh` city buildings
  - `scripts/ZomberaEntityRenderer.cs` (242 lines) — runtime `GltfDocument` player loader (`uma_male_animated.glb`), `MultiMesh` pools for vehicles/civilians/zombies/squad + `+260` horde stress ring
  - `scripts/ZomberaCameraController.cs` (125 lines) — Kenshi/RTS pan/orbit/zoom + left-click terrain pick
  - `scripts/ZomberaHud.cs` (169 lines) — Crimson-styled `Control` HUD (FPS, frame ms, in-process `StepMs`, time-of-day, outbreak %, weather cycle, `+260 Horde`, GFX preset, pause, city jump)
  - `scripts/ZomberaMain.cs` (206 lines) — thin coordinator + `--smoke-test` + `--screenshot <path>` CLI flags
- **User Launchers (Desktop, D3D12):**
  - `Run-GodotSpike.cmd` / `Play Zombera Godot 4.lnk`
  - `Launch-GodotEditor.cmd` / `Open Zombera in Godot 4 Editor.lnk`

### Existing World Data & GLB Assets Used
- **Default World Seed:** `artifacts/offline-world/road-kit/city-pad-mix/partial-production-profiles/` (`scene.json` 1.76 MB, `terrain.bin` 1.05 MB, `assembled-buildings.json` 1.77 MB, `road-meshes.json` 1.14 MB — 1,611 placed buildings, 69 roads, 165 junctions)
- **Character / Garment GLBs:** `artifacts/orch/gamesim-assets/` (`uma_male_animated.glb`, `uma_female_animated.glb`, `uma_garments_male.glb`, `uma_garments_female.glb`, `uma_garments_manifest.json`, `humanoid_animated.glb`)
- **Vehicle GLBs:** `artifacts/orch/gamesim-assets/vehicles/*.glb` (`svp_*` civilian + `mil_*` military vehicles)

---

## 5. Verified Baseline & Autonomous CLI Commands

### Build (~4.7 s, 0 warnings, 0 errors)
```powershell
dotnet build "A:\Zombera\tools\godot-spike\ZomberaGodotSpike.csproj" -c Debug --verbosity minimal
```

### Headless Sim Smoke Test (~2 s)
```powershell
$godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
& $godot --headless --path "A:\Zombera\tools\godot-spike" -- --smoke-test
```
**Verified baseline output:**
```text
[ZomberaGodotSpike] RepoRoot=A:\Zombera Seed=partial-production-profiles HasWorld=True
[SMOKE_OK] Tick=14 StepMs=1.42 Buildings=626 RoadTris=2227 Cars=8 Peds=18 Zombies=0 PlayerGlb=True
```

### Real-GPU 1600×900 Screenshot Capture (Works 100% Autonomously on RX 6800 XT!)
```powershell
$godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
New-Item -ItemType Directory -Force -Path "A:\Zombera\artifacts\godot-factory\shots" | Out-Null
& $godot --rendering-driver d3d12 --path "A:\Zombera\tools\godot-spike" -- --screenshot "A:\Zombera\artifacts\godot-factory\shots\baseline.png"
```
**Verified baseline metrics:** `~652 FPS` uncapped (`1.5 ms` frame) on RX 6800 XT Forward+, `0.48–1.00 ms` in-process `GameSimWorldHost.Step`, `626` grounded buildings, `2,227` road tris, `uma_male_animated.glb` loaded. (`vsync_mode=1` is currently set in `project.godot`; pass `--disable-vsync` or toggle in code for uncapped benchmarks.)

---

## 6. Solved Gotchas (Do Not Re-Hit)

1. **Agent sandbox desktop isolation:** Agent `run_command` runs in an isolated Win32 desktop (`0/332` host processes expose `MainWindowTitle` to the shell), so GUI windows launched from agent shells won't appear on the user's taskbar. **Do not waste turns trying to pop desktop windows from the sandbox.** Run your autonomous build → `--smoke-test` → real-GPU `--screenshot` → Visual QA loop via CLI; for user live preview, either let the user click `Run-GodotSpike.cmd` OR wire a "Launch Godot 4" endpoint in desktop `ZomberaOrchHub` (Milestone G6).
2. **Stale Overwolf Vulkan overlay:** Vulkan logs harmless Overwolf JSON loader errors to stderr (and `--editor` hung once on Vulkan). Prefer `--rendering-driver d3d12` for clean stderr and reliable Editor/CLI runs, and benchmark both D3D12 and Vulkan when profiling.
3. **Batch `%~dp0` trailing backslash:** Always `cd /d "%~dp0"` + `--path "."` in `.cmd` launchers (never `--path "%~dp0"`).
4. **Classic `.sln` required:** `.NET 10` `dotnet new sln` defaults to `.slnx`; Godot Editor expects classic `.sln` (`--format sln`).
5. **Sloped-lot building grounding:** `b.Y` in `partial-production-profiles` can exceed `terrain.bin` height on hills; keep grounding buildings to `terrain.Sample(b.X, b.Z) - foundationSink` (or load graded foundation pads from `assembled-buildings.json`).

---

## 7. Marathon Roadmap (Milestones G1 → G6)

Work sequentially, verify each milestone with `dotnet build` + `--smoke-test` + real-GPU screenshots + Codex Visual QA Critic, and record pass/fail + frame-time metrics in `artifacts/godot-factory/state.json`.

- **G1 — Automated Visual QA Harness & Benchmark Suite**
  - Extend `ZomberaMain.cs` CLI flags (`--hour`, `--weather`, `--outbreak`, `--horde`, `--cam x,z,yaw,pitch,dist`, `--benchmark-frames N`, `--shots-dir <dir>`).
  - Add `scripts/Capture-GodotQaSuite.ps1` producing a deterministic 6-shot matrix (**Day Overview, Street-Level Close-Up, Golden Hour, Storm Rain, Night Lighting, +260 Horde Stress**) + `telemetry.json` (avg FPS, 1% low ms, p95 sim `StepMs`, VRAM).
  - Wire Codex Visual Critic red-pen pass writing `artifacts/godot-factory/round-NN/critique.json`.

- **G2 — Real 3D Assets & Animation (Zero Boxes/Capsules)**
  - Replace box cars with real pooled meshes extracted from `artifacts/orch/gamesim-assets/vehicles/*.glb` (`svp_*` + `mil_*`) with proper wheel-to-ground offset, headlights, and yaw alignment.
  - Replace capsule peds, squad, and zombies with real GLB humanoids + garment variations (`uma_male_animated.glb`, `uma_female_animated.glb`, `uma_garments_*.glb`), driving idle/walk/run/chase animations and LOD swap to instanced proxies at distance.

- **G3 — City Architecture, Streets & Terrain Realism**
  - Upgrade `CityBuildingWalls/Roofs` using `assembled-buildings.json` (real multi-part building shells, pitched/flat roofs, windows, doors, porches, commercial storefronts) + textured PBR materials (siding, brick, concrete, asphalt, sidewalk).
  - Fix any remaining ZRM1 crosswalk/curb artifacts, add instanced street furnishings (street lamps, power poles, trees/foliage via `MultiMesh` with wind sway), and upgrade `terrain_splat.gdshader` with normal/roughness detail + rain puddles.

- **G4 — Forward+ Graphics, Lighting & VFX Parity**
  - Tune lighting so it competes directly with Unity URP: SDFGI / ambient sky bounce, night-time street lamp + vehicle headlight + flashlight lighting, crisp CSM shadows with zero acne/peter-panning, volumetric fog/god-rays, storm lightning, blood/scorch decals, fire & explosion GPU particles.
  - Prove steady `>= 60 FPS` (1080p/1440p) and `<= 2.5 ms` VFX/horde spike budget on RX 6800 XT.

- **G5 — Playable Gameplay, Physics & Nav Integration**
  - Wire `Jolt Physics` terrain/building colliders + `NavigationServer3D` (or `DotRecast`) runtime baking.
  - Connect `PlaytestHost` (`ZomberaOrchHub.WorldSim.Playtest`) for real melee/firearm combat, looting, inventory, base building, barricades/doors, and vehicle driving, plus Crimson Containment UI panels.

- **G6 — Live Hot-Control Bridge & Desktop Launch Integration**
  - Add a lightweight local HTTP control endpoint inside `ZomberaGodotSpike` (camera move, weather/time/outbreak control, live viewport PNG capture, state inspection) so agents can drive an already-open desktop window cleanly.
  - Add a "Launch Godot 4" action to desktop `ZomberaOrchHub` so the user (or OrchHub automation on the real desktop) can open/focus the live Godot window in one click.
