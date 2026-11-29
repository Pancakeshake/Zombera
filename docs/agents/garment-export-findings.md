# Garment Export Findings

> **Update 2026-11-29 (Modular Character System Active — UMA Retired):** Garments, hair, and beards now export via `scripts/blender/BatchConvertClothingToModular.py` (or `ExportModularGarment.py`) → `Assets/02_Shared/Models/ModularCharacters/Garments/` + `catalog_manifest.json` → `ModularGarmentManifestImporter` → `Assets/Resources/ModularCharacterCatalog.asset`. Key Modular Rig rules added on top of the historical findings below:
> - **Solve `0°`/`180°` yaw directly from skinned vertex groups vs `ref_body`** (`solve_mesh_yaw_from_weights`), NOT from embedded FBX armatures (64/66 shipped Clothing FBXs had meshes facing `+Y` opposite their `-Y` embedded armature, and all 39 Female FBXs had `Hips_Female` at `X=+1.784 m` while the mesh vertices were already centered at `X=0`).
> - **`BodyHideZone` lives per-vertex in `UV3` (`TEXCOORD2`)** and sever zones in `UV2` (`TEXCOORD1`), evaluated in `Zombera/ModularCharacter` shader via `MaterialPropertyBlock`. Open-front jackets (`Brown_Leather_Jacket`, `Denim_Jacket`, `Plaid_Jacket`) hide `Back | UpperArms | Forearms` (leaving `Chest` visible).

Moved verbatim from `AGENTS.md` (token trim proposal, 2026-11-08). Nothing below was reworded.

### Exporting a garment from Blender to UMA — read this first

`scripts/blender/ExportShirtShellToBody.py` → `master-shirt-export/<Stem>.fbx` →
`AgentScripts/RebuildShirtShellItem.cs` (copies into the inbox, preserving `.meta`/GUID, then
`UmaContentPipelineRunner.QueueClothing`) → 11 stages → `AgentScripts/ShowShirtsInScene.cs` to see it.

**Nine findings cost a full export/rebuild/render cycle each, and most of them produced a clean, plausible
render while being wrong.** Do not "just re-export" past them.

1. **A bare yaw is not a frame change.** The exporter applied a 180° yaw *without the translation that goes
   with it*. Right rotation, missing offset: the garment fitted at the front and buried its whole back
   panel. Solve the transform and apply it, or don't rotate at all — never rotate by eye.

2. **A reflection scores as well as a rotation.** `diag(1,-1,1)` reached the same 4.8 mm residual as
   `diag(-1,-1,1)` because a body is near left/right symmetric — but its determinant is −1, so it mirrors
   the mesh and inverts every triangle's winding. The render was inside-out (holes in the chest, two flaps
   beside the head) **while every fit number read perfect**. Constrain to det +1.

3. **Decide orientation from an ASYMMETRIC landmark, never a global distance.** A permutation sweep
   minimising median nearest-neighbour distance preferred the *flipped* mapping (0.0075 m against 0.0224 m)
   and shipped the garment backwards for an entire session. Chest protrusion is also unreliable — the back
   and shoulders protrude further. Feet are reliable, and `AgentScripts/facing_probe.py` measures them:

   ```
   master body : toes -y  ->  faces -y
   slot body   : toes +y  ->  faces +y     => diag(-1,-1,1), a proper 180° rotation
   ```

   Any orientation claim needs a landmark that can actually see the difference being tested.

4. **The blend's `UMA_Human_Male` IS UMA's body — 7.5 mm median surface distance.** It is a different
   *mesh* (3,328 verts against 6,218 across 7 slots), so do not conclude "the garment was fitted to a
   stand-in" from a bad Unity render. Measure body-to-body before blaming the source.

