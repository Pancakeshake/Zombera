#if UNITY_EDITOR
// WorldProbeCatalog.RiverClip.cs
// Answers "is the river's water actually above the ground?" for the LIVE water meshes.
//
// WHY THIS EXISTS. The rendered river was measured as 13.4% buried under the terrain, worst 13.63 m, and that single
// number is unreadable on its own: the carve DELIBERATELY conceals the ribbon's outer band under rising ground so the
// water's edge hides instead of ending in a visible lip, so edge burial is the design working. Only burial at the
// ribbon's CENTRE is a defect, because that is where water is supposed to be visible.
//
// The ribbon's surface is emitted first, as triples per sample - u=0 (left edge), u=0.5 (centre), u=1 (right edge) - so
// a vertex's index modulo three IS its lane, and the two cases separate cleanly. Measured on seed 1 before this probe
// existed: left 19.8% buried, centre 0.1%, right 20.0%. A future regression that buries the CENTRE is the thing to
// catch, and it is invisible in the aggregate.
//
// DELIBERATELY DEPENDENCY-FREE. The editor assembly does not reference Zombera.World.Water, and adding a reference so a
// diagnostic can name a water type would be the wrong trade - the same reasoning that keeps WorldRiverCourseSampler
// spline-free. Hosts are found by NAME ("River_...") and everything else is plain UnityEngine.

using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RiverClipProbe = "river-clip";

        private static EditorJobResult RunRiverClip(int sampleBudget)
        {
            // The budget is the catalog's (500000), not a local cap: vertices are read EXHAUSTIVELY because a "worst
            // burial" figure that samples is a lie. This probe first sampled every twenty-first triple and reported a
            // worst edge burial of 4.44 m against the 13.63 m an exhaustive pass had already measured - the worst case
            // here is a RARE OUTLIER, which is exactly what striding steps over. When the budget runs out the sampler
            // says so and the report carries it, so a partial scan can never read as a clean one.
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var filters = Object.FindObjectsByType<MeshFilter>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            var rivers = 0;
            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null || filter.sharedMesh == null)
                    continue;
                if (!filter.gameObject.name.StartsWith("River_", System.StringComparison.Ordinal))
                    continue;
                rivers++;
                AppendRiverClip(builder, sampler, filter.transform, filter);
            }

            if (rivers == 0)
                builder.AppendLine(
                    "no 'River_' meshes are present; run a build that reaches BuildWaterSurfaces before probing");
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     Counts surface vertices sitting BELOW the terrain, split by lane, plus where the worst centre burial is so
        ///     a real clip can be located in the world.
        /// </summary>
        private static void AppendRiverClip(
            StringBuilder builder, TerrainGridSampler sampler, Transform host, MeshFilter filter)
        {
            var renderer = host.GetComponent<MeshRenderer>();
            var material = renderer != null ? renderer.sharedMaterial : null;
            var mesh = filter.sharedMesh;
            var vertices = mesh.vertices;
            if (vertices.Length < 3)
                return;

            // STEP BY WHOLE TRIPLES, then take all three lanes of each, with NO stride. Stepping by a multiple of three
            // in VERTEX indices looks equivalent and is not: any stride divisible by 3 lands on v % 3 == 0 forever, so
            // the centre and right lanes sample nothing and the probe reports a confident, entirely false 0%.
            var buried = new int[3];
            var total = new int[3];
            var worst = new float[3];
            var worstXZ = new Vector3[3];
            for (var s = 0; s < vertices.Length / 3; s++)
            {
                for (var lane = 0; lane < 3; lane++)
                {
                    var v = s * 3 + lane;
                    if (v >= vertices.Length)
                        break;

                    var world = host.TransformPoint(vertices[v]);
                    if (!sampler.TrySampleHeight(world.x, world.z, out var groundY))
                        continue;

                    total[lane]++;
                    var above = world.y - groundY;
                    if (above >= 0f)
                        continue;

                    buried[lane]++;
                    if (-above <= worst[lane])
                        continue;
                    worst[lane] = -above;
                    worstXZ[lane] = world;
                }
            }

            builder.AppendLine("'" + host.name + "' verts=" + vertices.Length +
                               " material=" + (material != null ? material.name : "NULL"));
            AppendLane(builder, "LEFT edge ", 0, buried, total, worst, worstXZ);
            AppendLane(builder, "CENTRE    ", 1, buried, total, worst, worstXZ);
            AppendLane(builder, "RIGHT edge", 2, buried, total, worst, worstXZ);
            builder.AppendLine(
                "  the EDGE lanes are concealment by design; only CENTRE burial is a clip, because that is open water");
        }

        private static void AppendLane(
            StringBuilder builder, string name, int lane,
            int[] buried, int[] total, float[] worst, Vector3[] worstXZ)
        {
            var percent = total[lane] > 0 ? 100f * buried[lane] / total[lane] : 0f;
            builder.Append("  ").Append(name).Append(" buried=").Append(buried[lane]).Append('/').Append(total[lane])
                .Append(" (").Append(percent.ToString("F1")).Append("%) worst=")
                .Append(worst[lane].ToString("F2")).Append('m');
            if (buried[lane] > 0)
                builder.Append(" at ").Append(worstXZ[lane].x.ToString("F0")).Append(',')
                    .Append(worstXZ[lane].z.ToString("F0"));
            builder.Append('\n');
        }
    }
}
#endif
