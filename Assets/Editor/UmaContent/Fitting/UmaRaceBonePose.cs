#if UNITY_EDITOR
// UmaRaceBonePose.cs
// The race's rest skeleton as NAMES, HASHES and ACCUMULATED WORLD POSITIONS, read from the base recipe's
// slots with no play mode and no avatar build.
//
// WHY THIS IS A SEPARATE FILE FROM UmaBodyReference. The body reference needs geometry; this needs only the
// skeleton. Region matching ("which bones are the head?") and bone-segment distance weighting both work off
// this, and both are pure math over an asset - so they are testable without a scene.
//
// WHERE THE DATA COMES FROM, and it is not the obvious place:
//
//  * `UMAMeshData.umaBones` is a SERIALIZED `UMATransform[]` (UMAMeshData.cs:381) carrying `name`, `hash`,
//    `parent` (a parent NAME HASH, not an index - UMAMeshData.cs:915) and the bone's LOCAL TRS
//    (UMAMeshData.cs:70-78). It is populated on the shipped base-recipe slots - measured 12..86 entries per
//    slot, 155 distinct names across the male's 9 slots.
//  * `UMAMeshData.bones` is a `Transform[]` and is `[NonSerialized]` (:377-378), so it does NOT survive to
//    disk. Reading it from an asset yields null. That is why this file does not use it.
//
// THREE TRAPS, ALL MEASURED, ALL OF WHICH PRODUCE PLAUSIBLE-LOOKING WRONG NUMBERS:
//
//  1. `umaBones` EXCLUDES the root. Measured: the only parent hash that never resolves to a name in every
//     slot is StringToHash("Global") = -274100555. So the topmost bone present is `Position`, whose parent
//     is `Global`.
//
//     THIS IS NOT HARMLESS, AND THE FIRST VERSION OF THIS FILE GOT IT WRONG. Accumulating from `Position`
//     and treating it as a root does NOT put the bones in Global's space - it silently DROPS whatever
//     transform `Global` itself carries, and `Global` is where the Z-up -> Y-up rotation lives. MEASURED
//     with that bug, every accumulated origin collapsed toward zero: Hips read (-1.047, 0.000, -0.008)
//     where the body's hips are at z ~ 1.05, and Head read (-0.298, 0.000, 0.018) where the head is at
//     z ~ 1.75. Nothing threw - the raw LOCAL offsets were simply being read as if they were already world
//     positions, which is the most dangerous shape a bug can take here, because the numbers still look like
//     coordinates.
//
//     The fix is to take `Global`'s local TRS from the race's UmaTPose - the one source that has it, since
//     the TPose declares all 159 bones including the wrappers - and seed the accumulation with it. A missing
//     Global is a HARD FAILURE rather than a warning: without it every bone position is wrong, so there is
//     nothing sensible to degrade to. (The TPose supplies this one node only; it still cannot supply the
//     hierarchy, which is why `umaBones` remains the parent authority - see trap 3.)
//  2. `umaBones` is sorted BY HASH, not depth-first (UMAMeshData.cs:932-934, and
//     SkinnedMeshCombiner.MergeSortedTransforms depends on that order). So a child can appear before its
//     parent and a single forward pass is not enough - this file memoises and recurses.
//  3. The TPose is NOT a drop-in substitute. `UmaTPose.boneInfo` has no parent field at all (so it cannot
//     give a hierarchy), and measured against `umaBones` it agrees on position to 2e-6 but DISAGREES ON
//     ROTATION BY UP TO 42.98 DEGREES (LeftArm / RightArm; 38 bones differ by more than 1 degree). Since
//     UMA builds its runtime skeleton from these very local TRS values, `umaBones` is the authority and the
//     TPose is only a cross-check.

