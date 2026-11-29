using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Rebinds a garment's <see cref="SkinnedMeshRenderer"/> bone array onto a target rig by exact bone name.
    ///     Runs synchronously in &lt;0.1 ms with zero bindpose duplication and zero UMA library lookup.
    /// </summary>
    public static class ModularBoneBinder
    {
        public static void BuildBoneMap(Transform skeletonRoot, Dictionary<string, Transform> target)
        {
            if (target == null) return;
            target.Clear();
            if (skeletonRoot == null) return;

            CollectRecursive(skeletonRoot, target);
        }

        /// <summary>
        ///     Copies mesh/materials from <paramref name="sourceSmr"/> onto <paramref name="targetSmr"/> and maps
        ///     every bone reference onto <paramref name="boneMap"/> by bone name.
        /// </summary>
        public static bool BindGarment(
            SkinnedMeshRenderer sourceSmr,
            SkinnedMeshRenderer targetSmr,
            Transform rigRootBone,
            IReadOnlyDictionary<string, Transform> boneMap,
            out int missingBoneCount)
        {
            missingBoneCount = 0;
            if (sourceSmr == null || targetSmr == null || boneMap == null) return false;

            var sourceBones = sourceSmr.bones;
            if (sourceBones == null || sourceBones.Length == 0)
            {
                targetSmr.sharedMesh = sourceSmr.sharedMesh;
                targetSmr.sharedMaterials = sourceSmr.sharedMaterials;
                targetSmr.rootBone = rigRootBone;
                return sourceSmr.sharedMesh != null;
            }

            var resolved = new Transform[sourceBones.Length];
            for (var i = 0; i < sourceBones.Length; i++)
            {
                var srcBone = sourceBones[i];
                if (srcBone != null && boneMap.TryGetValue(srcBone.name, out var matched))
                {
                    resolved[i] = matched;
                    continue;
                }

                missingBoneCount++;
                resolved[i] = rigRootBone;
            }

            var targetRoot = ResolveRootBone(sourceSmr.rootBone, rigRootBone, boneMap);
            targetSmr.sharedMesh = sourceSmr.sharedMesh;
            targetSmr.sharedMaterials = sourceSmr.sharedMaterials;
            targetSmr.bones = resolved;
            targetSmr.rootBone = targetRoot;

            // Uninstantiated FBX assets often report zero-volume localBounds; never copy an empty box
            // or URP frustum culling will hide the garment completely.
            var meshBounds = sourceSmr.sharedMesh != null ? sourceSmr.sharedMesh.bounds : default;
            if (sourceSmr.localBounds.size.sqrMagnitude > 1e-4f)
                targetSmr.localBounds = sourceSmr.localBounds;
            else if (meshBounds.size.sqrMagnitude > 1e-4f)
                targetSmr.localBounds = meshBounds;
            else
                targetSmr.localBounds = new Bounds(new Vector3(0f, 1.0f, 0f), new Vector3(1.8f, 2.2f, 1.8f));

            targetSmr.updateWhenOffscreen = true;
            return true;
        }

        private static Transform ResolveRootBone(
            Transform sourceRoot,
            Transform fallbackRoot,
            IReadOnlyDictionary<string, Transform> boneMap)
        {
            if (sourceRoot != null && boneMap.TryGetValue(sourceRoot.name, out var matched))
                return matched;
            return fallbackRoot;
        }

        private static void CollectRecursive(Transform current, Dictionary<string, Transform> target)
        {
            if (!target.ContainsKey(current.name))
                target.Add(current.name, current);

            var count = current.childCount;
            for (var i = 0; i < count; i++)
                CollectRecursive(current.GetChild(i), target);
        }
    }
}
