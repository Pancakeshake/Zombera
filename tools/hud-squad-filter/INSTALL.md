# HUD squad portrait filter — install and run

Everything here is staged. The four existing `.cs` files are **not** edited in place; they are
delivered as `git apply` patches generated against the current working tree. The shared Unity editor
is open, so nothing under `Assets/`, `AgentScripts/`, `Packages/` or `ProjectSettings/` has been
touched.

## What changes

| Staged file | Destination | Effect |
|---|---|---|
| `patches/SquadPortraitStrip.patch` | `Assets/01_Game/02_World/UI/HUD/SquadPortraitStrip.cs` | adds `private bool _rosterDirty` |
| `patches/SquadPortraitStrip.Tabs.patch` | `Assets/01_Game/02_World/UI/HUD/SquadPortraitStrip.Tabs.cs` | adds `BelongsOnSquadRoster(UnitRole)` |
| `patches/SquadPortraitStrip.Lifecycle.patch` | `Assets/01_Game/02_World/UI/HUD/SquadPortraitStrip.Lifecycle.cs` | filters by the predicate; subscribes to `Unit.RoleChanged`; refreshes once on the 0.1 s tick |
| `patches/Unit.patch` | `Assets/01_Game/03_Characters/Core/Unit.cs` | adds `public static event Action<Unit> RoleChanged`, raised only on a real role change |
| `Assets/Tests/Editor/WorldSessionLoad/HudPortraitStripSquadFilterTests.cs` | same path | **new file**; copy it in. Do **not** hand-write a `.meta` — Unity creates it on import. |

No `.asmdef` change is needed. `Unit` / `UnitRole` are in `Zombera.Gameplay` and
`SquadPortraitStrip` is in `Zombera.World`; `Zombera.Tests.WorldSessionLoad.asmdef` already
references both.

## Commands, in order

Bare commands, one per line, run from `A:\Zombera`. The test flags are the ones recorded in
`docs/unity-cli-setup.md` §6: `--project-path` stays before `--`; `--mode editor` and
`--filter HudPortraitStrip` are the package's flags after it. `--filter` is a case-insensitive
partial name match, so it selects the new `HudPortraitStripSquadFilterTests` fixture.

```
git apply --check tools/hud-squad-filter/patches/SquadPortraitStrip.patch
git apply tools/hud-squad-filter/patches/SquadPortraitStrip.patch
git apply --check tools/hud-squad-filter/patches/SquadPortraitStrip.Tabs.patch
git apply tools/hud-squad-filter/patches/SquadPortraitStrip.Tabs.patch
git apply --check tools/hud-squad-filter/patches/SquadPortraitStrip.Lifecycle.patch
git apply tools/hud-squad-filter/patches/SquadPortraitStrip.Lifecycle.patch
git apply --check tools/hud-squad-filter/patches/Unit.patch
git apply tools/hud-squad-filter/patches/Unit.patch
Copy-Item tools/hud-squad-filter/Assets/Tests/Editor/WorldSessionLoad/HudPortraitStripSquadFilterTests.cs Assets/Tests/Editor/WorldSessionLoad/HudPortraitStripSquadFilterTests.cs -Force
unity recompile --project-path A:/Zombera
unity command run_script --file AgentScripts/hud-preview/HudTestDirt.cs --entry HudTestDirt.Before --project-path A:/Zombera
unity command run_tests --project-path A:/Zombera -- --mode editor --filter HudPortraitStrip
unity command run_script --file AgentScripts/hud-preview/HudTestDirt.cs --entry HudTestDirt.After --project-path A:/Zombera
unity command run_script --file AgentScripts/queue/EditorState.cs --entry EditorState.Run --project-path A:/Zombera
```

## Notes

- **Patch order does not matter for `git apply`** — each patch touches a different file. Copy the new
  test before the recompile so the fixture is imported in the same pass.
- **`HudTestDirt.Before` / `HudTestDirt.After`** bracket the test run so the open scene is left clean
  without saving it (`~1.7 GB` world scene — never save it to satisfy the Test Runner).
- **`run_tests` filter:** `HudPortraitStrip` matches both the new fixture and
  `HudPortraitStripDefaultsTests`; that is intentional, the pair covers the roster filter and the
  strip's prefab defaults.

## Offline compile (already run)

The staged sources were compiled with the same Roslyn `csc` approach as
`tools/icon-sheet/live/_build/tests.rsp`, against copies of `Library/ScriptAssemblies` in
`_build/refs/ScriptAssemblies` (the originals were never referenced directly), plus the Unity
managed DLLs and the `com.unity.ext.nunit` `nunit.framework.dll`. Two passes were needed because a
source type cannot also be imported from its own assembly:

- `_build/check/unit.rsp` — the real `Unit.cs` as a leaf, with signature-only stubs for its
  `Zombera.Gameplay` dependencies. **0 errors.**
- `_build/check/world.rsp` — all `SquadPortraitStrip` partials, the three internal helper types from
  the same folder, and the new test against the copied assemblies, using a copy of
  `Zombera.Gameplay.dll` whose `Unit` has the new `RoleChanged` event added by
  `_build/tools/PatchUnitEvent.cs` so the new member resolves before Unity compiles it. **0 errors.**

`patch-checks.txt` records the `git apply --check` result for every patch (`exit=0`).
