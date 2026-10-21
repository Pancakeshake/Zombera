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

            var clearance = float.IsNaN(context.ClearanceMetres)
                ? UmaFitToBodyStage.DefaultClearance(context.Category)
                : context.ClearanceMetres;

            // Three clearances is the point at which "nearest body surface" stops describing the surface the garment
            // covers. Vertices beyond it are reported rather than silently weighted from the wrong place.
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
        /// <summary>
        ///     The same tinted material the Clothing branch uses: the DIFFUSE channel is TintedTexture, which is what
        ///     makes colour a tint rather than a texture. Sharing it keeps a Meshy garment colour-variantable with the
        ///     store-bought ones instead of giving it a second, differently-behaving material.
        /// </summary>
        private const string DefaultMaterialPath =
            "Assets/02_Shared/ScriptableObjects/UmaContentMaterials/UMA_Tinted_Diffuse_Normal_Metallic.asset";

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

            var material = AssetDatabase.LoadAssetAtPath<UMAMaterial>(DefaultMaterialPath);
            if (material == null)
            {
                context.Fail("UMAMaterial not found: " + DefaultMaterialPath);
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

            var bound = BuildBoundMesh(fittedMesh, weights, bindPoses, null);
            if (bound == null)
            {
                context.Fail("could not build a mesh with skin weights (vertex count mismatch).");
                return false;
            }

            var holder = new GameObject("FittedSlotMesh");
            holder.transform.SetParent(cloneRoot.transform, false);
            var renderer = holder.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = bound;
            renderer.bones = bones;
            renderer.rootBone = rootBone;

            var slotFolder = context.ItemFolder + "/" +
                             UmaContentPipelineRegistry.UmaSubfolderName(context.ItemName);
            UmaFolderUtility.EnsureFolder(slotFolder);

            var parameters = new SlotBuilderParameters
            {
                slotMesh = renderer,
                seamsMesh = null,
                material = material,
                slotFolder = slotFolder,
                assetFolder = string.Empty,
                assetName = context.ItemName,
                slotName = context.ItemName,
                keepAllBones = false,
                keepList = new List<string>(),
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

            slot = UMASlotProcessingUtil.CreateSlotData(parameters);
            if (slot == null)
            {
                context.Fail("CreateSlotData returned null (check the console for its own LogError).");
                return false;
            }

            // CreateSlotData leaves tags null, and the first `new SlotData(asset)` throws on that.
            if (slot.tags == null) slot.tags = Array.Empty<string>();
            if (slot.Races == null) slot.Races = Array.Empty<string>();

            EditorUtility.SetDirty(slot);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            context.Line("slot=" + AssetDatabase.GetAssetPath(slot) + " bones=" +
                         (slot.meshData?.boneNameHashes?.Length ?? 0) + " verts=" +
                         (slot.meshData?.vertexCount ?? 0));
            return true;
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

            for (var i = 0; i < weights.BoneHashes.Length; i++)
            {
                var hash = weights.BoneHashes[i];

                if (!pose.TryGetName(hash, out var name) || !transforms.TryGetValue(name, out var transform))
                {
                    missing++;
                    continue;
                }

                bones[i] = transform;
                bindPoses[i] = skeleton.BindPosesByBoneHash.TryGetValue(hash, out var bindPose)
                    ? bindPose
                    : Matrix4x4.identity;
            }

            if (missing == 0) return true;

            context.Fail(missing + " of " + weights.BoneHashes.Length +
                         " weighted bone(s) could not be resolved to a transform on the built avatar, so the " +
                         "garment would lose weight on those limbs.");
            return false;
        }

        /// <summary>Copies the fitted mesh and writes the transferred weights and bindposes into the copy.</summary>
        /// <summary>
        ///     Copies the fitted mesh into the space slot data lives in: THE ROOT BONE S LOCAL SPACE.
        ///     <para>
        ///     THIS WAS THE BUG THAT MADE THE SHIRT RENDER INSIDE THE BODY. Measured: the fitted vertices are correct
        ///     in world space (worst distance to the fitted asset 0.00000 m), yet the SKINNED result was displaced by
        ///     up to 2.55 m with the garment s height landing on Y instead of Z - a 90 degree rotation. UMA stores slot
        ///     vertices relative to UMAMeshData.RootBoneName, and a UMA avatar s root carries the Z-up-to-Y-up
        ///     rotation, so handing it world-space vertices bakes that rotation in twice.
        ///     </para>
        /// </summary>
        private static Mesh BuildBoundMesh(
            Mesh source, UmaWeightSet weights, Matrix4x4[] bindPoses, Transform rootBone)
        {
            if (source.vertexCount != weights.VertexCount) return null;

            var mesh = Object.Instantiate(source);
            mesh.name = source.name + "_bound";
            mesh.bindposes = bindPoses;

            if (rootBone != null)
            {
                var toRootLocal = rootBone.worldToLocalMatrix;
                var vertices = mesh.vertices;
                for (var i = 0; i < vertices.Length; i++) vertices[i] = toRootLocal.MultiplyPoint3x4(vertices[i]);
                mesh.vertices = vertices;

                var normals = mesh.normals;
                for (var i = 0; i < normals.Length; i++) normals[i] = toRootLocal.MultiplyVector(normals[i]);
                mesh.normals = normals;
            }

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
