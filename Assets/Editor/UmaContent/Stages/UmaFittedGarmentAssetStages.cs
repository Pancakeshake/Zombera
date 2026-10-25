#if UNITY_EDITOR
// UmaFittedGarmentAssetStages.cs
// The back half of the fitted-garment family: give the fitted mesh the body's weights, then build the SlotDataAsset
// that makes it wearable.
//
// WHY THE SLOT IS BUILT THROUGH UMA'S OWN CreateSlotData AND NOT BY HAND. A SlotDataAsset is not just vertices and
// triangles: it carries boneNameHashes, bindPoses, and a sorted umaBones array whose root must be named "Global"
// exactly or UMAMeshData.UpdateBones NREs during dressing. Every one of those is derived by UMA from a live
// SkinnedMeshRenderer and the transform hierarchy it is parented into. Hand-building them was the alternative, and it
// is a losing one: this project has already spent a session on a slot whose umaBones were rewritten and provably
// ignored, and on a bind-pose mismatch that silently added 8 duplicate bones. So the fitted mesh is bound to a live
// bare avatar of the race and handed to the same utility the Clothing pipeline uses.
//
// WHAT IS ACTUALLY NEW HERE, AND WHY. A Clothing garment arrives already rigged, so BuildSlot just wraps it. A fitted
// garment arrives with NO weights at all - the decimator drops them by design - so the weights have to be sampled from
// the body after fitting and written into a mesh before a slot can exist. That is the entire difference between the
// two branches, and it is why the weights stage sits before the slot stage.
using System;
using System.Collections.Generic;
using UMA;
using UMA.CharacterSystem;
using UMA.Editors;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    /// <summary>Samples the garment's skin weights from the body it was just fitted to.</summary>
    public sealed class UmaTransferWeightsStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.TransferWeights;

        public void Execute(UmaContentContext context)
        {
            context.Section("TransferWeights");

            var mesh = context.WorkMesh;
            if (mesh == null)
            {
                context.Fail("no working mesh - FitToBody must run first.");
                return;
            }

            if (!UmaBodyReference.TryLoad(context.SourceRace, out var body, out var bodyReason))
            {
                context.Fail("could not load the " + context.SourceRace + " body: " + bodyReason);
                return;
            }

            // Resolved exactly as UmaFitToBodyStage.Execute resolves it: measurement override, then the run's own
            // value, then the per-slot default. The limit below describes the shell the fit produced, so it has to be
            // derived from the clearance that fit actually used - reading only context.ClearanceMetres misses the
            // override and judges one shell by another shell's limit.
            var clearance = !float.IsNaN(UmaFitToBodyStage.ClearanceOverrideMetres)
                ? UmaFitToBodyStage.ClearanceOverrideMetres
                : float.IsNaN(context.ClearanceMetres)
                    ? UmaFitToBodyStage.DefaultClearance(context.Category)
                    : context.ClearanceMetres;

            // Three clearances is the point at which "nearest body surface" stops describing the surface the garment
            // covers. A transfer in which NO vertex is within it is refused rather than weighted from the wrong place.
            var limit = clearance * 3f;
            var query = UmaBodySurfaceQuery.Build(body);

            if (!UmaWeightTransfer.TryTransfer(
                    mesh.vertices, mesh.triangles, body, query, limit, out var set, out var report, out var reason))
            {
                context.Fail("weight transfer failed: " + reason);
                return;
            }

            context.Weights = set;

            var lines = report.Split('\n');
            for (var i = 0; i < lines.Length; i++) context.Line(lines[i].TrimEnd());
        }
    }

    /// <summary>Builds the <c>SlotDataAsset</c> for a fitted, weighted mesh.</summary>
    public sealed class UmaBuildFittedSlotStage : IUmaContentStage
    {
        public UmaContentStageId Id => UmaContentStageId.BuildFittedSlot;

        public void Execute(UmaContentContext context)
        {
            context.Section("BuildFittedSlot");

            var mesh = context.WorkMesh;
            var weights = context.Weights;

            if (mesh == null || weights == null || weights.VertexCount == 0)
            {
                context.Fail("no fitted mesh or no weights - FitToBody and TransferWeights must run first.");
                return;
            }

            if (mesh.vertexCount != weights.VertexCount)
            {
                context.Fail("fitted mesh has " + mesh.vertexCount + " vert(s) but the weights describe " +
                             weights.VertexCount + " - they do not belong to the same mesh.");
                return;
            }

            var material = AssetDatabase.LoadAssetAtPath<UMAMaterial>(UmaSlotBuilder.DefaultMaterialPath);
            if (material == null)
            {
                context.Fail("UMAMaterial not found: " + UmaSlotBuilder.DefaultMaterialPath);
                return;
            }

            if (!UmaRaceSkeleton.TryLoad(context.SourceRace, out var skeleton, out var skeletonReason))
            {
                context.Fail("could not read the " + context.SourceRace + " skeleton: " + skeletonReason);
                return;
            }

            if (!UmaRaceBonePose.TryLoad(context.SourceRace, out var pose, out var poseReason))
            {
                context.Fail("could not read the " + context.SourceRace + " bone names: " + poseReason);
                return;
            }

            var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
                as UMAGeneratorBuiltin;
            if (generator == null)
            {
                context.Fail("no UMAGeneratorBuiltin in the open scene; a slot must be bound to a live skeleton.");
                return;
            }

            var tempRoot = new GameObject("~UmaFittedSlot") { hideFlags = HideFlags.DontSave };

            try
            {
                if (!TryBuildSlot(context, tempRoot, mesh, weights, material, skeleton, pose, generator, out var slot))
                    return;

                context.Slot = slot;
            }
            finally
            {
                Object.DestroyImmediate(tempRoot);
            }
        }

        private static bool TryBuildSlot(
            UmaContentContext context,
            GameObject tempRoot,
            Mesh fittedMesh,
            UmaWeightSet weights,
            UMAMaterial material,
            UmaRaceSkeleton skeleton,
            UmaRaceBonePose pose,
            UMAGeneratorBuiltin generator,
            out SlotDataAsset slot)
        {
            slot = null;

            var avatarObject = UmaDressedAvatar.Build(
                tempRoot.transform, "FittedSlot", context.SourceRace, null, generator);
            if (avatarObject == null)
            {
                context.Fail("could not build a bare " + context.SourceRace + " avatar to bind the slot to.");
                return false;
            }

            // NOTHING BELOW MAY BE FLAGGED DontSave. CreateSlotData saves this hierarchy with SaveAsPrefabAsset and
            // then reads the result back, and PrefabUtility SILENTLY DROPS DontSave children while reporting the save
            // as successful - measured: the prefab came back with no children and the only symptom was
            // "Final Mesh Renderer is null on temp object".
            //
            // THE SKELETON IS CLONED, AND THAT IS NOT OPTIONAL EITHER. CreateSlotData reads bind poses and bone
            // names off the SAVED PREFAB, so a renderer whose bones point at live scene transforms serialises those
            // references as null and UpdateMeshData throws NullReferenceException - measured, that was the next
            // failure after the DontSave one. Cloning the avatar's transform tree gives the slot its own skeleton,
            // which is what an imported garment prefab has and what this code path expects.
            var cloneRoot = new GameObject("FittedSlotRoot");
            cloneRoot.transform.SetParent(tempRoot.transform, false);

            var cloned = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            CloneHierarchy(avatarObject.transform, cloneRoot.transform, cloned);

            if (!cloned.TryGetValue("Global", out var rootBone))
            {
                context.Fail("the cloned skeleton has no 'Global' transform; UMA needs it as UMAMeshData.RootBoneName.");
                return false;
            }

            if (!TryBindBones(context, weights, pose, skeleton, cloned, out var bones, out var bindPoses))
                return false;

            var bound = BuildBoundMesh(fittedMesh, weights, bindPoses);
            if (bound == null)
            {
                context.Fail("could not build a mesh with skin weights (vertex count mismatch).");
                return false;
            }

            try
            {
                var holder = new GameObject("FittedSlotMesh");
                holder.transform.SetParent(cloneRoot.transform, false);
                var renderer = holder.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = bound;
                renderer.bones = bones;
                renderer.rootBone = rootBone;

                var slotFolder = context.ItemFolder + "/" +
                                 UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName);
                UmaFolderUtility.EnsureFolder(slotFolder);

                slot = UmaSlotBuilder.Create(renderer, material, slotFolder, context.ItemName);
                if (slot == null)
                {
                    context.Fail("CreateSlotData returned null (check the console for its own LogError).");
                    return false;
                }

                // The fitted-garment branch has never reported the tag repair, unlike the clothing branch.
                UmaSlotBuilder.RepairTagsAndPersist(slot);

                UmaSlotBuilder.LogSlot(slot, context);
                return true;
            }
            finally
            {
                // Destroying tempRoot in Execute destroys the renderer and its GameObject, NEVER the Mesh in its
                // sharedMesh: a Mesh is not a child object, so the copy BuildBoundMesh made - and its vertex, bone
                // weight and bindpose arrays - otherwise survives every fitted build. CreateSlotData has already
                // copied the data into the slot by the time this runs, on both the success and the failure path.
                Object.DestroyImmediate(bound);
            }
        }

        /// <summary>
        ///     Deep-copies a transform tree, keeping local TRS so every clone lands exactly where the original was. The
        ///     renderer's bones must point INTO the saved hierarchy, so the copy is the point: it is the difference
        ///     between a slot that binds to the race and one whose bones serialise as nulls.
        /// </summary>
        private static void CloneHierarchy(
            Transform source, Transform parent, Dictionary<string, Transform> byName)
        {
            var clone = new GameObject(source.name).transform;
            clone.SetParent(parent, false);
            clone.localPosition = source.localPosition;
            clone.localRotation = source.localRotation;
            clone.localScale = source.localScale;

            if (!byName.ContainsKey(clone.name)) byName[clone.name] = clone;

            for (var i = 0; i < source.childCount; i++)
                CloneHierarchy(source.GetChild(i), clone, byName);
        }

        /// <summary>
        ///     Resolves each weighted bone HASH to a live transform on the avatar, in the same order the weights index
        ///     them. A bone with no transform is a hard failure: dropping it would silently reduce the garment's
        ///     weights on that limb, which is exactly the class of bug this pipeline exists to prevent.
        /// </summary>
        private static bool TryBindBones(
            UmaContentContext context,
            UmaWeightSet weights,
            UmaRaceBonePose pose,
            UmaRaceSkeleton skeleton,
            Dictionary<string, Transform> transforms,
            out Transform[] bones,
            out Matrix4x4[] bindPoses)
        {
            bones = new Transform[weights.BoneHashes.Length];
            bindPoses = new Matrix4x4[weights.BoneHashes.Length];
            var missing = 0;
            var missingBindPose = 0;

            for (var i = 0; i < weights.BoneHashes.Length; i++)
            {
                var hash = weights.BoneHashes[i];

                if (!pose.TryGetName(hash, out var name) || !transforms.TryGetValue(name, out var transform))
                {
                    missing++;
                    continue;
                }

                bones[i] = transform;

                // NO IDENTITY FALLBACK HERE. An identity bind pose treats the vertices as already bone-local, so that
                // limb is transformed by the bone's full bind offset while every weight still sums to 1.000 - the
                // garment shards, and nothing downstream can see it because Verify compares the bind poses that were
                // just written. A weighted bone with no race bind pose is a skeleton the mesh was not skinned against.
                if (!skeleton.BindPosesByBoneHash.TryGetValue(hash, out var bindPose))
                {
                    missingBindPose++;
                    continue;
                }

                bindPoses[i] = bindPose;
            }

            if (missing > 0)
            {
                context.Fail(missing + " of " + weights.BoneHashes.Length +
                             " weighted bone(s) could not be resolved to a transform on the built avatar, so the " +
                             "garment would lose weight on those limbs.");
                return false;
            }

            if (missingBindPose > 0)
            {
                context.Fail(missingBindPose + " of " + weights.BoneHashes.Length + " weighted bone(s) have no bind " +
                             "pose in the " + skeleton.RaceName + " base recipe; substituting an identity bind pose " +
                             "would transform those limbs by the bone's full bind offset.");
                return false;
            }

            return true;
        }

        /// <summary>
        ///     Copies the fitted mesh and writes the transferred weights and bindposes into the copy. The vertices go
        ///     in VERBATIM, and that is deliberate rather than an omission.
        ///     <para>
        ///     The fit runs entirely in the race's Z-up slot space: <see cref="UmaBodyReference" /> serves the base
        ///     body in exactly the space a UMA slot stores (RootBoneName = "Global", the rest space of that node), and
        ///     a slot's vertices are read back out of the renderer verbatim. The cloned Global's
        ///     worldToLocalMatrix carries the Z-up-to-Y-up rotation that node applies at runtime, so converting these
        ///     vertices through it would apply that rotation to coordinates already in the space UMA expects - a 90
        ///     degree lay-down. Nothing here converts.
        ///     </para>
        /// </summary>
        private static Mesh BuildBoundMesh(
            Mesh source, UmaWeightSet weights, Matrix4x4[] bindPoses)
        {
            if (source.vertexCount != weights.VertexCount) return null;

            var mesh = Object.Instantiate(source);
            mesh.name = source.name + "_bound";
            mesh.bindposes = bindPoses;

            var perVertex = new NativeArray<byte>(weights.BonesPerVertex, Allocator.Temp);
            var influences = new NativeArray<BoneWeight1>(weights.Weights, Allocator.Temp);

            try
            {
                mesh.SetBoneWeights(perVertex, influences);
            }
            finally
            {
                perVertex.Dispose();
                influences.Dispose();
            }

            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
#endif
