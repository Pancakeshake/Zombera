#if UNITY_EDITOR
// UmaClothingStages.cs
// BuildSlot -> AlignBindPoses. The two stages that turn an imported mesh into a UMA slot.
//
// Traps encoded here, all found by running the round trip rather than by reading:
//
//  * CreateSlotData INSTANTIATES slotMesh.transform.parent, so it needs a live SCENE object. Handing it
//    a prefab asset produces a clone with no skeleton and a bone list that means nothing.
//  * keepAllBones MUST be false. True keeps every bone in the FBX bone array, including the unweighted
//    ancestors that give Unity's exporter a single armature root. Those are not in UMA's generated
//    skeleton, and UMASkeleton.HashesToTransforms does a DIRECT dictionary index - so dressing the
//    avatar throws KeyNotFoundException out of ApplyDataToUnityMesh.
//  * CreateSlotData leaves slot.tags NULL, and SlotData's constructor reads asset.tags.Length unguarded
//    (SlotData.cs:179). Every consumer goes through new SlotData(asset), so an un-tagged slot makes
//    UMAEditorUtilities.CreateRecipe throw a NullReferenceException with no stack in the job file.
//  * The generated avatar is POSED away from its bind (DNA rotates bones) while the mesh keeps T-pose
//    bindposes. Blender adopts whatever pose it is handed as the REST pose, so a garment exported from
//    a posed body imports distorted. AlignBindPosesStage makes the pair match by construction.
//  * The slot itself is built by UmaSlotBuilder at the bottom of this file, shared with the fitted-garment
//    branch so the parameter block, the material path and the tag repair exist once - the fitted copy
//    carried the same values with none of the reasoning above.

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.Editors;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    // ------------------------------------------------------------------ BuildSlot

    /// <summary>Builds the <c>SlotDataAsset</c> from the imported garment.</summary>
    public sealed class UmaBuildSlotStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.BuildSlot;

        public void Execute(UmaContentContext context)
        {
            context.Section("BuildSlot");

            var material = AssetDatabase.LoadAssetAtPath<UMAMaterial>(UmaSlotBuilder.DefaultMaterialPath);
            if (material == null)
            {
                context.Fail("UMAMaterial not found: " + UmaSlotBuilder.DefaultMaterialPath);
                return;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(context.ModelAssetPath);
            if (prefab == null)
            {
                context.Fail("model prefab not found: " + context.ModelAssetPath);
                return;
            }

            // CreateSlotData clones slotMesh.transform.parent, so the source must be a scene instance.
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.hideFlags = HideFlags.DontSave;

            try
            {
                var renderer = instance.GetComponentInChildren<SkinnedMeshRenderer>();
                if (renderer == null)
                {
                    context.Fail("no SkinnedMeshRenderer on the instantiated model.");
                    return;
                }

                var slotFolder = context.ItemFolder + "/" + UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName);
                UmaFolderUtility.EnsureFolder(slotFolder);

                var slot = UmaSlotBuilder.Create(renderer, material, slotFolder, context.ItemName);
                if (slot == null)
                {
                    context.Fail("CreateSlotData returned null (check the console for its own LogError).");
                    return;
                }

                // The clothing branch has always reported the tag repair; the fitted-garment branch does not.
                if (UmaSlotBuilder.RepairTagsAndPersist(slot))
                    context.Line("initialised slot.tags (CreateSlotData leaves it null -> SlotData ctor NRE)");

                context.Slot = slot;
                UmaSlotBuilder.LogSlot(slot, context);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }

    // ------------------------------------------------------------------ AlignBindPoses

    /// <summary>
    ///     Rewrites the slot's bindposes from the race's own values, matched by bone name hash.
    ///     <para>
    ///     This is the fix for the one issue the round trip could not solve by export settings alone.
    ///     Measured: fixing the unit-scale bug took the worst bindpose delta from 164.82 to 0.778, but
    ///     UMA's tolerance is 1e-4, so 19 of 19 bindposes still failed and UMA appended 8 duplicate bones.
    ///     <c>nameMissing=0</c> was the enabling fact - every garment bone already matched BY NAME - so
    ///     aligning the bindposes makes the (name hash, bindpose) pair match by construction.
    ///     </para>
    ///     <para>
    ///     It is also the semantically right model: a garment is bound to the RACE skeleton, not to
    ///     whatever bind the DCC happened to emit. Chasing exporter fidelity would make every future
    ///     garment re-earn the same 8 duplicate bones.
    ///     </para>
    /// </summary>
    public sealed class UmaAlignBindPosesStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.AlignBindPoses;

        public void Execute(UmaContentContext context)
        {
            context.Section("AlignBindPoses");

            var slot = context.Slot;
            if (slot == null || slot.meshData == null)
            {
                context.Fail("no slot from BuildSlot.");
                return;
            }

            var data = slot.meshData;
            if (data.boneNameHashes == null || data.bindPoses == null ||
                data.boneNameHashes.Length != data.bindPoses.Length)
            {
                context.Fail("slot boneNameHashes/bindPoses are missing or mismatched.");
                return;
            }

            if (!UmaRaceSkeleton.TryLoad(context.SourceRace, out var source, out var reason))
            {
                context.Fail("race skeleton unavailable: " + reason);
                return;
            }

            // Report which OTHER races this alignment will NOT satisfy. A garment fitted to one body cannot
            // be bound to another - measured, all 19 bones of a torso garment differ between HumanMale and
            // HumanFemale - so this is a fact to surface, not a warning to suppress.
            var otherRaces = new List<string>();
            for (var r = 0; r < UmaContentPipelineRegistry.PlayableRaces.Length; r++)
            {
                var race = UmaContentPipelineRegistry.PlayableRaces[r];
                if (race == context.SourceRace) continue;
                if (UmaRaceSkeleton.TryLoad(race, out _, out _)) otherRaces.Add(race);
            }

            var aligned = 0;
            var unknown = 0;
            var worstBefore = 0f;
            var worstAfter = 0f;
            var raceDisagreements = new Dictionary<string, int>();

            var poses = data.bindPoses;
            for (var i = 0; i < data.boneNameHashes.Length; i++)
            {
                var hash = data.boneNameHashes[i];
                if (!source.BindPosesByBoneHash.TryGetValue(hash, out var racePose))
                {
                    unknown++;
                    continue;
                }

                var before = UmaRaceSkeleton.MaxElementDelta(poses[i], racePose);
                if (before > worstBefore) worstBefore = before;

                poses[i] = racePose;
                aligned++;

                var after = UmaRaceSkeleton.MaxElementDelta(poses[i], racePose);
                if (after > worstAfter) worstAfter = after;

                for (var r = 0; r < otherRaces.Count; r++)
                {
                    var other = otherRaces[r];
                    if (!UmaRaceSkeleton.TryLoad(other, out var otherSkeleton, out _)) continue;
                    if (!otherSkeleton.BindPosesByBoneHash.TryGetValue(hash, out var otherPose)) continue;
                    if (UmaRaceSkeleton.MaxElementDelta(racePose, otherPose) <=
                        UmaRaceSkeleton.BindPoseTolerance)
                    {
                        continue;
                    }

                    raceDisagreements.TryGetValue(other, out var count);
                    raceDisagreements[other] = count + 1;
                }
            }

            data.bindPoses = poses;

            // ---- ALIGN THE SLOT'S OWN SKELETON DESCRIPTION AS WELL, and this is the field that actually broke
            // the shirt. Bindposes alone are NOT sufficient.
            //
            // UMA builds its runtime bones from `umaBones` - the serialised UMATransform[] of LOCAL rest
            // transforms - so a slot whose values came from a DCC's bind does not describe the skeleton its mesh
            // was skinned against. The bindposes can be perfect and the garment still tears, because the bones
            // end up in the wrong places.
            //
            // MEASURED, both slots compared against the race TPose: UMA's own stock MaleHoodie slot matches on
            // bone POSITION to 0.00000 m with 43 of 51 bones exact; the produced Shirt_White slot was out by up to
            // 1.04672 m with exactly 1 of 35 exact. It rendered as spikes at the shoulders with the torso bare,
            // while passing every other check - 21 bones all in the body vocabulary, weight indices 0..20 in
            // range, normalised weights, mesh at chest height, merged with no duplicate bones.
            //
            // It is the same argument this stage already makes one field over: a garment is bound to the RACE
            // skeleton, not to whatever bind the DCC happened to emit.
            var restAligned = 0;
            var restUnmatched = 0;
            var worstRestBefore = 0f;

            var bones = data.umaBones;
            if (bones != null)
            {
                for (var i = 0; i < bones.Length; i++)
                {
                    var bone = bones[i];
                    if (bone == null || string.IsNullOrEmpty(bone.name))
                        continue;

                    var boneHash = UMAUtils.StringToHash(bone.name);
                    if (!source.RestPoseByBoneHash.TryGetValue(boneHash, out var rest))
                    {
                        restUnmatched++;
                        continue;
                    }

                    var before = Vector3.Distance(bone.position, rest.Position);
                    if (before > worstRestBefore)
                        worstRestBefore = before;

                    bone.position = rest.Position;
                    bone.rotation = rest.Rotation;
                    bone.scale = rest.Scale;
                    restAligned++;
                }
            }

            context.Line("aligned to " + context.SourceRace + ": " + aligned + " bone(s), unknownBone=" + unknown);
            context.Line("skeleton rest pose aligned: " + restAligned + " bone(s), unmatched=" + restUnmatched +
                         ", worstPositionDeltaBefore=" + worstRestBefore.ToString("F6") + " m");

            context.Line("worstBindPoseDelta before=" + worstBefore.ToString("F6") +
                         " after=" + worstAfter.ToString("F6") + " (UMA tolerance 1e-4)");

            // `after` is measured against the pose just written, so it is 0 by construction. It is asserted
            // anyway: this stage exists to leave the delta below UMA's tolerance, and a non-zero value here
            // would mean the write did not take - which UMA turns into duplicate bones.
            if (worstAfter > UmaRaceSkeleton.BindPoseTolerance)
            {
                context.Fail("bindpose alignment left a worst element delta of " + worstAfter.ToString("F6") +
                             ", above UMA's " + UmaRaceSkeleton.BindPoseTolerance.ToString("F6") +
                             " tolerance; UMA will treat these bones as different and append duplicates.");
                return;
            }

            // A TOTAL rest-pose failure tears the garment between unrelated body parts WITHOUT adding a bone,
            // so UmaVerifyStage's duplicate-bone check cannot see it. Nothing downstream acts on it either,
            // which is why this is a failure rather than a sentence in the log.
            if (restAligned == 0)
            {
                context.Fail("the slot's umaBones could not be aligned (0 of " +
                             (bones == null ? 0 : bones.Length) + " bone(s) aligned, unmatched=" +
                             restUnmatched + "); the garment would bind to a skeleton the mesh was not " +
                             "skinned against.");
                return;
            }

            // Persist only once both guards have passed: a failed run must leave the slot asset exactly as
            // BuildSlot wrote it, not report failure after already saving the alignment.
            EditorUtility.SetDirty(slot);
            UmaScopedSave.Save(context, slot);

            foreach (var pair in raceDisagreements)
            {
                context.Line("NOT BOUND TO " + pair.Key + ": " + pair.Value +
                             " bone(s) differ from " + context.SourceRace +
                             ". The recipe must not claim it.");
            }

            if (unknown > 0)
            {
                context.Line("NOTE " + unknown + " bone(s) are not in the race skeleton; UMA will create them.");
            }
        }
    }

    // ------------------------------------------------------------------ shared slot builder

    /// <summary>
    ///     The one place a clothing or fitted-garment <c>SlotDataAsset</c> is created, repaired and persisted.
    ///     <para>
    ///     Both families hand UMA the same eighteen-field <see cref="SlotBuilderParameters" /> literal, the same
    ///     tinted material and the same null-tags repair. They used to carry a copy each, so a fix to one branch -
    ///     <c>keepAllBones</c>, <c>rootBone</c>, the material path - left the other silently wrong. The load-bearing
    ///     values, and the measurements behind them, are documented here once.
    ///     </para>
    /// </summary>
    internal static class UmaSlotBuilder
    {
        /// <summary>
        ///     The material a garment overlay rides on - OUR asset, not UMA's, so the pipeline still never writes
        ///     into <c>Assets/UMA</c>.
        ///     <para>
        ///     It differs from UMA's stock <c>UMA_Diffuse_Normal_Metallic</c> in exactly one field: the DIFFUSE
        ///     channel's <c>channelType</c> is <c>TintedTexture</c> rather than plain <c>Texture</c>. That is what
        ///     makes colour a tint instead of a texture. <c>TextureProcessPro</c> keys off the channel type, and the
        ///     shader here (<c>UMA/Diffuse_Normal_Metallic</c>) has <c>_Color</c> but no <c>_OverlayCount</c>, so it
        ///     takes the SIMPLE path and applies the colour with <c>material.color = fragment.baseColor</c>; a
        ///     compositor shader would get per-overlay <c>ColorTints</c> instead.
        ///     </para>
        ///     <para>
        ///     Setting a colour on a plain <c>Texture</c> channel is accepted and then SILENTLY IGNORED, which is why
        ///     this has to be the material the slot is built with rather than something applied afterwards.
        ///     </para>
        /// </summary>
        internal const string DefaultMaterialPath =
            "Assets/02_Shared/ScriptableObjects/UmaContentMaterials/UMA_Tinted_Diffuse_Normal_Metallic.asset";

        /// <summary>
        ///     Builds the slot from a renderer bound to a live scene skeleton. <paramref name="slotFolder" /> must
        ///     already exist.
        /// </summary>
        internal static SlotDataAsset Create(
            SkinnedMeshRenderer renderer, UMAMaterial material, string slotFolder, string itemName)
        {
            var parameters = new SlotBuilderParameters
            {
                slotMesh = renderer,
                seamsMesh = null,
                material = material,
                slotFolder = slotFolder,
                assetFolder = string.Empty,
                assetName = itemName,
                slotName = itemName,
                // See the file header - true breaks dressing with a KeyNotFoundException (it skips bone 0).
                keepAllBones = false,
                keepList = new List<string>(),
                // MUST BE "Global", not "Root". This becomes UMAMeshData.RootBoneName, the bone whose rest space
                // the mesh-local vertices are expressed in, and it has to name the same node UMA's own content
                // names. Measured: all 9 slots of the HumanMale base recipe (MaleTorso, MaleFeet, MaleHands,
                // MaleLegs, M-Head, MaleEyes, MaleInnerMouth, M_Eyebrow, FemaleEyelash) report RootBoneName=
                // 'Global', and NONE reports 'Root'. Both bones exist in the wrapper chain
                // Uma_HumanMale -> Root -> Global -> Position -> Hips, so naming the wrong one binds the garment
                // against a node whose rest transform is not the space the vertices are in.
                rootBone = "Global",
                calculateNormals = false,
                calculateTangents = true,
                binarySerialization = false,
                nameByMaterial = false,
                useRootFolder = true,
                udimAdjustment = false,
                rotationEnabled = false,
                rotation = Quaternion.identity
            };

            return UMASlotProcessingUtil.CreateSlotData(parameters);
        }

        /// <summary>
        ///     CreateSlotData never assigns <c>tags</c> or <c>Races</c>, so they stay null and the first
        ///     <c>new SlotData(asset)</c> throws; the whole recipe path goes through that constructor. Returns
        ///     whether it repaired anything, because the two callers have always reported that differently.
        /// </summary>
        internal static bool RepairTagsAndPersist(SlotDataAsset slot)
        {
            var changed = false;

            if (slot.tags == null)
            {
                slot.tags = new string[0];
                changed = true;
            }

            if (slot.Races == null)
            {
                slot.Races = new string[0];
                changed = true;
            }

            EditorUtility.SetDirty(slot);
            UmaScopedSave.Save(slot);
            AssetDatabase.Refresh();
            return changed;
        }

        /// <summary>The one <c>slot=… bones=… verts=…</c> line both branches print after a build.</summary>
        internal static void LogSlot(SlotDataAsset slot, UmaContentContext context)
        {
            var meshData = slot.meshData;
            context.Line("slot=" + AssetDatabase.GetAssetPath(slot) +
                         " bones=" + (meshData?.boneNameHashes?.Length ?? 0) +
                         " verts=" + (meshData?.vertexCount ?? 0));
        }
    }
}
#endif
