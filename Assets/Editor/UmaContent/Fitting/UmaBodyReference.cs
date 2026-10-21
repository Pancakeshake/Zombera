#if UNITY_EDITOR
// UmaBodyReference.cs
// The race's BASE BODY as a queryable point set: every base-recipe slot's vertices, triangles and skin
// weights, unioned into one surface. This is the reference a fitted accessory is placed against and weighted
// from. Read entirely from assets - no play mode, no avatar, no generator, no scene.
//
// THE VERTICES ARE USED VERBATIM, AND THAT IS THE WHOLE POINT OF THIS FILE.
//
// The obvious-looking transform is WRONG and was caught by adversarial review plus measurement. A Unity
// bindpose maps object-space -> BONE-LOCAL space (Unity's own definition, spelled out at
// Assets/Editor/UmaExport/UmaRaceBodyExporter.cs:391 as `bones[i].worldToLocalMatrix * localToWorld`), so
//
//     sum( w_i * bindPoses[i].inverse * v )
//
// re-enters each vertex through its OWN bone's world frame. It is not a rest transform; it is linear blend
// skinning under the pose "every bone sits at its bind translation". MEASURED on this project's own content:
// per-slot error 0.52 - 2.02 m on all 9 male and all 9 female slots, producing a 3.6 x 2.8 x 3.9 m cloud in
// which the eyes land at z=3.73 while the head sits at z=2.21. Meanwhile `sum(w_i * v) == v` measured
// exactly 0.000000.
//
// The reason is structural, not numerical: every base slot already reports RootBoneName='Global', so the slot
// vertices ARE the bind-pose body, already expressed in ONE shared space. That is precisely why
// UmaAlignBindPosesStage can overwrite a garment's bindposes with the race's WITHOUT touching a single
// vertex. No per-vertex matrix math belongs here at all.
//
// THE BODY SPACE IS Z-UP. MEASURED union bounds: Center (0, 0, 1.00), Extents (0.78, 0.19, 1.00) - 2.0 m of
// HEIGHT on Z and 0.38 m of DEPTH on Y (head z=1.84, feet z=0.07). The 'Global' and 'Position' nodes carry
// the rotation that turns this into Unity's Y-up world at runtime, which is why nothing here is converted:
// a UMA slot wants exactly this space, so the whole fitter works in it and never touches Unity world space.
//
// TWO ACCESSOR TRAPS:
//  * Use `submeshes[i].getBaseTriangles()`, NOT `GetTriangles()`. The latter lazily allocates a
//    `NativeArray<int>` with `Allocator.Persistent` as a SIDE EFFECT (UMAMeshData.cs:43-49), so reading
//    triangles through it leaks a persistent allocation per slot per call.
//  * Weights live in `ManagedBonesPerVertex` (byte[]) + `ManagedBoneWeights` (BoneWeight1[]) laid out as
//    contiguous per-vertex runs (UMAMeshData.cs:409-417, documented at SlotDataAsset.cs:448-449). The legacy
//    `boneWeights` (UMABoneWeight[]) is a UMA 2.11 compatibility field that `RetrieveDataFromUnityMesh`
//    never fills (UMAMeshData.cs:114) - measured `boneWeights = 0` against `ManagedBoneWeights = 8714` on a
//    real slot. Reading the legacy field alone looks exactly like "this body has no weights at all", so the
//    legacy path here exists only as a fallback and says so when it is used.

