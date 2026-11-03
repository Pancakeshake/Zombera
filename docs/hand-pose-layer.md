# Hand-pose layers

Two finger-only override layers, `HandPose L` and `HandPose R`, sit on top of the base
Humanoid controllers. Each layer uses an `AvatarMask` that enables only that hand's
`LeftFingers` / `RightFingers` Humanoid flag, has `Override` blending, weight `1`, no IK pass,
and eight states named after `HandPoseId` (`Relaxed` … `Point`). `HandPoseDriver` cross-fades
the states and moves each layer's weight; `HandPoseLayerBootstrap` on `HandPose R` adds the
driver only for a `Unit` with a weapon or a mount.

Builder: `AgentScripts/HandPose/AddHandPoseLayers.cs` (`Run` writes, `Report` is the dry run).
It edits and saves only the three controllers below; it does not save any other asset.

| Controller | Layers | Default | Bootstrap |
|---|---|---|---|
| `Assets/02_Shared/Animations/Players/Player_Default.controller` | L + R | `Relaxed` | `HandPose R` |
| `Assets/02_Shared/Animations/Civilians/Civilian_Locomotion.controller` | L + R | `Relaxed` | none |
| `Assets/02_Shared/Animations/Civilians/Traffic_Rider.controller` | L + R | `Grip` | none |

Zombie controllers get no layers: the zombie chat's decision keeps their authored hand poses.

## Pose table

All eight poses exist as both hands in one clip; each layer's mask selects one side.
Pack clip names come from each FBX's `.fbx.meta` `clipAnimations` (`__preview__` is never used).

| Pose | Clip used | Clip name | Source |
|---|---|---|---|
| `Relaxed` | `Assets/02_Shared/Animations/Poses/Hands/HandPose_Relaxed.anim` | `HandPose_Relaxed` | generated |
| `Fist` | `Assets/Kevin Iglesias/Human Animations/Animations/Masked Poses/Human@HandsClosed01.fbx` | `Human@HandsClosed01` | Kevin pack |
| `Grip` | `Assets/Kevin Iglesias/Human Animations/Animations/Masked Poses/Human@ObjectGripHands01.fbx` | `Human@ObjectGripHands01` | Kevin pack |
| `TriggerGrip` (right) | `Assets/Kevin Iglesias/Human Animations/Animations/Masked Poses/HumanM@WeaponHold_Rifle01.fbx` | `HumanM@WeaponHold_Rifle01` | Kevin pack |
| `SupportGrip` (left) | same `HumanM@WeaponHold_Rifle01.fbx` (left index curls 62.6°, right 44.4°) | `HumanM@WeaponHold_Rifle01` | Kevin pack |
| `Reins` | `Assets/02_Shared/Animations/Poses/Hands/HandPose_Reins.anim` | `HandPose_Reins` | generated |
| `Open` | `Assets/02_Shared/Animations/Poses/Hands/HandPose_Open.anim` | `HandPose_Open` | generated |
| `Point` | `Assets/02_Shared/Animations/Poses/Hands/HandPose_Point.anim` | `HandPose_Point` | generated |

`SupportGrip` is the rifle handguard pose. A pistol is held one-handed, so its free left hand uses
`Relaxed` (and `Grip` only while reloading); a catalog entry with a support grip is still owned by
`WeaponSystem`'s grasp at weight 1.

The builder reports `[AddHandPoseLayers] CLIP <pose> path='…' clip='…' humanMotion=… source=…`
for every pose. If a pack clip is absent it uses the generated `HandPose_<Name>.anim` for that
pose and prints `FALLBACK <pose> <path>`.

## Rule order

`HandPoseRules.Resolve` returns the pose and layer weight for each hand. The first matching rule wins:

1. `Dead` → `None` on both hands (weight 0).
2. Drawn `HeldKind.Bow` → `None` on both hands.
3. Explicit hand override (the `PushOverride` stack) → the pushed pose and weight.
4. Drawn held item: pistol → left `Relaxed` as the free off hand (or `Grip` while reloading),
   right `TriggerGrip`; rifle → left `SupportGrip` (or `Grip` while reloading), right
   `TriggerGrip`; melee 1H/tool → right `Grip`, left free; melee 2H → both `Grip`.
5. The hand's base clip animates fingers → `Relaxed` at weight 0 (yield to the clip).
6. Riding and nothing drawn → `Reins`.
7. `FistStance` → `Fist`.
8. Heavy carry → `Open`.
9. Otherwise → `Relaxed`.

## Overrides

`HandPoseDriver.PushOverride(object owner, HandPoseId left, HandPoseId right, float weight = 1f)`
pushes an entry that wins until popped or superseded; the newest owner wins, `None` leaves that
hand on the normal rules, weight is clamped to 0–1, and a ninth push drops the oldest entry.
`PopOverride(object owner)` removes the newest entry owned by `owner`. `CurrentLeft`,
`CurrentRight`, `CurrentLeftWeight` and `CurrentRightWeight` expose the resolved result.

Agreed callers:

- **Squad melee** — `Grabbed` and `Shove` push the left hand to `Open`.
- **Riding** — uses the normal `Reins` rule, only while nothing is drawn; no override caller.
- **Weapons** — `WeaponSystem.ApplyGraspPose` still owns firearm fingers until it is retired;
  do not add a competing firearm override before then.

## Finger-range audit headline

Measured over 1,332 Kevin Iglesias FBX sub-clips: 984 (73.9%) move at least one finger bone by
more than 2°; 348 are static (323 motion clips plus all 25 masked poses). Median finger range is
27.0° against a median body range of 94.9°. Static hands are systematic: 1H attacks and shield
block hold a 69.4° grip, run/sprint/jump hold a 92.2° fist, and the 25 masked poses are 0–10
frame static hand shapes (0° finger range). That is why the four grip/fist states use masked
poses rather than a base clip's frozen fingers.

## **Needs local Kevin Iglesias import**

The pack `Assets/Kevin Iglesias/Human Animations` is **untracked and not in the patch**. A clean
checkout without that local import still compiles, but the four `Fist` / `Grip` / `TriggerGrip` /
`SupportGrip` controller states reference FBX clips that Unity cannot resolve, so the controllers
show **missing motions** for those four states. Re-run `AddHandPoseLayers.Report` / `.Run`: the
builder prints `FALLBACK <pose> <path>` for each unresolved pack clip and rewrites the states to
our generated `HandPose_<Name>.anim` clips, which stay in the patch as the fallback. Import the
pack locally to get the pack clips back.
