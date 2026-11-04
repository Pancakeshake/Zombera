# Roof trial slot

The slot is three runnable files plus this note; all four sit outside `Assets/`:

- `RoofTrialSlot.cs` — `Check`, `DryRun`, `DirtyBefore`, `Generate`, `Cleanup`, `DirtyAfter`.
- `RoofTrialRender.cs` — `Render`, as its own `--file`/`--entry`. It never references `RoofTrialSlot.cs`.
- `RoofTrialGates.ps1` — Windows PowerShell 5.1 file gates.

Each `.cs` compiles on its own, because `run_script` takes one `--file`. `unity command run_script` compiles it
in memory as its own assembly, so every private generator member (`CreateRegenerationSettings`,
`ResolveOutputFolder`, `s_SuppressPostGenerateFreshness`) and the internal `GeneratorSettingsValidator` are
reached by reflection. Every entry point stands alone; nothing carries between calls except files on disk.

**A booking quotes the `DryRun` line.** `dryrun.txt` records the resolved output folder, the validator verdict,
the patch state and `generateCalled=false`, so it proves the slot is wired up without generating a house.

Artifacts: `A:\Zombera\artifacts\building-gen-lab\roof-slot\`.

## Order

```powershell
# 1. gates Before (exit 3 if Assets/ZZ_RoofTrialScratch already exists)
powershell -File "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialGates.ps1" -Phase Before

# 2. apply the roof patch to A:\Zombera
git -C A:\Zombera apply "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\patches\roof-combined-live.patch"

# 3. recompile
unity recompile --project-path A:\Zombera

# 4. patch check, read-only
unity command run_script --project-path A:\Zombera --file "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialSlot.cs" --entry RoofTrialSlot.Check

# 5. dry run: settings, output folder, validator and freshness, no Generate call
unity command run_script --project-path A:\Zombera --file "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialSlot.cs" --entry RoofTrialSlot.DryRun

# 6. dirty census before
unity command run_script --project-path A:\Zombera --file "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialSlot.cs" --entry RoofTrialSlot.DirtyBefore

# 7. generate the eight throwaway houses into Assets/ZZ_RoofTrialScratch
unity command run_script --project-path A:\Zombera --file "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialSlot.cs" --entry RoofTrialSlot.Generate

# 8. measure + render (must run before Cleanup; it reads the prefabs)
unity command run_script --project-path A:\Zombera --file "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialRender.cs" --entry RoofTrialRender.Render

# 9. delete the scratch folder
unity command run_script --project-path A:\Zombera --file "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialSlot.cs" --entry RoofTrialSlot.Cleanup

# 10. dirty census after
unity command run_script --project-path A:\Zombera --file "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialSlot.cs" --entry RoofTrialSlot.DirtyAfter

# 11. gates After (exit 0 pass / 1 fail)
powershell -File "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\slot\RoofTrialGates.ps1" -Phase After

# 12. keep the patch applied (nothing to do), or revert it; the patch ships RoofPitch.cs.meta
#     (guid 205f60d1793e475989438082ab4a2ecd), so `git apply -R` removes the .meta too
git -C A:\Zombera apply -R "A:\Zombera\.claude\worktrees\building-gen-lab-230d43\tools\offline-world\building-gen-lab\patches\roof-combined-live.patch"
unity recompile --project-path A:\Zombera
```

Step 6 stops on `STOP=yes` (unknown foreign dirt or a dirty scene); step 11 stops on any `STOP known-foreign-written`.

## What each step writes

| Step | Writes |
|---|---|
| 1 Before | `gates\prefabs-before.txt`, `proxies-before.txt`, `ledgers-before.txt` + `gates\ledger-backup\`, `victims-before.txt` + `gates\victim-backup\`, `known-foreign-before.txt`, `git-before.txt` |
| 4 Check | `check.txt` — `patch=applied\|absent`, `scratchExists=`, the 8 roof configs and 2 templates |
| 5 DryRun | `dryrun.txt` — one line: `freshness suppressed=… restored=… resolvedOutput=… validator=… patch=… generateCalled=false` |
| 6 DirtyBefore | `dirty-before.txt` (one path per line, plus a `#scenes …` line), `dirtybefore.txt` (counts, `knownForeign=` names, `unknownForeign=` paths, `scenesDirty=`, `STOP=`) |
| 7 Generate | `houses.txt` (`label\|path\|config\|w\|d\|floors`), `generate.txt` (`freshness suppressed=true …` + any `VIOLATION` / `FAILED validator:`) |
| 8 Render | `render.txt` (rise / roof child count / names), `renders\<label>_a45.png`, `renders\<label>_a225.png` |
| 9 Cleanup | `cleanup.txt` — `cleanup=PASS` only when folder, directory and `.meta` are all gone |
| 10 DirtyAfter | `dirty-after.txt`, `dirtyafter.txt` (`new=`, `underScratch=`, `knownForeign=`, `unknownForeign=`, `scenesDirty=`, `sceneDirtNew=`, `STOP=`) |
| 11 After | check the three known-foreign files first (never restored); `gates\prefabs-after.txt`, `gates\proxies-after.txt`, `gates\git-after.txt`; restores changed ledgers/victims, deletes new ledgers, prints `GATES PASS` or `GATES FAIL <reasons>` |

Prefab and proxy differences are **reported only** — the gates never restore those trees. `Render` creates the
prefab with `preview.InstantiatePrefabInScene`, so it never touches the open scene. Compile-check either `.cs`
without running it with `--dry_run true` in place of `--entry`.