using System.Collections.Generic;
using UMA;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The assembled reference body: vertices, triangles and variable-arity skin weights for a race,
    ///     in the race's own Z-up mesh space.
    /// </summary>
    public sealed class UmaBodyReference
    {
        private static readonly Dictionary<string, UmaBodyReference> Cache = new();

        /// <summary>Measured height of the male body along Z. Used only as a sanity gate, never as a fit target.</summary>
        private const float ReferenceHeightZ = 2.0f;

        private UmaBodyReference(string raceName)
        {
            RaceName = raceName;
        }

        public string RaceName { get; }

        /// <summary>All slots' vertices, concatenated. In Z-up Global space - already the bind-pose body.</summary>
        public Vector3[] Vertices { get; private set; } = System.Array.Empty<Vector3>();

        /// <summary>All slots' triangles, concatenated, with each slot's indices offset into <see cref="Vertices" />.</summary>
        public int[] Triangles { get; private set; } = System.Array.Empty<int>();

        /// <summary>Flat skin-weight storage: for vertex v, influences are [Offset[v], Offset[v] + Count[v]).</summary>
        public int[] InfluenceOffset { get; private set; } = System.Array.Empty<int>();

        public byte[] InfluenceCount { get; private set; } = System.Array.Empty<byte>();

        /// <summary>Bone name hash per flat influence, resolved through the slot's boneNameHashes.</summary>
        public int[] InfluenceBoneHash { get; private set; } = System.Array.Empty<int>();

        public float[] InfluenceWeight { get; private set; } = System.Array.Empty<float>();

        public Bounds Bounds { get; private set; }

        public int VertexCount => Vertices.Length;

        public int TriangleCount => Triangles.Length / 3;

        public int WeightedVertexCount { get; private set; }

        /// <summary>Bones that actually carry weight on this body - the vocabulary regions must match against.</summary>
        public HashSet<int> WeightedBoneHashes { get; } = new();

        public List<string> Diagnostics { get; } = new();

        public static void ClearCache() => Cache.Clear();

        /// <summary>Loads (and caches) the reference body for a race, or returns false with a reason.</summary>
        public static bool TryLoad(string raceName, out UmaBodyReference body, out string reason)
        {
            reason = null;

            if (Cache.TryGetValue(raceName, out body))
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

            var built = new UmaBodyReference(raceName);

            try
            {
                var recipe = new UMAData.UMARecipe();
                raceData.baseRaceRecipe.Load(recipe, UMAContextBase.Instance);

                if (!built.Assemble(recipe, out var assembleReason))
                {
                    reason = assembleReason;
                    return false;
                }
            }
            catch (System.Exception exception)
            {
                reason = "assembling the body for '" + raceName + "' threw: " +
                         exception.GetType().Name + ": " + exception.Message;
                return false;
            }

            if (!built.PassesBoundsGate(out var gateReason))
            {
                // A grossly wrong assembly is worth refusing rather than fitting against - the failure mode this
                // gate exists for produced a 3.6 x 2.8 x 3.9 m body and would otherwise fit accessories to it.
                reason = gateReason;
                return false;
            }

            Cache[raceName] = built;
            body = built;
            return true;
        }

        private bool Assemble(UMAData.UMARecipe recipe, out string reason)
        {
            reason = null;

            var slots = recipe.slotDataList;
            if (slots == null || slots.Length == 0)
            {
                reason = "race '" + RaceName + "' base recipe has no slots.";
                return false;
            }

            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var offsets = new List<int>();
            var counts = new List<byte>();
            var boneHashes = new List<int>();
            var weights = new List<float>();
            var usableSlots = 0;

            for (var s = 0; s < slots.Length; s++)
            {
                var entry = slots[s];
                var asset = entry != null ? entry.asset : null;
                var data = asset != null ? asset.meshData : null;

                // The female base recipe is measured at 30 entries of which 21 are NULL slots. Skipping these
                // silently is correct; counting them is how you tell "no slots" from "all slots empty".
                if (data == null || data.vertices == null || data.vertices.Length == 0)
                    continue;

                usableSlots++;
                var vertexBase = vertices.Count;
                var slotVertexCount = data.vertices.Length;
                vertices.AddRange(data.vertices);

                AppendInfluences(data, slotVertexCount, offsets, counts, boneHashes, weights);

                var slotTriangles = ReadTriangles(data);
                if (slotTriangles == null)
                {
                    Diagnostics.Add("slot '" + (asset.slotName ?? asset.name) + "' has no triangles.");
                    continue;
                }

                for (var t = 0; t < slotTriangles.Length; t++)
                {
                    var index = slotTriangles[t];
                    if (index < 0 || index >= slotVertexCount)
                    {
                        Diagnostics.Add("slot '" + (asset.slotName ?? asset.name) + "' has an out-of-range " +
                                        "triangle index " + index + " (vertexCount " + slotVertexCount + ").");
                        continue;
                    }

                    triangles.Add(index + vertexBase);
                }
            }

            if (usableSlots == 0 || vertices.Count == 0)
            {
                reason = "race '" + RaceName + "' base recipe yielded no usable slot geometry (" +
                         slots.Length + " slot entries).";
                return false;
            }

            Vertices = vertices.ToArray();
            Triangles = triangles.ToArray();
            InfluenceOffset = offsets.ToArray();
            InfluenceCount = counts.ToArray();
            InfluenceBoneHash = boneHashes.ToArray();
            InfluenceWeight = weights.ToArray();

            ComputeBounds();
            CountWeighted();

            Diagnostics.Add("slots=" + usableSlots + " of " + slots.Length +
                            " verts=" + Vertices.Length + " tris=" + TriangleCount +
                            " influences=" + InfluenceWeight.Length +
                            " weightedBones=" + WeightedBoneHashes.Count);
            return true;
        }

        /// <summary>
        ///     Reads one slot's triangles through the non-allocating accessor. Every submesh is concatenated:
        ///     the fitter only ever needs "the surface", never material boundaries.
        /// </summary>
        private static int[] ReadTriangles(UMAMeshData data)
        {
            if (data.submeshes == null || data.submeshes.Length == 0)
                return null;

            List<int> combined = null;
            var total = 0;

            for (var i = 0; i < data.submeshes.Length; i++)
            {
                // getBaseTriangles() and NOT GetTriangles(): see the header - the latter allocates a
                // Persistent NativeArray as a side effect of being read.
                var tris = data.submeshes[i].getBaseTriangles();
                if (tris == null || tris.Length == 0)
                    continue;

                combined ??= new List<int>();
                combined.AddRange(tris);
                total += tris.Length;
            }

            return total == 0 ? null : combined.ToArray();
        }

        /// <summary>
        ///     Flattens one slot's per-vertex weights into the run layout, preferring the modern managed arrays
        ///     and falling back to the legacy UMABoneWeight array only when they are absent.
        /// </summary>
        private void AppendInfluences(
            UMAMeshData data,
            int slotVertexCount,
            List<int> offsets,
            List<byte> counts,
            List<int> boneHashes,
            List<float> weights)
        {
            var hashes = data.boneNameHashes;
            var modern = data.ManagedBonesPerVertex != null && data.ManagedBoneWeights != null &&
                         data.ManagedBonesPerVertex.Length >= slotVertexCount &&
                         data.ManagedBoneWeights.Length > 0;

            if (!modern && data.boneWeights != null && data.boneWeights.Length >= slotVertexCount)
            {
                Diagnostics.Add("slot used the LEGACY boneWeights array (no ManagedBoneWeights); " +
                                "values are converted on read.");
            }

            if (!modern && (data.boneWeights == null || data.boneWeights.Length < slotVertexCount))
            {
                Diagnostics.Add("slot '" + (data.SlotName ?? "(unnamed)") + "' has NO readable weights (" +
                                slotVertexCount + " vertices); they will be unweighted.");
            }

            if (hashes == null)
            {
                Diagnostics.Add("slot '" + (data.SlotName ?? "(unnamed)") +
                                "' has no boneNameHashes, so its weights cannot be resolved to bones.");
                hashes = System.Array.Empty<int>();
            }

            var flatIndex = 0;

            for (var v = 0; v < slotVertexCount; v++)
            {
                var start = boneHashes.Count;
                var count = 0;

                if (modern)
                {
                    var influences = data.ManagedBonesPerVertex[v];
                    for (var i = 0; i < influences; i++)
                    {
                        if (flatIndex >= data.ManagedBoneWeights.Length)
                            break;

                        var weight = data.ManagedBoneWeights[flatIndex];
                        flatIndex++;

                        if (AppendInfluence(weight.boneIndex, weight.weight, hashes, boneHashes, weights,
                                data.SlotName))
                            count++;
                    }
                }
                else if (data.boneWeights != null && v < data.boneWeights.Length)
                {
                    var legacy = data.boneWeights[v];
                    if (AppendInfluence(legacy.boneIndex0, legacy.weight0, hashes, boneHashes, weights, data.SlotName)) count++;
                    if (AppendInfluence(legacy.boneIndex1, legacy.weight1, hashes, boneHashes, weights, data.SlotName)) count++;
                    if (AppendInfluence(legacy.boneIndex2, legacy.weight2, hashes, boneHashes, weights, data.SlotName)) count++;
                    if (AppendInfluence(legacy.boneIndex3, legacy.weight3, hashes, boneHashes, weights, data.SlotName)) count++;
                }

                offsets.Add(start);
                counts.Add((byte)Mathf.Min(count, 255));
            }
        }

        /// <summary>Appends one influence, translating the slot-local bone index to a bone name hash.</summary>
        private bool AppendInfluence(
            int boneIndex, float weight, int[] hashes, List<int> boneHashes, List<float> weights, string slotName)
        {
            if (weight <= 0f)
                return false;

            if (boneIndex < 0 || boneIndex >= hashes.Length)
            {
                Diagnostics.Add("slot '" + (slotName ?? "(unnamed)") + "' weight references bone index " +
                                boneIndex + " but boneNameHashes has " + hashes.Length + " entries; dropped.");
                return false;
            }

            boneHashes.Add(hashes[boneIndex]);
            weights.Add(weight);
            WeightedBoneHashes.Add(hashes[boneIndex]);
            return true;
        }

        private void ComputeBounds()
        {
            if (Vertices.Length == 0)
            {
                Bounds = new Bounds(Vector3.zero, Vector3.zero);
                return;
            }

            var min = Vertices[0];
            var max = Vertices[0];
            for (var i = 1; i < Vertices.Length; i++)
            {
                var v = Vertices[i];
                if (v.x < min.x) min.x = v.x;
                if (v.y < min.y) min.y = v.y;
                if (v.z < min.z) min.z = v.z;
                if (v.x > max.x) max.x = v.x;
                if (v.y > max.y) max.y = v.y;
                if (v.z > max.z) max.z = v.z;
            }

            Bounds = new Bounds((min + max) * 0.5f, max - min);
        }

        private void CountWeighted()
        {
            var weighted = 0;
            for (var v = 0; v < InfluenceCount.Length; v++)
                if (InfluenceCount[v] > 0)
                    weighted++;

            WeightedVertexCount = weighted;
        }

        /// <summary>
        ///     Refuses an assembly whose bounds are not a human being. Deliberately loose - this catches the
        ///     class of error that produced a 3.6 x 2.8 x 3.9 m body, not a race that is a few cm off.
        /// </summary>
        private bool PassesBoundsGate(out string reason)
        {
            reason = null;

            var size = Bounds.size;
            var height = size.z; // Z-UP: see the file header.

            if (height < 1.5f || height > 2.5f)
            {
                reason = "reference body for '" + RaceName + "' measures " + height.ToString("F3") +
                         " m along Z but a UMA human is about " + ReferenceHeightZ.ToString("F1") +
                         " m. Bounds center=" + Format(Bounds.center) + " size=" + Format(size) +
                         ". The assembly is wrong, so nothing is fitted against it.";
                return false;
            }

            var widest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
            if (widest > 3f)
            {
                reason = "reference body for '" + RaceName + "' spans " + widest.ToString("F3") +
                         " m on its widest axis (expected under 3 m). size=" + Format(size) + ".";
                return false;
            }

            return true;
        }

        /// <summary>One line describing the assembly, for job details and tests.</summary>
        public string Describe() =>
            RaceName + ": verts=" + Vertices.Length + " tris=" + TriangleCount +
            " weighted=" + WeightedVertexCount + "/" + VertexCount +
            " weightedBones=" + WeightedBoneHashes.Count +
            " center=" + Format(Bounds.center) + " size=" + Format(Bounds.size);

        private static string Format(Vector3 value) =>
            "(" + value.x.ToString("F3") + ", " + value.y.ToString("F3") + ", " + value.z.ToString("F3") + ")";
    }
}
#endif