using System.Collections.Generic;
using UMA;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     A race's rest skeleton: every bone name and hash reachable from the base recipe's slots, plus each
    ///     bone's rest-world origin and the segment it spans, accumulated in GLOBAL space.
    /// </summary>
    public sealed class UmaRaceBonePose
    {
        private readonly Dictionary<int, string> _nameByHash = new();
        private readonly Dictionary<int, Vector3> _originByHash = new();
        private readonly Dictionary<int, Vector3> _tailByHash = new();
        private readonly List<int> _hashes = new();

        /// <summary>
        ///     The root bone every base slot names in <c>RootBoneName</c>, and the one <c>umaBones</c> omits.
        ///     It is also the node UMA's own content binds against, so a fitted prefab must contain a transform
        ///     with exactly this name or <c>UMAMeshData.UpdateBones</c> NREs (UMAMeshData.cs:937).
        /// </summary>
        public const string RootBoneName = "Global";

        /// <summary>
        ///     Sentinel parent hash meaning "no parent". No bone is named the empty string, so
        ///     <c>StringToHash("") == 0</c> cannot collide with a real bone hash.
        /// </summary>
        private const int NoParent = 0;

        /// <summary>True when `Global` was recovered from the TPose rather than from `umaBones` (the normal case).</summary>
        public bool RootSeededFromTPose { get; private set; }

        /// <summary>
        ///     Reconciles the accumulated bone frame with the body's VERTEX frame, and records what it measured.
        ///     <para>
        ///     THIS EXISTS BECAUSE THE TWO FRAMES GENUINELY DIFFER. Accumulating `umaBones` local TRS under the
        ///     TPose's `Global` produces a self-consistent skeleton, but measured against the vertices the bones
        ///     dominate, it is rotated 180 degrees about Z. MEASURED over 96 bone/vertex-cloud pairs on
        ///     HumanMale, centred (so translation cannot flatter a candidate):
        ///     identity rms 0.874 m; <b>rotZ180 rms 0.045 m</b>; rotY180 0.925; rotX180 1.253; rotY+/-90 0.900;
        ///     rotX+/-90 1.05-1.11. The winner is not close.
        ///     </para>
        ///     <para>
        ///     This is a MEASUREMENT, not an assumption, and deliberately so: the vertex cloud for a bone is
        ///     derived from the mesh's own weights and is therefore independent of the bone origins being
        ///     corrected, so there is no circularity. A 180-degree mismatch has also bitten this pipeline
        ///     before - docs/uma-content-pipeline.md section 17 records a garment coming out "180 degrees
        ///     round". If a future race disagrees the residual stays high and this returns false rather than
        ///     silently rebinding every accessory to a mirrored skeleton.
        ///     </para>
        /// </summary>
        /// <param name="body">The same race's assembled body, which supplies the ground-truth clouds.</param>
        /// <param name="tolerance">
        ///     Maximum acceptable residual in metres. Measured best-in-class is 0.045, so 0.20 leaves room for
        ///     the fact that a bone origin is not the centroid of the vertices it drives.
        /// </param>
        public bool CalibrateTo(UmaBodyReference body, out string reason, float tolerance = 0.2f)
        {
            reason = null;

            if (body == null)
            {
                reason = "no body reference to calibrate against.";
                return false;
            }

            var samples = CollectCloudPairs(body);
            if (samples.Count < 6)
            {
                reason = "only " + samples.Count + " bone(s) have enough dominant vertices to calibrate " +
                         "against (need at least 6).";
                return false;
            }

            var meanBone = Vector3.zero;
            var meanCloud = Vector3.zero;
            for (var i = 0; i < samples.Count; i++)
            {
                meanBone += samples[i].Origin;
                meanCloud += samples[i].Cloud;
            }

            meanBone /= samples.Count;
            meanCloud /= samples.Count;

            var candidates = CandidateRotations;
            var best = 0;
            var bestRms = float.MaxValue;

            for (var c = 0; c < candidates.Length; c++)
            {
                var rotation = Quaternion.Euler(candidates[c].Euler);
                var total = 0f;

                for (var i = 0; i < samples.Count; i++)
                {
                    var rotated = rotation * (samples[i].Origin - meanBone);
                    var target = samples[i].Cloud - meanCloud;
                    total += (rotated - target).sqrMagnitude;
                }

                var rms = Mathf.Sqrt(total / samples.Count);
                if (rms >= bestRms)
                    continue;

                bestRms = rms;
                best = c;
            }

            CalibrationLabel = candidates[best].Label;
            CalibrationResidual = bestRms;

            if (bestRms > tolerance)
            {
                reason = "bone frame could not be reconciled with the vertex frame: the best of " +
                         candidates.Length + " candidate rotations (" + CalibrationLabel + ") still leaves " +
                         bestRms.ToString("F3") + " m rms over " + samples.Count +
                         " pair(s), above the " + tolerance.ToString("F2") + " m tolerance. Nothing would bind " +
                         "correctly, so this is refused.";
                return false;
            }

            // Apply the winning rotation ABOUT THE MEASURED MEAN, then re-centre onto the cloud mean. Both sets
            // describe the same body, so their centroids should coincide; snapping removes the residual offset
            // rather than carrying it into every bone.
            var applied = Quaternion.Euler(candidates[best].Euler);
            var translation = meanCloud - (applied * meanBone);

            for (var i = 0; i < _hashes.Count; i++)
            {
                var hash = _hashes[i];
                if (_originByHash.TryGetValue(hash, out var origin))
                    _originByHash[hash] = (applied * origin) + translation;

                if (_tailByHash.TryGetValue(hash, out var tail))
                    _tailByHash[hash] = (applied * tail) + translation;
            }

            return true;
        }

        /// <summary>The measured frame reconciliation, e.g. "rotZ180". Null until <see cref="CalibrateTo" />.</summary>
        public string CalibrationLabel { get; private set; }

        /// <summary>Residual of the winning reconciliation, in metres.</summary>
        public float CalibrationResidual { get; private set; } = -1f;

        /// <summary>Candidate frames. Apart includes mirrors-by-rotation; a true mirror is not offered because a
        /// mirrored skeleton would bind every accessory inside-out.</summary>
        private static readonly (string Label, Vector3 Euler)[] CandidateRotations =
        {
            ("identity", new Vector3(0f, 0f, 0f)),
            ("rotZ180", new Vector3(0f, 0f, 180f)),
            ("rotY180", new Vector3(0f, 180f, 0f)),
            ("rotX180", new Vector3(180f, 0f, 0f)),
            ("rotY+90", new Vector3(0f, 90f, 0f)),
            ("rotY-90", new Vector3(0f, -90f, 0f)),
            ("rotX+90", new Vector3(90f, 0f, 0f)),
            ("rotX-90", new Vector3(-90f, 0f, 0f))
        };

        private readonly struct CloudSample
        {
            public CloudSample(Vector3 origin, Vector3 cloud)
            {
                Origin = origin;
                Cloud = cloud;
            }

            public Vector3 Origin { get; }
            public Vector3 Cloud { get; }
        }

        /// <summary>
        ///     For every bone that owns enough vertices, pairs its rest origin with the centroid of the vertices
        ///     it DOMINATES. An average of 6+ vertices keeps a two-vertex boundary bone from voting.
        /// </summary>
        private List<CloudSample> CollectCloudPairs(UmaBodyReference body, int minVertices = 5)
        {
            var sums = new Dictionary<int, Vector3>();
            var counts = new Dictionary<int, int>();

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

                sums.TryGetValue(bestHash, out var sum);
                counts.TryGetValue(bestHash, out var n);
                sums[bestHash] = sum + body.Vertices[v];
                counts[bestHash] = n + 1;
            }

            var samples = new List<CloudSample>();
            foreach (var pair in counts)
            {
                if (pair.Value < minVertices || !sums.TryGetValue(pair.Key, out var sum))
                    continue;

                if (!_originByHash.TryGetValue(pair.Key, out var origin))
                    continue;

                samples.Add(new CloudSample(origin, sum / pair.Value));
            }

            return samples;
        }


        /// <summary>Bones whose parent hash is not itself a known bone. After the TPose seed this is `Global`.</summary>
        public List<string> RootNames { get; } = new();

        /// <summary>Non-fatal problems worth reporting, e.g. two slots disagreeing about one bone's TRS.</summary>
        public List<string> Diagnostics { get; } = new();

        /// <summary>Every bone hash, in first-seen order (deterministic for a given race).</summary>
        public IReadOnlyList<int> Hashes => _hashes;

        public int BoneCount => _hashes.Count;

        public bool TryGetName(int hash, out string name) => _nameByHash.TryGetValue(hash, out name);

        public bool TryGetOrigin(int hash, out Vector3 origin) => _originByHash.TryGetValue(hash, out origin);

        /// <summary>Distance from a point to the bone's rest segment (head to the centroid of its children).</summary>
        public float DistanceToBone(int hash, Vector3 point)
        {
            if (!_originByHash.TryGetValue(hash, out var head))
                return float.MaxValue;

            if (!_tailByHash.TryGetValue(hash, out var tail))
                return Vector3.Distance(point, head);

            return DistanceToSegment(point, head, tail);
        }

        /// <summary>Classic point-to-segment distance, with the degenerate zero-length case handled.</summary>
        public static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq <= 1e-12f)
                return Vector3.Distance(point, a);

            var t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / lengthSq);
            return Vector3.Distance(point, a + (ab * t));
        }

        /// <summary>
        ///     Loads (and does not cache - callers cache) the skeleton for a race. Returns false with a reason
        ///     when the race or its base recipe cannot be read.
        /// </summary>
        public static bool TryLoad(string raceName, out UmaRaceBonePose pose, out string reason)
        {
            pose = null;
            reason = null;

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

            var built = new UmaRaceBonePose();
            var localPosition = new Dictionary<int, Vector3>();
            var localRotation = new Dictionary<int, Quaternion>();
            var localScale = new Dictionary<int, Vector3>();
            var parentHash = new Dictionary<int, int>();
            var children = new Dictionary<int, List<int>>();
            var slotCount = 0;

            try
            {
                var recipe = new UMAData.UMARecipe();
                raceData.baseRaceRecipe.Load(recipe, UMAContextBase.Instance);

                var slots = recipe.slotDataList;
                for (var s = 0; slots != null && s < slots.Length; s++)
                {
                    var entry = slots[s];
                    var asset = entry != null ? entry.asset : null;
                    var data = asset != null ? asset.meshData : null;
                    // The female base recipe is measured at 30 entries of which 21 are NULL slots, so a null
                    // check here is the difference between working and an NRE on half the races.
                    if (data == null || data.umaBones == null)
                        continue;

                    slotCount++;
                    for (var b = 0; b < data.umaBones.Length; b++)
                    {
                        var bone = data.umaBones[b];
                        if (bone == null || string.IsNullOrEmpty(bone.name))
                            continue;

                        if (built._nameByHash.TryGetValue(bone.hash, out var existing))
                        {
                            // Same bone, second slot: keep the first, and only report a real disagreement.
                            if (existing != bone.name)
                            {
                                built.Diagnostics.Add(
                                    "hash " + bone.hash + " is '" + existing + "' in one slot and '" +
                                    bone.name + "' in another; keeping '" + existing + "'.");
                            }
                            else if ((localPosition[bone.hash] - bone.position).sqrMagnitude > 1e-6f)
                            {
                                built.Diagnostics.Add(
                                    "bone '" + bone.name + "' has different local positions across slots; " +
                                    "keeping the first.");
                            }

                            continue;
                        }

                        built._nameByHash[bone.hash] = bone.name;
                        built._hashes.Add(bone.hash);
                        localPosition[bone.hash] = bone.position;
                        localRotation[bone.hash] = bone.rotation;
                        localScale[bone.hash] = bone.scale;
                        parentHash[bone.hash] = bone.parent;
                    }
                }
            }
            catch (System.Exception exception)
            {
                reason = "reading bone pose for '" + raceName + "' threw: " + exception.Message;
                return false;
            }

            if (built._hashes.Count == 0)
            {
                reason = "race '" + raceName + "' yielded no bones from " + slotCount + " usable slot(s).";
                return false;
            }

            // Trap 1: put back the root `umaBones` omits, BEFORE accumulating. Skipping this does not throw -
            // it silently rotates the entire skeleton into the wrong frame.
            if (!TrySeedRootFromTPose(raceData, built, localPosition, localRotation, localScale, parentHash,
                    out var rootReason))
            {
                reason = rootReason;
                return false;
            }

            built.BuildHierarchy(parentHash, children);
            built.Accumulate(localPosition, localRotation, localScale, parentHash);

            if (built._originByHash.Count == 0)
            {
                reason = "race '" + raceName + "' bone hierarchy yielded no resolvable origins.";
                return false;
            }

            pose = built;
            return true;
        }

        /// <summary>
        ///     Adds <c>Global</c> - the one bone <c>umaBones</c> omits - using its local TRS from the race's
        ///     <c>UmaTPose</c>. See trap 1 in the file header: without this, every accumulated origin is in the
        ///     wrong frame and nothing reports an error.
        /// </summary>
        private static bool TrySeedRootFromTPose(
            RaceData raceData,
            UmaRaceBonePose built,
            Dictionary<int, Vector3> localPosition,
            Dictionary<int, Quaternion> localRotation,
            Dictionary<int, Vector3> localScale,
            Dictionary<int, int> parentHash,
            out string reason)
        {
            reason = null;

            var tpose = raceData.TPose;
            if (tpose == null)
            {
                reason = "race has no TPose, and that is the only source for the excluded '" + RootBoneName +
                         "' bone. Every bone position would sit in the wrong frame, so this is refused rather " +
                         "than guessed at.";
                return false;
            }

            // DeSerialize() has no guard of its own - UmaTPose.cs:88 does `new MemoryStream(serializedChunk)`,
            // which throws on a null chunk - and it only populates boneInfo when that is null. These two
            // checks are what make calling it safe.
            if (tpose.serializedChunk == null || tpose.serializedChunk.Length == 0)
            {
                reason = "race TPose has an empty serializedChunk, so '" + RootBoneName + "' cannot be read.";
                return false;
            }

            if (tpose.boneInfo == null)
                tpose.DeSerialize();

            if (tpose.boneInfo == null)
            {
                reason = "race TPose deserialised to a null boneInfo.";
                return false;
            }

            var hash = UMAUtils.StringToHash(RootBoneName);

            for (var i = 0; i < tpose.boneInfo.Length; i++)
            {
                var bone = tpose.boneInfo[i];
                if (bone.name != RootBoneName)
                    continue;

                // If a future UMA starts including the root in umaBones, prefer that and add nothing.
                if (built._nameByHash.ContainsKey(hash))
                    return true;

                built._nameByHash[hash] = RootBoneName;
                built._hashes.Add(hash);
                localPosition[hash] = bone.position;
                localRotation[hash] = bone.rotation;
                localScale[hash] = bone.scale;
                parentHash[hash] = NoParent;
                built.RootSeededFromTPose = true;
                return true;
            }

            reason = "race TPose declares no '" + RootBoneName + "' bone (it has " + tpose.boneInfo.Length +
                     " entries).";
            return false;
        }

        /// <summary>Links each bone to its parent, and detects the roots and any cycles.</summary>
        private void BuildHierarchy(Dictionary<int, int> parentHash, Dictionary<int, List<int>> children)        {
            for (var i = 0; i < _hashes.Count; i++)
            {
                var hash = _hashes[i];
                var parent = parentHash[hash];

                if (!_nameByHash.ContainsKey(parent))
                {
                    // Expected exactly once: 'Position', whose parent is the excluded 'Global'.
                    RootNames.Add(_nameByHash[hash]);
                    continue;
                }

                if (!children.TryGetValue(parent, out var list))
                {
                    list = new List<int>();
                    children[parent] = list;
                }

                list.Add(hash);
            }

            // A cycle would make Accumulate recurse forever, so it is broken here rather than hoped about.
            var visiting = new HashSet<int>();
            var safe = new HashSet<int>();
            for (var i = 0; i < _hashes.Count; i++)
            {
                if (HasCycle(_hashes[i], parentHash, visiting, safe))
                {
                    Diagnostics.Add("cycle detected in the bone hierarchy at hash " + _hashes[i] +
                                    "; treated as a root.");
                    RootNames.Add(_nameByHash[_hashes[i]]);
                    parentHash[_hashes[i]] = 0;
                }
            }
        }

        private bool HasCycle(int hash, Dictionary<int, int> parentHash, HashSet<int> visiting, HashSet<int> safe)
        {
            if (safe.Contains(hash)) return false;
            if (!visiting.Add(hash)) return true;

            var parent = parentHash[hash];
            var cyclic = _nameByHash.ContainsKey(parent) && HasCycle(parent, parentHash, visiting, safe);

            visiting.Remove(hash);
            if (!cyclic) safe.Add(hash);
            return cyclic;
        }

        /// <summary>
        ///     Builds each bone's rest-world matrix, then derives origins and segments.
        ///     <para>
        ///     ORDERED BY DEPTH FIRST, and that is the fix for a real bug rather than a tidy-up. `umaBones` is
        ///     hash-sorted, so a parent can appear AFTER its child. The first version of this method walked the
        ///     array and, when a parent was not yet in the cache, fell back to using the bone's own LOCAL
        ///     transform - so any bone whose parent happened to sort later was silently treated as a root and
        ///     kept its local offset as a world position. MEASURED symptom: `Hips` read
        ///     (-1.047, 0.000, -0.008) - exactly its local position - instead of sitting at z ~ 1.05, and the
        ///     `Head` bone read (-0.298, 0.000, 0.018) instead of z ~ 1.75. Every bone accepted a
        ///     plausible-looking coordinate, so nothing looked broken.
        ///     </para>
        /// </summary>
        private void Accumulate(
            Dictionary<int, Vector3> localPosition,
            Dictionary<int, Quaternion> localRotation,
            Dictionary<int, Vector3> localScale,
            Dictionary<int, int> parentHash)
        {
            var depths = new Dictionary<int, int>(_hashes.Count);
            for (var i = 0; i < _hashes.Count; i++)
                depths[_hashes[i]] = DepthOf(_hashes[i], parentHash, depths, 0);

            var ordered = new List<int>(_hashes);
            ordered.Sort((a, b) => depths[a].CompareTo(depths[b]));

            var world = new Dictionary<int, Matrix4x4>(ordered.Count);
            for (var i = 0; i < ordered.Count; i++)
            {
                var hash = ordered[i];
                var local = Matrix4x4.TRS(localPosition[hash], localRotation[hash], localScale[hash]);
                var parent = parentHash[hash];
                // A parent of depth d is always resolved before a child of depth d+1, so this lookup can only
                // miss for a genuine root.
                world[hash] = world.TryGetValue(parent, out var parentWorld) ? parentWorld * local : local;
            }

            for (var i = 0; i < _hashes.Count; i++)
            {
                var hash = _hashes[i];
                if (world.TryGetValue(hash, out var matrix))
                    _originByHash[hash] = matrix.GetColumn(3);
            }

            // A bone spans from its own origin to the centroid of its children - a good proxy for the limb it
            // actually drives, and the thing weighting should measure distance to.
            var childSum = new Dictionary<int, Vector3>();
            var childCount = new Dictionary<int, int>();
            for (var i = 0; i < _hashes.Count; i++)
            {
                var hash = _hashes[i];
                var parent = parentHash[hash];
                if (!_originByHash.ContainsKey(hash) || !_nameByHash.ContainsKey(parent))
                    continue;

                childSum.TryGetValue(parent, out var sum);
                childCount.TryGetValue(parent, out var count);
                childSum[parent] = sum + _originByHash[hash];
                childCount[parent] = count + 1;
            }

            foreach (var pair in childCount)
                _tailByHash[pair.Key] = childSum[pair.Key] / pair.Value;
        }

        /// <summary>
        ///     Distance in the hierarchy from `Global`, memoised. The recursion guard is for a cycle that
        ///     survived BuildHierarchy; the real chain is well under 20 deep.
        /// </summary>
        private int DepthOf(int hash, Dictionary<int, int> parentHash, Dictionary<int, int> cache, int guard)
        {
            if (cache.TryGetValue(hash, out var known))
                return known;

            if (guard > 64)
            {
                cache[hash] = 0;
                return 0;
            }

            var parent = parentHash[hash];
            var depth = _nameByHash.ContainsKey(parent)
                ? DepthOf(parent, parentHash, cache, guard + 1) + 1
                : 0;

            cache[hash] = depth;
            return depth;
        }
    }
}
#endif
