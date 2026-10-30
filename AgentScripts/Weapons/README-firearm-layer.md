# Firearm animator layer (Weapons P2)

`Assets/02_Shared/Animations/` is gitignored, so the layer P2 needs is NOT in the commit. Without it the
guns fire but the arms keep the idle pose. Re-create it on any checkout:

```bash
unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/Weapons/AddFirearmLayer.cs --entry AddFirearmLayer.DryRun
unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/Weapons/AddFirearmLayer.cs --entry AddFirearmLayer.Run
unity command run_script --project-path A:/Zombera --file A:/Zombera/AgentScripts/Weapons/AddFirearmLayer.cs --entry AddFirearmLayer.Verify
```

Results are logged to the console, not returned: expect `[AddFirearmLayer] VERIFY PASS`. Run is idempotent and
writes only `Players/Player_Default.controller` and `Players/UpperBodyFirearm.mask` (SaveAssetIfDirty, no SaveAssets).

Layer: override, named `Firearm`, appended last, mask `UpperBodyFirearm`. Params: `FirearmHoldStyle` (Int),
`FirearmAiming` (Bool), `FirearmFire` and `FirearmReload` (Trigger). States: Empty, PistolHold, PistolAim, RifleHold,
RifleAim, Reload. Pose states are frozen at frame 0 (speed 0).

Landed 2026-10-30 at 25b627937. Expected sha256 on that base:
- `Player_Default.controller` fc35e6c4519bf2a99ffab733356c1cfc3ac1bdf514f22a65ec51cd419ea9aa1e (before: 72d424aa12ea647f1276a85158a3ec5e770a5f37b15c14f3d976fe2e54634f48)
- `UpperBodyFirearm.mask` f792f999d4875534b16f744931b42273ae0e1748a6029e95d964bb5ab87d6fe1
- `UpperBodyFirearm.mask.meta` 1f8519e0141c028019539dcb9bffcd7a98764b2d263f1018d9aa080aad3f901a

Copies: `A:/Zombera/.claude/worktrees/peaceful-raman-1460ce/artifacts/weapons/p2/backup/landed/`.
