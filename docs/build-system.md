# Base building — module sizes and placement standards

Moved out of `.github/copilot-instructions.md` on 2026-10-10, **and corrected**. That file described a
"BuildSystem" whose numbers do not match the code:

| Copilot doc claimed | Actually measured | Source |
|---|---|---|
| Base wall `2m x 2.5m x 0.2m` | height is **3 m**, not 2.5 m | `ModularSingleLevelHouseGeneratorTool.cs:34` — `const float WallHeight = 3f` |
| Snap to a `2m` grid | **3 m** grid | `Construction/BuildManager.cs:19` — `[SerializeField] [Min(0.1f)] float gridSize = 3f` |
| Starter pieces `Wall_Full_01`, `Wall_Window_01`, `Wall_Door_01`, `Wall_Damaged_01` | **none of these four exist anywhere in the repo** | full-tree search, 2026-10-10 |

Also measured: `ModularSingleLevelHouseGeneratorTool.cs:26` — `const float CellSize = 3f`, with
`WallInset = 0.049f` (line 37). **Wall *thickness* was not measured** — do not quote a thickness from this
doc; read the prefab or the mesh.

If you are changing module sizes, re-derive them from the code rather than from this table, and update
the table with the file and line you read.

## What actually exists

`Assets/01_Game/07_Building/` — 26 scripts, ~2.4k lines, in four groups:

| Folder | Contents |
|---|---|
| `Construction/` | `BuildManager`, `ConstructionJob`, `Blueprint`, `StructureHealth`, `BaseStorage`, `BuildingLODController`, `RuntimePlacedStructureFixer.*`, `WorkerAI` |
| `Placement/` | `BuildPiece`, `BuildPlacementController` (+`.Hud`, `.RadialMenu`, `.Skins`), `BuildGhostPreview`, `BuildPrefabSpriteLibrary` |
| `Props/` | `DoorController`, `DoorHealth`, `DoorInteractor`, `DoorBlocker`, `ThirdPartyDoorBridge` |
| `Management/` | `BaseManager`, `BuildingSaveRegistry` |
| `Crafting/` | `CraftingStation` |

Runtime ownership is `ConstructionJob` (see the Ownership table in `AGENTS.md` §3).

## Standards that survive (verified against the code above)

- **`BuildPiece` carries wall metadata and type**; **`StructureHealth`** owns destructible behaviour.
  Keep wall scripts small and single-responsibility (`AGENTS.md` §2).
- **Ghost placement preview before instantiation** — `BuildGhostPreview`; green = valid, red = blocked.
- **Rotation snaps to 90°** — `BuildManager.rotationSnapDegrees = 90f`, with
  `BuildGhostPreview.manualRotationStep = 90f` and `fallbackRotationStep = 90f` (Q / R to rotate).
- **Reuse one wall mesh and drive variation through material skins** rather than authoring a new mesh per
  variant; `BuildPlacementController.Skins` + `BuildPrefabSpriteLibrary` are the existing hooks.
- **Bottom-centre pivot for modular walls**, with a root object and a child visual where needed, and
  consistent collider bounds across variants. *(Carried over from the old doc — not re-verified; check a
  prefab before relying on it.)*

## Build interaction flow

The flow the old doc described is still the intended one: toggle build mode → choose piece → preview the
snapped placement → left click to place → right click or Escape to cancel.
