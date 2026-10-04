#if UNITY_EDITOR
// UmaRaceSkeleton.cs
// Reads what a playable race's BASE RECIPE says about its skeleton and its body slots.
//
// WHY THIS EXISTS. Two stages need facts that only the race owns:
//
//  * AlignBindPosesStage needs the race's bindpose for each bone NAME HASH. UMA decides whether a
//    garment bone IS a body bone by comparing (name hash, bindpose) as a PAIR, at a 1e-4 tolerance
//    (SkinnedMeshCombiner.CompareSkinningMatrices). Measured on a real round trip: the garment's bone
//    names all matched (nameMissing=0) while 19 of 19 bindposes did not, so UMA appended DUPLICATE
//    bones - and a duplicated bone is one no animation drives.
//
//  * BuildRecipeStage needs the base recipe's SlotDataAsset slot NAMES, because that is exactly what a
//    wardrobe recipe's `Hides` list is checked against - it is how the recipe editor builds its picker.
//    Guessing them produces a recipe that hides nothing and looks correct in the inspector.
//
// Both live behind a small cache: loading a base recipe walks every slot, and the pipeline asks for it
// once per race per run.

using System.Collections.Generic;
using UMA;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Skeleton facts read from a race's base recipe. Immutable once loaded.</summary>
    public sealed class UmaRaceSkeleton
    {
        private static readonly Dictionary<string, UmaRaceSkeleton> Cache = new();

        private UmaRaceSkeleton(
            string raceName,
            Dictionary<int, Matrix4x4> bindPosesByBoneHash,
            List<string> bodySlotNames)
        {
            RaceName = raceName;
            BindPosesByBoneHash = bindPosesByBoneHash;
            BodySlotNames = bodySlotNames;
        }

        public string RaceName { get; }

        /// <summary>Bindpose per <c>Animator.StringToHash(boneName)</c>, unioned across the base slots.</summary>
        public Dictionary<int, Matrix4x4> BindPosesByBoneHash { get; }

        /// <summary>
        ///     Slot names from the base recipe - the legal values for a wardrobe recipe's <c>Hides</c>.
        ///     e.g. male: MaleTorso, MaleFeet, MaleHands, MaleLegs, Head, MaleEyes, MaleInnerMouth...
        /// </summary>
        public List<string> BodySlotNames { get; }

        public static void ClearCache() => Cache.Clear();

        /// <summary>Loads (and caches) the skeleton for a race, or returns false with a reason.</summary>
        public static bool TryLoad(string raceName, out UmaRaceSkeleton skeleton, out string reason)
        {
            reason = null;

            if (Cache.TryGetValue(raceName, out skeleton))
                return true;

            var raceData = UmaContentPipelineRegistry.LoadRaceData(raceName);
            if (raceData == null)
            {
                reason = "race data not found for '" + raceName + "'.";
                return false;
            }

            if (raceData.baseRaceRecipe == null)
            {
                reason = "race '" + raceName + "' has no baseRaceRecipe.";
                return false;
            }

            var bindPoses = new Dictionary<int, Matrix4x4>();
            var slotNames = new List<string>();

            try
            {
                var recipe = new UMAData.UMARecipe();
                raceData.baseRaceRecipe.Load(recipe, UMAContextBase.Instance);

                for (var i = 0; i < recipe.slotDataList.Length; i++)
                {
                    var entry = recipe.slotDataList[i];
                    var asset = entry != null ? entry.asset : null;
                    if (asset == null)
                        continue;

                    if (!string.IsNullOrEmpty(asset.slotName))
                        slotNames.Add(asset.slotName);

                    var data = asset.meshData;
                    if (data == null || data.boneNameHashes == null || data.bindPoses == null)
                        continue;

                    // First writer wins: a bone repeated across slots has one bindpose.
                    var count = Mathf.Min(data.boneNameHashes.Length, data.bindPoses.Length);
                    for (var b = 0; b < count; b++)
                    {
                        if (!bindPoses.ContainsKey(data.boneNameHashes[b]))
                            bindPoses[data.boneNameHashes[b]] = data.bindPoses[b];
                    }
                }
            }
            catch (System.Exception exception)
            {
                reason = "reading base recipe for '" + raceName + "' threw: " + exception.Message;
                return false;
            }

            if (bindPoses.Count == 0)
            {
                reason = "race '" + raceName + "' base recipe yielded no bone bindposes.";
                return false;
            }

            skeleton = new UmaRaceSkeleton(raceName, bindPoses, slotNames);
            Cache[raceName] = skeleton;
            return true;
        }

        /// <summary>Base slot names whose name contains <paramref name="fragment" />, case-insensitive.</summary>
        public List<string> FindBodySlots(string fragment)
        {
            var matches = new List<string>();
            for (var i = 0; i < BodySlotNames.Count; i++)
            {
                if (BodySlotNames[i].IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    matches.Add(BodySlotNames[i]);
            }

            return matches;
        }

        /// <summary>
        ///     Largest absolute element difference between two matrices. UMA's own skinning-matrix comparison
        ///     (<c>SkinnedMeshCombiner.CompareSkinningMatrices</c>) uses a 1e-4 tolerance, so that is the
        ///     constant to compare against - anything larger means UMA will NOT treat the two as the same bone.
        /// </summary>
        public const float BindPoseTolerance = 0.0001f;

        public static float MaxElementDelta(Matrix4x4 a, Matrix4x4 b)
        {
            var worst = 0f;
            for (var c = 0; c < 4; c++)
            {
                for (var r = 0; r < 4; r++)
                {
                    var d = Mathf.Abs(a[r, c] - b[r, c]);
                    if (d > worst) worst = d;
                }
            }

            return worst;
        }
    }
}
#endif
