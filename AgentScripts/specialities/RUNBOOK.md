# Combat specialities — play-probe runbook (one Unity slot)

One slot, one operator, no parallel Unity commands. `--project-path A:\Zombera` is explicit everywhere.
Power cuts here have zeroed files written shortly before a hash, so flush before every hash:
`Write-VolumeCache A; Write-VolumeCache C`.

0. **Prerequisite — Skills store.** `feat/skills-stat-store` must already be landed on live. If it is
   not, stop: this slot does not ship the Skills store.

1. **Gate checks.** `unity status --project-path A:\Zombera` and `unity list --project-path A:\Zombera`
   show a responsive editor with no armed job. The open scene is `Boot` (Single) and play mode is off.
   Find the save folder:
   `unity command eval "return UnityEngine.Application.persistentDataPath;" --project-path A:\Zombera`,
   then use `<that path>\Saves`.

2. **Back up and hash.**
   ```powershell
   $backup = 'A:\Zombera\artifacts\controller-backup'
   New-Item -ItemType Directory -Force -Path $backup | Out-Null
   Copy-Item 'A:\Zombera\Assets\02_Shared\Animations\Players\Player_Default.controller*' $backup
   Copy-Item '<persistentDataPath>\Saves' '<somewhere outside Assets>' -Recurse
   Write-VolumeCache A; Write-VolumeCache C
   Get-FileHash 'A:\Zombera\Assets\02_Shared\Animations\Players\Player_Default.controller' -Algorithm SHA256
   Get-ChildItem '<persistentDataPath>\Saves' -File | Get-FileHash -Algorithm SHA256
   ```
   Record every hash, plus the current scene files this slot opens.

3. **Apply the specialities diff.** `<ABSOLUTE diff path>` is the specialities diff supplied at booking.
   ```powershell
   Write-VolumeCache A; Write-VolumeCache C
   Get-FileHash '<ABSOLUTE diff path>' -Algorithm SHA256      # record the sha
   git -C A:/Zombera apply --check '<ABSOLUTE diff path>'
   git -C A:/Zombera apply '<ABSOLUTE diff path>'
   ```

4. **Recompile.** `unity recompile --project-path A:\Zombera` — one compile, wait for it to finish.

5. **Add the SwingSpeed parameter.**
   ```powershell
   unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/melee/AddSwingSpeedParam.cs --entry AddSwingSpeedParam.DryRun
   unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/melee/AddSwingSpeedParam.cs --entry AddSwingSpeedParam.Run
   unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/melee/AddSwingSpeedParam.cs --entry AddSwingSpeedParam.Verify
   ```
   Expect `VERIFY PASS`; if it fails, stop and roll back step 11. The firearm layer is not needed for
   this probe (it does not save or render a grip), so `AddFirearmLayer` is not run.

6. **EditMode tests.**
   ```powershell
   unity command eval "Zombera.Editor.SceneDirtiness.ClearForTests(\"specialities tests\"); return 0;" --project-path A:\Zombera
   unity test A:\Zombera --mode EditMode --filter Skills
   unity test A:\Zombera --mode EditMode --filter Population
   unity command eval "Zombera.Editor.SceneDirtiness.ClearForTests(\"specialities tests\"); return 0;" --project-path A:\Zombera
   ```
   Exit code 8 means tests ran and failed; any other non-zero means no verdict — do not retry an 8.
   If `unity test` misbehaves, fall back to `unity command run_tests`.

7. **Arm play.**
   ```powershell
   unity command run_script --project-path A:/Zombera --file A:\Zombera\.claude\worktrees\peaceful-wozniak-bb3d15\artifacts\combat-specialities\slot\deploy\SpecialityPlayProbe.cs --entry SpecialityPlayProbe.Arm
   ```
   Wait for `A:\Zombera\artifacts\playtest\<runId>\ready.txt` to appear. The output path is
   `A:\Zombera\.claude\worktrees\peaceful-wozniak-bb3d15\artifacts\combat-specialities\slot\`
   (override with `SPECIALITY_PROBE_OUT` in the editor process if needed).

8. **Probe.** Once `ready.txt` exists:
   ```powershell
   unity command run_script --project-path A:/Zombera --file A:\Zombera\.claude\worktrees\peaceful-wozniak-bb3d15\artifacts\combat-specialities\slot\deploy\SpecialityPlayProbe.cs --entry SpecialityPlayProbe.Start
   ```
   Wait for the log line from `Collect`, then:
   ```powershell
   unity command run_script --project-path A:/Zombera --file A:\Zombera\.claude\worktrees\peaceful-wozniak-bb3d15\artifacts\combat-specialities\slot\deploy\SpecialityPlayProbe.cs --entry SpecialityPlayProbe.Collect
   ```
   `Collect` returns `overall=PASS|FAIL`, each case, the exception count, and `statsRestored=`. The JSON
   report is `artifacts\combat-specialities\slot\speciality-probe.json`.

9. **Restore.**
   ```powershell
   unity command run_script --project-path A:/Zombera --file A:\Zombera\.claude\worktrees\peaceful-wozniak-bb3d15\artifacts\combat-specialities\slot\deploy\SpecialityPlayProbe.cs --entry SpecialityPlayProbe.Stop
   ```
   `Start` restores at the end of its coroutine; `Stop` is the safety net and calls
   `PlayTestHarness.Abort()`. Confirm the report says `statsRestored=true`, `weaponRestored=true`,
   `ammoRestored=true`, `outbreakRestored=true`. `spawnedZombies` is the total spawned across the run;
   `spawnedByWave` / `spawnedByFallback` split it by route.

10. **Verify.**
    ```powershell
    Write-VolumeCache A; Write-VolumeCache C
    Get-FileHash 'A:\Zombera\Assets\02_Shared\Animations\Players\Player_Default.controller' -Algorithm SHA256
    Get-ChildItem '<persistentDataPath>\Saves' -File | Get-FileHash -Algorithm SHA256
    git -C A:\Zombera status --short -- Assets/00_Scenes Assets/02_Shared/Animations
    ```
    The controller hash must equal step 2's **after** patch hash (the patch is intended); the Saves hashes
    and the scene files must be unchanged. No `.unity`, `.prefab`, `.asset` or `.controller` may be
    written by the probe.

11. **Rollback.** Apply the diff in reverse first, then restore the controller, then recompile:
    ```powershell
    git -C A:/Zombera apply -R '<ABSOLUTE diff path>'
    # restore Player_Default.controller and its .meta from the step-2 backup
    unity recompile --project-path A:\Zombera
    ```
    Do NOT restore Saves unless their hash changed.
