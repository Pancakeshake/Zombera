#if UNITY_EDITOR
// UmaFitRegionCatalog.cs
// Where each garment category belongs on a body, expressed as a vertical span between two race bones. This is the
// anchor the fitter sizes and places against, and it exists because closest-point alignment cannot answer the
// question at all: measured, it walked a T-shirt down to the shins and both its quality numbers IMPROVED doing so.
//
// WHY BONES AND NOT A HARD-CODED METRE RANGE. The span has to hold for every race and every body size, and the
// skeleton already carries the landmarks that scale with them - hips to neck is a chest garment on a 1.4 m body and
// on a 2.2 m one. Hard-coded metres would silently mis-place a garment on any race that is not the one it was
// measured against.
//
// The lateral centre is taken from the body itself rather than from a bone, because bones run along the spine and a
// torso surface bulges forward of them: measured on HumanMale, the spine sits at y = 0.019..0.063 while the chest
// surface spans roughly y = -0.19..0.19, so centring on the bone would have pushed the garment backwards by 4 cm.
using System;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Resolves a garment category to a body region using race-skeleton landmarks.</summary>
    public static class UmaFitRegionCatalog
    {
        /// <summary>Half-width of the band around x = 0 used to measure the torso's lateral centre, in metres.</summary>
        private const float MidlineHalfWidth = 0.12f;

        /// <summary>
        ///     How far toward the back surface - as a fraction of the torso's measured half-depth - a Cape or Shoulders
        ///     item is centred. Zero is the torso midline, which is what these two categories used to get: a back item
        ///     placed through the middle of the trunk, where the shell pass then resolves each vertex to whichever wall
        ///     (chest or back) happens to be nearer. A fraction rather than a metre value so it scales with the race.
        /// </summary>
        private const float BackItemDepthFraction = 0.6f;

        /// <summary>
        ///     Resolves the region for <paramref name="category" />. <paramref name="body" /> may be null, in which case
        ///     the lateral centre falls back to the mean of the two bone origins.
        /// </summary>
        public static bool TryResolve(
            string category,
            UmaRaceBonePose pose,
            UmaBodyReference body,
            out UmaFitRegion region,
            out string reason)
        {
            region = default;
            reason = null;

            if (pose == null)
            {
                reason = "no race skeleton is loaded, so there are no landmarks to place the garment against.";
                return false;
            }

            if (!TryResolveSpan(category, pose, out var low, out var high, out var label, out var backMounted,
                    out reason))
                return false;

            var height = high.z - low.z;
            if (height < 0.01f)
            {
                reason = "the " + label + " region spans " + height.ToString("F4") +
                         " m between its two landmarks, which cannot be a garment target.";
                return false;
            }

            // x stays at 0: every UMA race is authored symmetric about x = 0, and a garment is worn centrally.
            var y = MidlineCentreY(body, low.z, high.z, out var measured, out var halfDepth)
                ? measured + (backMounted ? halfDepth * BackItemDepthFraction : 0f)
                : (low.y + high.y) * 0.5f;

            region = new UmaFitRegion(label, new Vector3(0f, y, (low.z + high.z) * 0.5f), height);
            return true;
        }

        /// <summary>
        ///     Category to bone pair. A category with no entry falls back to the chest span, which is the safest guess:
        ///     it is the largest region a garment is normally worn on, and any error is then reported against a
        ///     plausible label rather than a made-up one.
        /// </summary>
        private static bool TryResolveSpan(
            string category,
            UmaRaceBonePose pose,
            out Vector3 low,
            out Vector3 high,
            out string label,
            out bool backMounted,
            out string reason)
        {
            low = default;
            high = default;
            backMounted = false;
            reason = null;

            string lowBone;
            var lowOffset = 0f;
            string highBone;
            var highOffset = 0f;

            switch (category)
            {
                case "Chest":
                    label = category;
                    lowBone = "Hips";
                    lowOffset = -0.06f;
                    highBone = "Neck";
                    break;
                // "Back" used to share this case and could never arrive: the wardrobe vocabulary migrated it to
                // "Shoulders" (UmaContentFolderMigration) and every item's category is validated against that
                // vocabulary before it reaches here, so the case was untestable as well as unreachable.
                case "Cape":
                case "Shoulders":
                    // SAME VERTICAL SPAN AS THE CHEST, because that is the only landmark span this catalog has
                    // measured evidence for; what the default branch got wrong for these two is the DEPTH, not the
                    // height, and that is applied in TryResolve from the measured half-depth.
                    label = category;
                    backMounted = true;
                    lowBone = "Hips";
                    lowOffset = -0.06f;
                    highBone = "Neck";
                    break;
                case "Legs":
                    label = "Legs";
                    lowBone = "LeftFoot";
                    highBone = "Hips";
                    break;
                case "Feet":
                    label = "Feet";
                    lowBone = "LeftFoot";
                    highBone = "LeftFoot";
                    highOffset = 0.16f;
                    break;
                case "Head":
                    label = "Head";
                    lowBone = "Head";
                    lowOffset = -0.10f;
                    highBone = "Head";
                    highOffset = 0.14f;
                    break;
                default:
                    label = category;
                    lowBone = "Hips";
                    lowOffset = -0.06f;
                    highBone = "Neck";
                    break;
            }

            if (!TryBoneOrigin(pose, lowBone, out var lowOrigin))
            {
                reason = "the race skeleton has no '" + lowBone + "' bone, so the " + label + " region is unknown.";
                return false;
            }

            if (!TryBoneOrigin(pose, highBone, out var highOrigin))
            {
                reason = "the race skeleton has no '" + highBone + "' bone, so the " + label + " region is unknown.";
                return false;
            }

            low = lowOrigin + new Vector3(0f, 0f, lowOffset);
            high = highOrigin + new Vector3(0f, 0f, highOffset);
            return true;
        }

        /// <summary>
        ///     Lateral (y) centre of the torso surface between two heights, measured on a narrow band around the
        ///     midline so the arms cannot drag it sideways. False when the band holds too few vertices, so the caller
        ///     can fall back to the bones instead of trusting an average of three points.
        /// </summary>
        private static bool MidlineCentreY(
            UmaBodyReference body, float lowZ, float highZ, out float centreY, out float halfDepth)
        {
            centreY = 0f;
            halfDepth = 0f;
            if (body == null || body.Vertices.Length == 0) return false;

            var minY = float.MaxValue;
            var maxY = float.MinValue;
            var counted = 0;

            var vertices = body.Vertices;
            for (var i = 0; i < vertices.Length; i++)
            {
                var vertex = vertices[i];
                if (vertex.z < lowZ || vertex.z > highZ) continue;
                if (Mathf.Abs(vertex.x) > MidlineHalfWidth) continue;

                if (vertex.y < minY) minY = vertex.y;
                if (vertex.y > maxY) maxY = vertex.y;
                counted++;
            }

            if (counted < 16) return false;

            centreY = (minY + maxY) * 0.5f;
            halfDepth = (maxY - minY) * 0.5f;
            return true;
        }

        /// <summary>Finds a bone's rest origin by name. Public so every fit step reads landmarks the same way.</summary>
        public static bool TryBoneOrigin(UmaRaceBonePose pose, string boneName, out Vector3 origin)
        {
            var hashes = pose.Hashes;
            for (var i = 0; i < hashes.Count; i++)
            {
                if (!pose.TryGetName(hashes[i], out var name)) continue;
                if (!string.Equals(name, boneName, StringComparison.OrdinalIgnoreCase)) continue;
                if (pose.TryGetOrigin(hashes[i], out origin)) return true;
            }

            origin = default;
            return false;
        }
    }
}
#endif