5. **The exporter reads the RAW mesh, so the master must be at rest.** `bake_mesh_to_world` uses
   `mesh_obj.data.vertices`, ignoring the `ARMATURE` modifier. Measured: one posed bone (`LeftArm`,
   0.574 m at the armature's 0.01 scale = 5.7 mm world) moved 391 of 4,794 vertices, and the export
   carried the rest shape while Blender displayed the posed one. Run `AgentScripts/shirt_pose_probe.py`
   and require `moved>1mm=0` before exporting. **Do not "fix" this by applying the modifier stack and
   re-adding an `ARMATURE` modifier** — that shipped a visibly wrong export (the FBX writer appears to
   evaluate the re-added modifier) and was reverted. Clear the pose in the master instead.

6. **Clearance cannot damage weights, but weights can still be the problem.** Clearance displaces vertices
   along the body normal and cannot touch weights, which are per-vertex indices. A garment authored on the body
   takes `--clearance 0`. A real-pose Unity test on 2026-10-31 measured weights changing the stretch (Plaid worst
   edge 351x frozen, 13x with new weights), so measure in a pose rather than ruling them out.
   Only things that change vertex count or index (dynotopo, remesh, decimate, subdivide) destroy weights.

7. **The frame is PER RACE — solve it for each one, never copy it across.** The female rig is parked ~1.8 m
   away in X and needs its own solve (`--armature Hips_Female --body UMA_Human_Female --align-body
   uma-body-female.json`); it lands at 6.1 mm residual against the male's 4.8 mm. Keep the control:
   `--no-frame-rotation` scores 26.5 mm on the same female body and leaves a 211 mm worst point, so the
   smaller number is the answer — believe the residual, not the fact that the male happened to use 180°.
   `AgentScripts/ExportUmaBodyJson.cs` (`RunAll`) dumps BOTH bodies to JSON; the female body slots live in
   `HumanFemale/Slots`, not `Slots/Body`.

8. **A garment that is ONE object in the blend must be ONE item in the pipeline.** The pack and its harness
   were joined in the master (`Backpack_M` = 2,562 verts, straps included) and the two boots likewise
   (`Camo_boots_M` = 517). Exporting the straps as their own item as well draws the same harness twice, and
   two recipes cannot occupy one wardrobe slot anyway. `--mesh` still accepts a comma list for an asset that
   genuinely IS split — exporting only the named object is silent about the rest, which is how half a
   backpack shipped once.

9. **"The weights are broken" is the first theory and it was WRONG — measure the sums before acting on it.**
   The straps rendered as torn shards, which is exactly what weights not summing to 1 produce: a skinned
   vertex is `Σ wᵢ·boneᵢ`, and UMA's `Global`/`Root` wrapper bones sit at the armature origin, which for a
   UMA avatar is **the feet** — so under-weighted vertices collapse toward the ankles, and the item's own
   icon framed on them. `weighted_verts == vertex_count` cannot see this. `scripts/blender/ProbeGarmentWeights.py`
   measures it, and **all 14 garments came back at exactly 1.000**. The "tear" was thin straps against a flat
   generated albedo. Fix the texture before rebuilding the skinning.

10. **NEVER capture a UMA preview at the world origin in Clothes Fitting.** `UMA_GLIB`, `InventoryIconRenderRig`
    and every forgotten `~JawProbe_*` / `~DnaProbe_*` avatar from a previous probe all stand at (0,0,0), so an
    avatar built at the origin is buried in a stack and a capture framed on "the Head bone" photographs
    whichever body is nearest along the view ray. This cost hours: four dressed females with **identical** slot
    lists and jaw values rendered "closed" at the origin and "open" at x=42, which reads as geometry depending
    on position — an impossibility that sent the investigation into the race assets, the T-poses, the DNA
    plugins and the bone poses. The closed-mouth face in those images was the **male** avatar in the stack.
    Place throwaway builds far apart (x = 60, 64, 68, 72) and delete `~*` roots first.

11. **The female mouth is open because the JAW is 10.28° past its own T-pose, and the head is skinned to it.**
    Measured: `Mandible` local rotation is euler Y **310.65** on a built female and **300.37** on a male, and
    300.37 is what *every* race T-pose stores. The head slot looks unskinned to the jaw — it binds no
    `Mandible` — but it **does bind `MandibleAdjust`**, a child of it, so the lower lip and chin rotate down and
    the mouth hangs open. Nothing else explains it: DNA values, skeleton modifiers, the bone-pose starting
    weight and the slots' own bind rotations are all **identical** between the races (verified one by one).
    Fix: pre-close the jaw in `Female_Unified_TPose_Mecanim_Tight` (store 290.09 so the build lands on 300.37),
    via `UmaTPose.DeSerialize` → edit `boneInfo` → `Serialize()`. The built female then reports
    `Mandible = 300.371` and renders shut. Male unaffected (separate asset).

12. **A bone changed after generation does not exist.** `generator.GenerateSingleUMA(umaData, false)` does NOT
    rebuild a baked mesh from a posted bone: setting `Mandible.localRotation` and regenerating produced a
    **byte-identical** render twice, with the log confirming the bone had moved. For the same reason, swapping
    a slot in `umaData.umaRecipe.slotDataList` (in place *or* by assigning a new array) is ignored — five
    different head assets, 3,033 / 785 / 3,126 / 422 vertices, all produced the same **6,429**-vertex result.
    Correct the input the build reads, or do not expect a change.

13. **`Collider.ClosestPoint` returns the INPUT POINT for a point inside the collider.** A returned distance of
    `0.0 mm` therefore means "inside", not "on the surface" and certainly not "outside". Reading it backwards
    inverted a containment result and briefly pointed the whole investigation at the wrong mesh.

**Measure against the body that wears it, and keep a control.** `AgentScripts/MeasureSlotFit.cs` reports
signed distance from a garment slot to UMA's own base-recipe body slots, in slot space, and measures UMA's
shipped `MaleHoodie` with the same code as a control — **9.1% inside** is what a garment that works looks
like. It prints both yaw states side by side so an orientation question can be asked without changing the
asset. Then confirm in Unity: `AgentScripts/RebuildShirtShellItem.cs` logs `worn verts − bare verts`, which
must equal the garment's imported vertex count exactly.

**Two content behaviours that are per item, not per slot:**

- **`HideTags = ["Torso"]` is opt-in by name** (`UmaContentPipelineRegistry.ItemsHidingTorso`). A **loose,
  coarse** garment needs it — the body breaks through between its vertices and the render shows skin
  patches across the chest. A **tight** garment must not have it — hiding `MaleTorso` also removes a
  fragment carrying arm geometry, which is left floating beside the hand. Occupying `Chest` cannot tell
  the two apart, which is why the wardrobe slot is not consulted.
- **Painted textures DO reach Unity — they have to be staged in `<ItemFolder>/Model/`, not just the inbox.**
  `BuildOverlay` *generates* the albedo only when `ImportSourceTextures` finds no source maps, and that
  method reads the folder of `context.MeshSourcePath` — which is **null for a rigged clothing build**, so it
  falls back to `<ItemFolder>/Model/`. Measured: with the 2048² authored maps sitting in the inbox only,
  every one of ten items built with `[0] _BaseMap <- generated '<Item>_Albedo_Mask'` and rendered flat pale
  fabric, while the report's texture block printed nothing but the flat-smoothness note. Stage the maps into
  **both** the inbox and `Model/` and the same block reads `albedo <- <Item>_basecolor_2048.png` and
  `_BaseMap (TintedTexture) <- authored 'Base_Map'`. `_roughness` is still deliberately overridden by the
  flat 0.10 smoothness. The `<Item>_Metallic` channel is a 4x4 generated flat, so a garment renders matte
  cloth by design. A texture that is *painted into the blend's material* rather than present as an image
  the exporter can write will still be lost — check `images` in the inventory before assuming it shipped.
