# Swing speed parameter

`Assets/02_Shared/Animations/Players/Player_Default.controller` is gitignored, so the `SwingSpeed` float and
the attack-state bindings are not in the commit. This script is how the controller is rebuilt.

Back up the controller first (copy the controller and its `.meta` out of `Assets/`):

```powershell
$backup = 'A:\Zombera\artifacts\controller-backup'
New-Item -ItemType Directory -Force -Path $backup | Out-Null
Copy-Item 'A:\Zombera\Assets\02_Shared\Animations\Players\Player_Default.controller*' $backup
```

Run from the Unity CLI:

```bash
unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/melee/AddSwingSpeedParam.cs --entry AddSwingSpeedParam.DryRun
unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/melee/AddSwingSpeedParam.cs --entry AddSwingSpeedParam.Run
unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/melee/AddSwingSpeedParam.cs --entry AddSwingSpeedParam.Verify
```

`Run` is idempotent and saves only that controller with `AssetDatabase.SaveAssetIfDirty` (no `SaveAssets`).
It adds Float `SwingSpeed` default 1 and sets `speedParameter = "SwingSpeed"` and
`speedParameterActive = true` on every catalog `Attack_*` state, leaving each state's `speed` alone. It
aborts, changing nothing, if a catalog attack state is missing; `Attack_Sword_HeavyD` is required.
`Verify` is read-only and prints each state's `speed`, `speedParameterActive` and `speedParameter`; expect
`VERIFY PASS`.
