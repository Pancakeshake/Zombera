# Zombera — AI agent instructions

## 1. Game runtime and project checkout

**Godot is Zombera’s sole active game engine.** Implement gameplay, rendering, UI, physics, navigation, content integration, tests and releases in the Godot .NET project under `tools/godot-spike/`. The existing directory, assembly and script names contain “Spike” for historical reasons. The game uses Godot 4.7.2 .NET, C# on .NET 10, Forward+ rendering, and Jolt 3D physics. Preserve the former Unity project as historical data. New work ships through Godot.

The game is a zombie survival RTS with squad control, procedural worlds, base building, factions and crafting. Its entry scene is `res://scenes/Main.tscn`. The Godot project references the existing engine-independent SimCore, UnityCore and WorldSim .NET libraries. Keep those project references and the simulation’s persisted data contracts. The name `UnityCore` identifies a shared .NET library.

**Pick the checkout used by the player.** Run `tools/godot-spike/Run-GodotSpike.cmd` from the main repository to start the integrated game. The launcher chooses the current checkout when `scripts/Ui/GodotBootFlowController.cs` exists in the Godot project. Otherwise it uses `A:/ZomberaTemp/wt-godot-playtest/tools/godot-spike/`. Set `ZOMBERA_REPO_ROOT=A:/Zombera` for local runs that use the shared world data. The editor launcher opens its own checkout. Pass the resolved project to the CLI for builds, editor runs and verification.

| Location | Responsibility |
|---|---|
| `tools/godot-spike/project.godot`, `scenes/` | Game settings and scene entry points |
| `tools/godot-spike/scripts/` | Runtime integration, gameplay and subsystem registration |
| `tools/godot-spike/assets/`, `shaders/` | Game resources, imported art, shared materials and spatial shaders |
| `tools/offline-world/`, `tools/orch-hub/` | Shared simulation, world data and offline test harnesses |
| `scripts/blender/`, `docs/agents/` | Asset authoring tools and subsystem runbooks |
| `artifacts/` | Local build, test and capture evidence |

## 2. Code size and complexity

- New and changed C# files stay below 500 lines. When extending an oversized file, put the new responsibility in a cohesive partial, collaborator or data type. Keep unrelated legacy cleanup out of the change.
- Every new or changed method has cognitive complexity below 15. Prefer guard clauses, explicit states and small focused methods. Extract nested loops deeper than two levels.
- Keep fields, Godot lifecycle methods and primary responsibilities in the main file. Name partials `ClassName.Responsibility.cs` and add a header describing their scope. Match the original namespace and partial declaration.

## 3. Game architecture

- Follow the owner of a behavior. `ZomberaMain` composes the runtime through the subsystem bootstrap and contracts. Put simulation rules in their existing .NET owner and Godot input, presentation, physics and streaming in the appropriate Godot subsystem.
- Respect the boot flow and the current game screen. Load world resources during world loading. Run simulation and player interaction when the session is playing. Respect pause and unload. Keep menus lightweight.
- Prefer scene-visible resources, exported parameters and explicit registration. Make dynamic registration idempotent. Promote repeated tuning values to a shared resource or exported field.
- Reuse the world terrain sampler and streaming lifecycle for grounding and navigation. Wait for terrain readiness before spawn, check slope where appropriate, and clean up tile resources when streamed out.
- Use shared meshes/materials and `MultiMeshInstance3D` for large repeated populations where the owner supports instancing.

## 4. Content and shared materials

- Use the owning asset pipeline. For a registered recipe, inspect `orch asset` and its input/output checks before running it. Product integration belongs in the Godot project. Preserve existing asset IDs, save compatibility, skeleton conventions, and source assets.
- **Create new game assets from the shared material and texture library.** Start with `A:/Condran_Game_Assets/Condran_Material_Texture/Shared_Surface_Library/`. Read the local `STYLE-SPEC.md`, `slots.json` and `palette.json` before selecting a surface. If a family is missing, extend the library and use its registered slot for the deliverable.
- Export from the registered source maps. Keep a single shared Godot material per surface where appropriate. Albedo is sRGB. Normal and packed data are linear. The library mask stores metallic in R, ambient occlusion in G, tint weight in B and smoothness in A. Godot roughness is one minus smoothness. Preserve this mapping in exporters, renders and game shaders.
- Blender authoring runs headlessly with the full installed path and a script argument separator. Read a related existing script first. Acquire the applicable host lease before starting a shared Blender job. Use the GUI bridge only for live viewport work that needs it, and report any fallback.

