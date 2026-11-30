# Godot 4.7.2 Zombera Marathon — 2-Director Split Contract

This contract coordinates **Claude Marathon Director (Track A)** and **Antigravity Director (Track B)** working in parallel with zero file, MSBuild, GPU, or artifact collisions.

## Worktrees & Branches (Strictly Isolated)

| Director | Track | Worktree | Branch | Artifact Lane |
|---|---|---|---|---|
| **Claude Marathon Director** | Track A — World, `105` Kit Buildings, `101` Edge-Kit, Terrain/Water, Forward+ GFX/VFX, Visual QA | `A:\ZomberaTemp\wt-godot-claude` | `godot/claude-world-gfx` | `A:\Zombera\artifacts\godot-factory\claude\` |
| **Antigravity Director** | Track B — `56` Vehicle GLBs, UMA Characters/Garments, `m1-round-51` Combat, `i1-round-48` Interiors, Jolt/NavMesh, Crimson UI, HTTP Bridge | `A:\ZomberaTemp\wt-godot-agy` | `godot/agy-sim-gameplay` | `A:\Zombera\artifacts\godot-factory\agy\` |
| **Integrated Gate Rollup** | Sync Gate Merges (`Gate 1`, `Gate 2`, `Gate 3`) | `A:\Zombera` (or dedicated merge wt) | `chore/deepseek-bridge-blender-pipeline` | `A:\Zombera\artifacts\godot-factory\integrated\` |

## Disjoint Ownership (NEVER Cross Boundaries)

- **Shared Frozen Contracts (DO NOT edit without gate sync):**
  - `tools/godot-spike/scripts/Contracts/GodotSubsystemContracts.cs`
  - `tools/godot-spike/scripts/ZomberaMain.cs`
  - `tools/godot-spike/scripts/Acquire-GodotGpuLock.ps1`
- **Claude Track A Owns:**
  - `tools/godot-spike/scripts/Qa/` (`Capture-GodotQaSuite.ps1`, `Run-CodexGodotCritic.ps1`, `GodotBenchmarkRunner.cs`)
  - `tools/godot-spike/scripts/World/` (`GodotSubsystemBootstrap.Claude.cs` implementing `static partial void RegisterWorldAndQa`, `GodotTerrainAndWaterBuilder.cs`, `GodotKitBuildingStreamer.cs`, `GodotStreetscapeDresser.cs`)
  - `tools/godot-spike/scripts/Rendering/` (`GodotForwardPlusDirector.cs`, `GodotVfxPool.cs`)
  - `tools/godot-spike/shaders/` (`terrain_splat.gdshader`, `water_forward_plus.gdshader`, `foliage_wind.gdshader`, `building_tint.gdshader`)
  - `tools/godot-spike/scripts/ZomberaWorldLocator.cs`, `tools/godot-spike/scripts/ZomberaSceneBuilder.cs`
- **Antigravity Track B Owns:**
  - `tools/godot-spike/scripts/Actors/` (`GodotSubsystemBootstrap.Antigravity.cs` implementing `static partial void RegisterActorsAndGameplay`, `GodotVehiclePool.cs`, `GodotCharacterRigPool.cs`)
  - `tools/godot-spike/scripts/Combat/` (`GodotWeaponGripModifier.cs`, `GodotCombatVisualBridge.cs`)
  - `tools/godot-spike/scripts/Interiors/` (`GodotInteriorBindingsLoader.cs`, `GodotInteriorDresser.cs`)
  - `tools/godot-spike/scripts/Gameplay/` (`GodotPhysicsAndNavSystem.cs`, `GodotPlaytestController.cs`)
  - `tools/godot-spike/scripts/Ui/` (`GodotCrimsonUiController.cs`, `ZomberaHud.cs`)
  - `tools/godot-spike/scripts/Bridge/` (`GodotHttpControlBridge.cs`) + `tools/orch-hub/` Godot launch endpoint
  - `tools/godot-spike/scripts/ZomberaEntityRenderer.cs`, `tools/godot-spike/scripts/ZomberaCameraController.cs`
  - `tools/godot-spike/shaders/modular_character.gdshader`

## Shared GPU Lock & Go/No-Go Target

- **GPU Lock:** Wrap every real-GPU D3D12 `--screenshot` / `--benchmark-frames` run with `tools/godot-spike/scripts/Acquire-GodotGpuLock.ps1` (`A:\Zombera\artifacts\godot-factory\.gpu.lock`). Headless `dotnet build` and `--headless -- --smoke-test` run concurrently without locking.
- **Hard Guardrails:** ZERO edits to Unity `Assets/` or `ProjectSettings/`; `< 500` lines/file; cognitive complexity `< 15`; zero per-frame allocations in `_Process`; never `using UnityEngine;` in Godot scripts.
- **Go/No-Go Performance Gate:** `1440p >= 60 FPS`, 1% low `>= 45 FPS` (`p99 <= 22.2 ms`), VFX/horde spike `<= 2.5 ms`, in-process sim `p95 <= 2.0 ms`, `0` critical Codex visual defects, score `>= 85/100` on RX 6800 XT D3D12 Forward+ with `105` kit buildings, `56` vehicles, walkable interiors, and `+260` zombies.
