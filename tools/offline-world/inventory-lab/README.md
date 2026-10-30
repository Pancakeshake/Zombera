# Inventory lab (offline)

Unity-free test bed for `Zombera.Inventory`. Links the inventory core, the EditMode tests and Stealth's
shared core types **read-only** (never copies them). The console runner links the same core plus the
I1/I2 JSON data and writes `artifacts/inventory/i2/lab-report.md` + `distribution.csv`.

## Tests

```powershell
cd <worktree>
dotnet test tools/offline-world/inventory-lab/tests/InventoryCore.Tests.csproj -c Release
```

## Scenario runner

```powershell
dotnet run --project tools/offline-world/inventory-lab/InventoryLab.csproj -c Release -- --all --seeds 1,2,3,7,42
dotnet run --project tools/offline-world/inventory-lab/InventoryLab.csproj -c Release -- --scenario S2
```

S1 determinism, S2 stage distribution, S3 frozen generation, S4 search timing/noise, S5 theft marking,
S6 D4 lapse, S7 confiscation, S8 haul reservations, S9 save cycle, and S0 an expect-fail control. S9
generates 50 containers per seed, touches 20, saves, reloads into a fresh registry and checks that the
20 restore byte-identically while the 30 untouched regenerate identically. The runner exits 0 only when
S0 fails as designed and S1-S9 pass.

## Kind coverage

```powershell
dotnet run --project tools/offline-world/inventory-lab/InventoryLab.csproj -c Release -- --kind-coverage
```

Writes `artifacts/inventory/i4/kind-coverage.md`: per room folder, the prefabs matched by
`ContainerKindTable`, and the unmatched prefabs that still look like storage. The table itself is pure
and lives in `Assets/01_Game/00_Framework/Core/Props/ContainerKindTable.cs`.

The test project links `Core/Props` too and excludes only `Tests/EditMode/Inventory/Adapters/` and
`.../Editor/` (the Unity-only tests); both still compile in `Zombera.Tests.Inventory`.

## Data

`data/catalog.json` (71 plausible defs) is lab-only. The authored loot data is shared with Unity:
`Assets/01_Game/06_Inventory/Data/Resources/Inventory/container_kinds.json` (all 20 kinds + the
`None` fallback) and `.../loot_tables.json` (kind/room/archetype keys + stage modifiers). The lab and
`InventoryLootData` read the same files; the core performs no JSON parsing.

## Stealth-link dependency

`SkillProgressionCurve` (`Zombera.Characters`) and `IRandomSource` (`Zombera.Core`) are uncommitted
in the Stealth worktree. Both csprojs link these files read-only:

- `Skills\SkillProgressionCurve.cs`
- `Random\IRandomSource.cs`

`StealthCoreDir` defaults to
`A:\Zombera\.claude\worktrees\fervent-spence-879545\Assets\01_Game\00_Framework\Core\`.
Override with `-p:StealthCoreDir=<...>\Core\`. When Stealth lands on main, the links are deleted and
the real assembly reference replaces them.