```powershell
& "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" --background --python scripts/blender/<script>.py -- <args>
```

- Preserve raw content sources, including read-only `D:/Condran_Game_Assets/`. Use the owned library roots and output conventions in `docs/agents/pipelines.md`. For character retopology consult `docs/zombie-retopo-pipeline.md` and `docs/agents/retopo-findings.md`. For garment fitting, weight normalization and sidedness consult `docs/agents/garment-export-findings.md`. Check the authored animation sources before selecting a clip. Preserve licensed sources and the project-owned rig.

## 5. C# style and runtime performance

- Use `PascalCase` for public API and `_camelCase` for private fields. Use Godot `[Export]` where a resource, node or tuning parameter should appear in the inspector. Preserve existing public methods, resource UIDs, node paths, input actions, network fields and save schemas.
- Prefer `var` when the type is evident, target-typed `new()` with explicit declarations, and explicit types when they improve readability.
- In `_Process`, `_PhysicsProcess` and simulation ticks, cache node/resource lookups, reuse buffers and avoid per-frame allocation, LINQ, string creation and tree scans. Bound physics queries and bulk work. Prefer events or targeted updates.
- Remove unused private helpers, fields and collections when the relevant change makes them obsolete.

## 6. Exploration, delegation and repository guardrails

- Start code questions with `sigmap --query "<topic>"`, then read the relevant region in the actual working checkout. The index covers its configured source directories. Search the owning Godot subsystem directly with `rg` when a worktree or asset is outside the index. See `docs/agents/sigmap.md`.
- Keep exploration focused. Aim for three or four relevant opens before implementation. If a known topic has archived findings, consult `artifacts/_archive/INDEX.md` and only the matching lessons file.
- Delegate independent exploration, small edits and verification where possible. Keep architecture decisions and integration under one owner. Batch independent reads and searches. Avoid simultaneous writes to the same files or shared caches.
- Verify the active checkout and its existing changes before editing. Preserve other users’ work, assets, saves, history and source archives. Scope diffs to the feature. Exclude editor caches, builds, vendor dumps and bulk archives from commits unless explicitly requested.
- Use the owning world data pipeline and its registry when changing authored world input or stage order. Consult `docs/world-builder-pipeline.md` for the source pipeline. Godot consumes the resulting world data through its existing loader.

## 7. Running and verifying Godot

Launch player-facing Godot sessions in fullscreen. Run unattended checks headlessly and keep GPU capture windows off the user's desktop.

Prefer the Godot CLI and the project’s existing launchers. Use the following from the main checkout when validating the integrated game. For isolated feature work, set `$gameProject` to its actual Godot checkout. A graphical run and a headless run serve different verification needs.

```powershell
$gameProject = 'A:/Zombera/tools/godot-spike'
if (!(Test-Path "$gameProject/scripts/Ui/GodotBootFlowController.cs")) {
    $gameProject = 'A:/ZomberaTemp/wt-godot-playtest/tools/godot-spike'
}
$env:ZOMBERA_REPO_ROOT = 'A:/Zombera'
$godotCli = "$env:LOCALAPPDATA/Programs/Godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
dotnet build "$gameProject/ZomberaGodotSpike.csproj" -c Debug --verbosity minimal
& $godotCli --headless --path $gameProject -- --smoke-test
```

Use `--headless --import --path $gameProject` when imported resources need rebuilding. Check the exit code and output for resource, script and shader failures. For a visual change, run the feature in Godot with the active renderer, capture it and inspect it. For a gameplay change, exercise the player’s normal entry point. Before a performance claim, measure representative frame times in matching conditions.

Coordinate rendered captures through `tools/godot-spike/scripts/Acquire-GodotGpuLock.ps1`. The installed Windows renderer can be selected with `--rendering-driver d3d12`. See `tools/godot-spike/MARATHON_HANDOFF.md` for CLI capture examples and `MARATHON_SPLIT_HANDOFF.md` in the same directory for marathon ownership.

## 8. Review handoffs

Keep the final summary and review images together under `A:/ZomberaTemp/orch-lab/artifacts/<task>/`. Post the review through `orch chat post -Thread orch-lab -Image <paths> -Caption <summary>`. Keep each marathon’s state and evidence in its designated lane. For cursor artwork, consult `docs/cursor-art.md` for the original source sizes and authored hotspots, and verify the result using the Godot game window.
