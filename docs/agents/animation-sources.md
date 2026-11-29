# Animation Sources

> **Update 2026-11-29 (UMA 2 Decommissioned):** UMA 2 has been replaced by Zombera's owned `ModularCharacterRig` (`Base_Male.prefab` / `Base_Female.prefab` Humanoid Avatars using the same 154 bone names). Both `ExtractedClips/` and Humanoid-imported `UAL1`/`UAL2` clips retarget directly via Mecanim onto `ModularCharacterRig`, and weapon hand grasps use owned `HandGraspPoseAsset` assets in `WeaponGripCatalog` (zero `UMABonePose`). Historical notes below retain "UMA" terminology only as context.

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

### Animation Sources — Read This Before Choosing A Clip

There are two animation sets in this project and they are **not** interchangeable. Choosing the wrong one wastes hours, so check here first.

| Source | Clips | Rig | Plays on UMA? | Finger curves per clip |
|---|---|---|---|---|
| **`Animation Packs/UAL1.fbx`, `UAL2.fbx`** | 254 + 270 | **Humanoid** (was Generic), UE4 Mannequin | **Expected — verify in Unity before relying on it** | **400** measured under the old Generic import |
| **`Animation Packs/ExtractedClips/`** | 625 | **Humanoid muscle curves** | **YES, directly** | **40** (Humanoid muscles) |

**UAL1.fbx / UAL2.fbx** — the licensed library, and the better source of *motion* (it has a full sword moveset: `Sword_Attack`, `Sword_Combo`, `Sword_Block`, `Sword_Heavy_A/B`, `Sword_Enter`, `Sword_Exit`, `Sword_Idle`). Measured, both are imported with **`animationType = Generic`**, so their clips bind as UE4 FK bone paths — `type=Transform path='Armature/root' prop='m_LocalRotation.x'`, bones named `root`/`pelvis`/`spine_01`/`clavicle_l`/`upperarm_r`. **Those paths do not resolve on a UMA rig**, whose bones are `Hips`/`Spine`/`RightArm`/`RightHand`. To use them the importer must become Humanoid (which generates an Avatar and lets Unity retarget), or the clips must be retargeted explicitly.

**Update 2026-10-28:** both `.fbx.meta` files now read `animationType: 3` (Humanoid), so the importer change above has been made. The Generic description is the history of why it was needed. Before building on a UAL clip, confirm it plays on a UMA avatar in a Unity slot. The finger-curve counts were measured under the old Generic import, and a Humanoid import carries finger motion as muscles instead.

**`ExtractedClips/`** — 625 clips, kept as **reference only**. These bind as `type=Animator path='' prop='RootT.x' / 'LeftFootQ.w'` — Mecanim Humanoid muscle curves — which is exactly why they play on UMA today with no conversion.

**Both sets animate the fingers fully.** All 254 UAL1 clips and all 270 UAL2 clips carry **400 finger curves each** (the five digits of both hands, `localPosition` xyz + `localRotation` xyzw + `localScale` xyz per bone), and all 625 ExtractedClips carry 40 Humanoid finger muscles each. So a sword grip is already animated in the source data — nothing needs an IK or pose layer to close the hand.

**Rule of thumb:** if a clip must work on the UMA soldier today, take it from `ExtractedClips`. If it must look like a weapon swing, it lives in UAL — and getting it onto UMA is the task, not an afterthought.

**How to count curves correctly, because getting this wrong produced a confident false negative.** A Generic clip names its bone in **`binding.path`**; a Humanoid clip names its muscle in **`binding.propertyName`**. Searching only `propertyName` for `index_`/`thumb_` reports **zero finger animation across all 524 UAL clips**, which is the opposite of the truth:

```csharp
// WRONG - misses every Generic clip
if (b.propertyName.Contains("index_")) ...

// RIGHT - check both fields
var hit = b.path.IndexOf("index_", ...) >= 0 || b.propertyName.IndexOf("index_", ...) >= 0;
```

When a measurement says a paid, fully rigged animation library has no hand animation, suspect the measurement before believing it.

---
