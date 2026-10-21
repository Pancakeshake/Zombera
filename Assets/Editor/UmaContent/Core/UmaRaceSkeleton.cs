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
    /// <summary>One bone's LOCAL rest transform, as the race TPose declares it.</summary>
    public readonly struct UmaBoneRestPose
    {
        public UmaBoneRestPose(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }

        public Vector3 Position { get; }

        public Quaternion Rotation { get; }

        public Vector3 Scale { get; }
    }

    /// <summary>Skeleton facts read from a race's base recipe. Immutable once loaded.</summary>
    public sealed class UmaRaceSkeleton
    {
        private static readonly Dictionary<string, UmaRaceSkeleton> Cache = new();

        private UmaRaceSkeleton(
            string raceName,
            Dictionary<int, Matrix4x4> bindPosesByBoneHash,
            List<string> bodySlotNames,
            Dictionary<int, UmaBoneRestPose> restPoseByBoneHash)
        {
            RaceName = raceName;
            BindPosesByBoneHash = bindPosesByBoneHash;
            BodySlotNames = bodySlotNames;
            RestPoseByBoneHash = restPoseByBoneHash;
        }

        public string RaceName { get; }

        /// <summary>Bindpose per <c>Animator.StringToHash(boneName)</c>, unioned across the base slots.</summary>
        public Dictionary<int, Matrix4x4> BindPosesByBoneHash { get; }

        /// <summary>
        ///     Local rest transform per bone name hash, from the race's <c>UmaTPose</c>.
        ///     <para>
        ///     THIS IS WHAT A GARMENT'S OWN <c>umaBones</c> MUST AGREE WITH, and the reason it exists: UMA builds
        ///     runtime bones from the slot's stored <c>umaBones</c> local TRS, so a slot that describes a
        ///     different rest skeleton than the race binds the garment to bones that do not exist where it was
        ///     skinned. MEASURED on the produced Shirt_White slot against UMA's own stock MaleHoodie slot, both
        ///     compared to this TPose: the stock slot's bone POSITIONS match to 0.00000 m (43 of 51 bones exact),
        ///     while ours were out by up to 1.04672 m with exactly 1 of 35 bones exact. That garment tore between
        ///     unrelated parts of the body rather than moving rigidly, while every other check - bone names,
        ///     weight indices, normalised weights, mesh space, aligned bindposes, merge - passed.
        ///     </para>
        ///     <para>
        ///     A Blender-derived slot writes these from the FBX hierarchy, i.e. from whatever bind the DCC
        ///     emitted, which is the same failure mode UmaAlignBindPosesStage already corrects one field over.
        ///     </para>
        /// </summary>
        public Dictionary<int, UmaBoneRestPose> RestPoseByBoneHash { get; }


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

            skeleton = new UmaRaceSkeleton(raceName, bindPoses, slotNames,
                ReadRestPose(raceData, bindPoses.Count));
            Cache[raceName] = skeleton;
            return true;
        }

        /// <summary>
        ///     Reads the race TPose into local-transform-per-hash. Non-fatal: a race without a readable TPose
        ///     yields an empty table, and the stage that consumes it then reports that it could not align rather
        ///     than silently doing nothing.
        /// </summary>
        private static Dictionary<int, UmaBoneRestPose> ReadRestPose(RaceData raceData, int expectedBones)
        {
            var result = new Dictionary<int, UmaBoneRestPose>(expectedBones);
            var tpose = raceData.TPose;

            // DeSerialize has no guard of its own - it does `new MemoryStream(serializedChunk)` - and it only
            // populates boneInfo when that is null.
            if (tpose == null || tpose.serializedChunk == null || tpose.serializedChunk.Length == 0)
                return result;

            if (tpose.boneInfo == null)
                tpose.DeSerialize();

            if (tpose.boneInfo == null)
                return result;

            for (var i = 0; i < tpose.boneInfo.Length; i++)
            {
                var bone = tpose.boneInfo[i];
                if (!string.IsNullOrEmpty(bone.name))
                    result[UMAUtils.StringToHash(bone.name)] = new UmaBoneRestPose(
                        bone.position, bone.rotation, bone.scale);
            }

            return result;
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
