#if UNITY_EDITOR
// UmaBoneRegionBinding.cs
// Resolves a REGION (a set of bone-name fragments) into the one thing a fitted accessory actually needs:
// a small set of bones to bind to, and a per-vertex weight for each of them.
//
// WHY BONE-SET BINDING AND NOT NEAREST-SURFACE WEIGHT TRANSFER.
//
// The tool's scope is RIGID ACCESSORIES - hats, helmets, backpacks, armour plates, boots - and the quality bar
// is "survives animation". For that combination, binding to a deliberately small bone set is not a shortcut,
// it is the correct model: a hat bound 100% to the head bone CANNOT pinch, because it does not deform. Every
// failure the algorithmic review found in nearest-surface transfer - armpit normal discontinuity, 1/d^2 sample
// collapse, Laplacian drift toward rigidity, sampling-density bias, seam tearing at split vertices - is either
// a property of blending across a joint or of the transfer field itself, and a rigid body does neither.
//
// This does NOT generalise to close-fitting cloth across joints. That needs a geodesic voxel field and is a
// separate piece of work; saying so here keeps the limitation visible instead of discovering it later.
//
// THE REGION MUST BE VALIDATED AGAINST THE *WEIGHTED* VOCABULARY, AND THAT IS NOT PARANOIA.
//
// MEASURED on HumanMale: the skinned vocabulary is the `*Adjust` family. `Hips` is a real bone name that
// carries NO weight, so a region of {"Hips"} matches a name, resolves to zero vertices and yields EMPTY
// bounds - and an empty bounds silently makes any scale derivation return Infinity or NaN. 'Head', 'Neck',
// 'Spine', 'Shoulder', 'Arm', 'UpLeg' and 'Leg' each match BOTH a structural bone and its `*Adjust`
// counterpart, and only the latter owns vertices. So a fragment match is not enough: the region has to own
// vertices, and this class refuses it otherwise.
//
// Measured region bounds, for authoring defaults from (HumanMale, Z-up body space):
//   Head       1 bone   1061 verts  size 0.179 x 0.220 x 0.279   centre z 1.855
//   Neck       1 bone     85 verts  size 0.153 x 0.143 x 0.068   centre z 1.730
//   Spine      2 bones   310 verts  size 0.434 x 0.367 x 0.520   centre z 1.485
//   LowerBack  2 bones   150 verts  size 0.405 x 0.342 x 0.315   centre z 1.094
//   Shoulder   2 bones    38 verts  size 0.445 x 0.185 x 0.163   centre z 1.591
//   Arm        6 bones   312 verts  size 1.223 x 0.198 x 0.434   centre z 1.461
//   UpLeg      2 bones   152 verts  size 0.474 x 0.251 x 0.405   centre z 0.831
//   Leg        4 bones   450 verts  size 0.532 x 0.285 x 0.896   centre z 0.585
//   Foot       2 bones   190 verts  size 0.703 x 0.259 x 0.142   centre z 0.075
//   Toe        2 bones   256 verts  size 0.717 x 0.119 x 0.042   centre z 0.024
//   Hips       0 bones     0 verts  EMPTY - unusable, see above.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     A resolved body region: the weighted bones a fragment set matched, the body vertices those bones
    ///     own, and the bounds of that vertex cloud.
    /// </summary>
    public sealed class UmaBoneRegionBinding
    {
        /// <summary>Default inverse-distance exponent. 2 makes the nearest bone dominate without being a step.</summary>
        public const float DefaultPower = 2f;

        /// <summary>Metres added to every distance before the power, so a vertex sitting on a bone is finite.</summary>
        public const float DefaultDistanceFloor = 0.02f;

        private readonly List<int> _vertexIndices = new();

        private UmaBoneRegionBinding(string label)
        {
            Label = label;
        }

        /// <summary>What was asked for, e.g. "Head" - used in reports.</summary>
        public string Label { get; private set; }

        /// <summary>Weighted bone hashes the fragments matched, in the skeleton's own order.</summary>
        public List<int> BoneHashes { get; } = new();

        public List<string> BoneNames { get; } = new();

        /// <summary>Bone names that matched a fragment but carry no weight - reported, never used.</summary>
        public List<string> UnweightedMatches { get; } = new();

        /// <summary>Fragments that matched nothing at all - a typo shows up here rather than as a bad fit.</summary>
        public List<string> UnmatchedFragments { get; } = new();

        /// <summary>Body vertices whose dominant bone is in this region - the similarity fit's target cloud.</summary>
        public IReadOnlyList<int> VertexIndices => _vertexIndices;

        public Bounds Bounds { get; private set; }

        public bool IsUsable => BoneHashes.Count > 0 && _vertexIndices.Count > 0;

        /// <summary>Non-null when the region cannot be used; the caller should fail rather than fit.</summary>
        public string Error { get; private set; }

        /// <summary>
        ///     Resolves fragments against the body's weighted bone vocabulary. Never throws; an unusable region
        ///     comes back with a populated <see cref="Error" />.
        /// </summary>
        public static UmaBoneRegionBinding Resolve(
            UmaBodyReference body, UmaRaceBonePose pose, IReadOnlyList<string> fragments)
        {
            var label = fragments == null || fragments.Count == 0 ? "(none)" : string.Join("+", fragments);
            var region = new UmaBoneRegionBinding(label);

            if (body == null || pose == null)
            {
                region.Error = "no body reference or bone pose to resolve '" + label + "' against.";
                return region;
            }

            if (fragments == null || fragments.Count == 0)
            {
                region.Error = "region '" + label + "' names no bone fragments.";
                return region;
            }

            var wanted = new HashSet<int>();

            for (var f = 0; f < fragments.Count; f++)
            {
                var fragment = fragments[f];
                if (string.IsNullOrWhiteSpace(fragment))
                    continue;

                var matchedAny = false;
                for (var i = 0; i < pose.Hashes.Count; i++)
                {
                    var hash = pose.Hashes[i];
                    pose.TryGetName(hash, out var name);
                    if (name == null || name.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    matchedAny = true;
                    if (body.WeightedBoneHashes.Contains(hash))
                    {
                        if (wanted.Add(hash))
                        {
                            region.BoneHashes.Add(hash);
                            region.BoneNames.Add(name);
                        }
                    }
                    else if (!region.UnweightedMatches.Contains(name))
                    {
                        // MEASURED trap: 'Hips' is a real bone name that owns no vertices. Reporting it keeps
                        // "your fragment is a typo" distinguishable from "your fragment is a bone with no skin".
                        region.UnweightedMatches.Add(name);
                    }
                }

                if (!matchedAny)
                    region.UnmatchedFragments.Add(fragment);
            }

            if (region.BoneHashes.Count == 0)
            {
                region.Error = "region '" + label + "' matched no bone that carries weight" +
                               (region.UnweightedMatches.Count > 0
                                   ? " (it matched " + string.Join(", ", region.UnweightedMatches) +
                                     ", none of which own vertices)"
                                   : string.Empty) +
                               (region.UnmatchedFragments.Count > 0
                                   ? "; fragments matching nothing: " + string.Join(", ", region.UnmatchedFragments)
                                   : string.Empty) + ".";
                return region;
            }

            region.CollectVertices(body);
            return region;
        }

        /// <summary>
        ///     Gathers the body vertices whose DOMINANT (largest single) influence is one of the region's bones.
        ///     Dominant rather than "any influence" because a shared boundary vertex should not widen the
        ///     region: measured, `MaleTorso`'s weighted set includes arm bones, so "any influence" would drag
        ///     the whole arm span into a chest region.
        /// </summary>
        private void CollectVertices(UmaBodyReference body)
        {
            var wanted = new HashSet<int>(BoneHashes);
            var has = false;
            var min = Vector3.zero;
            var max = Vector3.zero;

            for (var v = 0; v < body.VertexCount; v++)
            {
                var start = body.InfluenceOffset[v];
                var count = body.InfluenceCount[v];
                if (count == 0)
                    continue;

                var bestWeight = -1f;
                var bestHash = 0;
                for (var i = 0; i < count; i++)
                {
                    var w = body.InfluenceWeight[start + i];
                    if (w <= bestWeight)
                        continue;
                    bestWeight = w;
                    bestHash = body.InfluenceBoneHash[start + i];
                }

                if (!wanted.Contains(bestHash))
                    continue;

                _vertexIndices.Add(v);

                var p = body.Vertices[v];
                if (!has) { min = p; max = p; has = true; }
                else
                {
                    if (p.x < min.x) min.x = p.x;
                    if (p.y < min.y) min.y = p.y;
                    if (p.z < min.z) min.z = p.z;
                    if (p.x > max.x) max.x = p.x;
                    if (p.y > max.y) max.y = p.y;
                    if (p.z > max.z) max.z = p.z;
                }
            }

            if (has)
            {
                Bounds = new Bounds((min + max) * 0.5f, max - min);
                return;
            }

            Bounds = new Bounds();
            Error = "region '" + Label + "' matched " + BoneHashes.Count + " weighted bone(s) (" +
                    string.Join(", ", BoneNames) + ") but no body vertex is dominated by them. An empty region " +
                    "would make any scale derivation divide by zero.";
        }

        /// <summary>
        ///     Weights one point against the region's bones by inverse distance to each bone's rest segment,
        ///     normalized, keeping at most <paramref name="maxInfluences" />.
        ///     <para>
        ///     A one-bone region returns that bone at weight 1 for every point - a rigid bind, which is exactly
        ///     what a hat or a helmet wants.
        ///     </para>
        /// </summary>
        public bool TryWeigh(
            Vector3 point,
            UmaRaceBonePose pose,
            int maxInfluences,
            float power,
            float distanceFloor,
            out int[] hashes,
            out float[] weights)
        {
            hashes = null;
            weights = null;

            if (!IsUsable || pose == null || maxInfluences < 1)
                return false;

            var count = BoneHashes.Count;
            var scores = new float[count];
            var total = 0f;

            for (var i = 0; i < count; i++)
            {
                var distance = pose.DistanceToBone(BoneHashes[i], point);
                if (float.IsPositiveInfinity(distance))
                    distance = 1f;

                var d = distance + Mathf.Max(distanceFloor, 1e-4f);
                var score = 1f / Mathf.Pow(d, Mathf.Max(1f, power));
                scores[i] = score;
                total += score;
            }

            if (total <= 0f || float.IsNaN(total))
                return false;

            // Keep the strongest influences. `maxInfluences` is applied ONCE here - re-limiting after every
            // smoothing pass is not a projection and makes results depend on the iteration count.
            var order = new List<int>(count);
            for (var i = 0; i < count; i++)
                order.Add(i);

            order.Sort((a, b) => scores[b].CompareTo(scores[a]));

            var keep = Mathf.Min(maxInfluences, count);
            hashes = new int[keep];
            weights = new float[keep];

            var keptTotal = 0f;
            for (var i = 0; i < keep; i++)
            {
                hashes[i] = BoneHashes[order[i]];
                weights[i] = scores[order[i]];
                keptTotal += weights[i];
            }

            if (keptTotal <= 0f)
                return false;

            for (var i = 0; i < keep; i++)
                weights[i] /= keptTotal;

            return true;
        }

        /// <summary>One-line description for job details and tests.</summary>
        public string Describe() =>
            Label + ": bones=" + BoneHashes.Count + " [" + string.Join(", ", BoneNames) + "] verts=" +
            _vertexIndices.Count + (IsUsable
                ? " bounds=center(" + F(Bounds.center) + ") size(" + F(Bounds.size) + ")"
                : " UNUSABLE: " + Error);

        private static string F(Vector3 value) =>
            value.x.ToString("F3") + ", " + value.y.ToString("F3") + ", " + value.z.ToString("F3");
    }
}
#endif
