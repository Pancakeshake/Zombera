#if UNITY_EDITOR
// WorldProbeCatalog.RoadSurface.cs
// Answers "does the road surface actually SIT on the terrain?" for the LIVE road meshes.
//
// WHY THIS EXISTS. Road strips are built by RoadMeshBuilder.BuildStripMeshWithHeightSampler, which samples the height
// ONCE per centreline station and gives BOTH cross-section corners that same Y:
//
//     var y = sampleHeight(p);                                  // p is the CENTRELINE point
//     innerV = new Vector3(p.x - right.x * half, y, p.y - right.z * half);
//     outerV = new Vector3(p.x + right.x * half, y, p.y + right.z * half);
//
// So the strip is FLAT across its width while the ground under it is not. On a cambered or cross-sloped corridor the
// terrain rises above the flat strip on one side and the asphalt sinks into it - the clipping the eye sees. The mesh is
// therefore exact on the centreline and progressively wrong toward the edges, and the fix has to be chosen against the
// size of that error, not against a screenshot.
//
// THE LANE SPLIT IS THE WHOLE POINT. Both strip builders emit corners in PAIRS - index i*2 is one side, i*2 + 1 the
// other - and both corners of a pair carry the SAME y (the centreline sample). So "share a Y with your pair" IS the
// centreline height, and alternating pairs walk the two edges. Reporting one aggregate burial number would let a road
// that is buried 100% along one edge read as "roughly half fine"; separating LEFT from RIGHT turns that into a
// direction, which is what tells cross-slope from a plain lift shortfall.
//
// THIS PROBE NEVER TOUCHES THE MESH. TerrainGridSampler does all sampling, so the budget is enforced inside every
// sample and a partial scan reports itself as partial rather than as clean.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RoadSurfaceProbe = "road-surface";

        /// <summary>Per-lane burial accounting, so a bad side cannot hide behind a good one.</summary>
        private struct RoadLane
        {
            public int Total;
            public int Buried;
            public float WorstBurial;
            public float SumClearance;
            public Vector3 WorstAt;

            public void Observe(float clearance, Vector3 world)
            {
                Total++;
                SumClearance += clearance;
                if (clearance >= 0f)
                    return;

                Buried++;
                if (-clearance <= WorstBurial)
                    return;

                WorstBurial = -clearance;
                WorstAt = world;
            }
        }

        private static EditorJobResult RunRoadSurface(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var filters = Object.FindObjectsByType<MeshFilter>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var meshes = 0;
            var left = default(RoadLane);
            var right = default(RoadLane);

            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null)
                    continue;
                if (!IsRoadSurfaceObject(filter.gameObject))
                    continue;

                meshes++;
                AppendDeskew(builder, sampler, filter, ref left, ref right);
            }

            AppendSummary(builder, meshes, left, right);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     The procedural road surfaces live under the road network root's Asphalt folder, and the prefab-road
        ///     builder names its strip objects <c>Road_&lt;id&gt;</c>. Both are matched by name so this probe stays
        ///     dependency-free, exactly like the river probes.
        /// </summary>
        private static bool IsRoadSurfaceObject(GameObject go)
        {
            var name = go.name;
            if (name.StartsWith("Road_", System.StringComparison.Ordinal))
                return true;

            for (var t = go.transform.parent; t != null; t = t.parent)
            {
                if (string.Equals(t.name, "Asphalt", System.StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Walks corner pairs and samples BOTH corners, so lane A is consistently one side of the strip and lane B
        ///     the other. Sampling only the first corner of each pair would instead alternate along the strip and
        ///     average the two sides together - which is exactly the aggregate that hides a one-sided clip.
        /// </summary>
        private static void AppendDeskew(
            StringBuilder builder, TerrainGridSampler sampler, MeshFilter filter,
            ref RoadLane left, ref RoadLane right)
        {
            var vertices = filter.sharedMesh.vertices;
            if (vertices.Length < 4)
                return;

            var host = filter.transform;
            var pairs = vertices.Length / 2;
            var laneA = left;
            var laneB = right;

            for (var pair = 0; pair < pairs; pair++)
            {
                var index = pair * 2;
                if (index + 1 >= vertices.Length)
                    break;

                var a = host.TransformPoint(vertices[index]);
                if (sampler.TrySampleHeight(a.x, a.z, out var groundA))
                    laneA.Observe(a.y - groundA, a);

                var b = host.TransformPoint(vertices[index + 1]);
                if (sampler.TrySampleHeight(b.x, b.z, out var groundB))
                    laneB.Observe(b.y - groundB, b);
            }

            left = laneA;
            right = laneB;
            if (laneA.Total + laneB.Total == 0)
                builder.AppendLine("  '" + host.name + "' verts=" + vertices.Length + " - NO SAMPLE LANDED ON TERRAIN");
        }

        private static void AppendSummary(
            StringBuilder builder, int meshes, in RoadLane left, in RoadLane right)
        {
            if (meshes == 0)
            {
                builder.AppendLine(
                    "no road surface meshes found; run a build that reaches BuildEasyRoadsMeshes before probing");
                return;
            }

            builder.AppendLine("road surface meshes=" + meshes +
                               "  (corners are emitted in PAIRS, one per side of the carriageway)");
            AppendLane(builder, "EDGE A (pair+0)", left);
            AppendLane(builder, "EDGE B (pair+1)", right);

            var total = left.Total + right.Total;
            var buried = left.Buried + right.Buried;
            var share = total > 0 ? 100f * buried / total : 0f;
            builder.AppendLine("  COMBINED buried=" + buried + "/" + total + " (" + share.ToString("F1") + "%)");
            builder.AppendLine(
                "  a strip is FLAT across its width - both corners take the height sampled at the CENTRELINE - so " +
                "the mesh is exact at the centre and was historically wrong toward an edge. A large A/B asymmetry " +
                "means cross-slope; symmetric burial means the whole deck sits low. Per-corner ground clamping now " +
                "raises each corner to its OWN ground, so any remainder is ground that moved after the mesh was built.");
        }

        private static void AppendLane(StringBuilder builder, string name, in RoadLane lane)
        {
            if (lane.Total == 0)
            {
                builder.Append("  ").Append(name).Append(" no samples\n");
                return;
            }

            var share = 100f * lane.Buried / lane.Total;
            var mean = lane.SumClearance / lane.Total;
            builder.Append("  ").Append(name)
                .Append(" buried=").Append(lane.Buried).Append('/').Append(lane.Total)
                .Append(" (").Append(share.ToString("F1")).Append("%)")
                .Append(" worst=").Append(lane.WorstBurial.ToString("F2")).Append('m')
                .Append(" meanClearance=").Append(mean.ToString("F3")).Append('m');
            if (lane.Buried > 0)
                builder.Append(" at ").Append(lane.WorstAt.x.ToString("F0")).Append(',')
                    .Append(lane.WorstAt.z.ToString("F0"));
            builder.Append('\n');
        }
    }
}
#endif
