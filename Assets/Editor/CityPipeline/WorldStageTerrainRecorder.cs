#if UNITY_EDITOR
// WorldStageTerrainRecorder.cs
// Answers "WHICH STAGE moved the ground?" - the one question a before/after pair of snapshots cannot, because a final
// heightmap has no memory of what wrote it.
//
// WHY THIS EXISTS. Road meshes are built at stage 17, but terrain keeps being written at 19, 20, 21, 22 and 39. A mesh
// built from terrain that later moves is correct only by luck, and the symptom is exactly what a road clipping report
// looks like: a few hundred corners buried, scattered, with no obvious geometric pattern. Hunting that by inspecting
// one writer at a time costs a full world build per guess; this costs one build in total and names the stage.
//
// IT READS THE LIVE TERRAIN, NOT THE FIELD. The pipeline edits a LandformField and bakes it into TerrainData at
// specific points, and the thing the road mesh is actually built against is the BAKED TERRAIN. Recording the field
// instead would report stage 8 as the author of every change and miss the bake entirely.
//
// ARMED EXPLICITLY, OFF BY DEFAULT. Sampling costs a Terrain.SampleHeight per point per stage boundary; a world build
// already runs long enough that silently adding that to every run would be rude. Turn it on, read the report, turn it
// off.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Records how the BAKED terrain height under road meshes changes, stage boundary by stage boundary.</summary>
    public static class WorldStageTerrainRecorder
    {
        private const int MaxSamplePoints = 4000;

        private static readonly List<Vector3> Points = new(MaxSamplePoints);
        private static readonly List<float> Baseline = new(MaxSamplePoints);
        private static readonly StringBuilder Log = new();
        private static bool _armed;
        private static int _samplesTaken;

        public static bool IsArmed => _armed;

        /// <summary>
        ///     Captures the sample set and its baseline heights from the CURRENT road meshes, then records a delta at
        ///     every later stage boundary until <see cref="Disarm" />.
        /// </summary>
        /// <remarks>
        ///     Samples the road CENTRES, not the corners: a corridor that has been raised is raised at its middle too,
        ///     and the centre is the one position whose intended clearance is a known constant, which makes a positive
        ///     change unambiguous evidence that the ground moved rather than that the mesh was built low.
        /// </remarks>
        public static string Arm()
        {
            Points.Clear();
            Baseline.Clear();
            Log.Clear();
            _samplesTaken = 0;

            var filters = Object.FindObjectsByType<MeshFilter>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var f = 0; f < filters.Length && Points.Count < MaxSamplePoints; f++)
            {
                var filter = filters[f];
                if (filter == null || filter.sharedMesh == null)
                    continue;
                if (!IsRoadSurfaceObject(filter.gameObject))
                    continue;

                var vertices = filter.sharedMesh.vertices;
                for (var v = 0; v + 1 < vertices.Length && Points.Count < MaxSamplePoints; v += 2)
                {
                    var a = filter.transform.TransformPoint(vertices[v]);
                    var b = filter.transform.TransformPoint(vertices[v + 1]);
                    Points.Add((a + b) * 0.5f);
                }
            }

            if (Points.Count == 0)
                return "arm FAILED: no road surface meshes in the scene (build to BuildEasyRoadsMeshes first).";

            for (var i = 0; i < Points.Count; i++)
                Baseline.Add(SampleGround(Points[i]));

            _armed = true;
            Log.AppendLine("samplePoints=" + Points.Count);
            return "armed on " + Points.Count + " road-centre points; a delta is recorded after every stage.";
        }

        public static void Disarm()
        {
            if (!_armed)
                return;

            _armed = false;
            WriteReport();
        }

        /// <summary>Records one stage boundary. Called after each stage completes.</summary>
        public static void RecordStage(string stageIdOrName)
        {
            if (!_armed || Points.Count == 0)
                return;

            var raised = 0;
            var lowered = 0;
            var worstRise = 0f;
            var worstDrop = 0f;
            var worstRiseAt = Vector3.zero;
            for (var i = 0; i < Points.Count; i++)
            {
                var now = SampleGround(Points[i]);
                var delta = now - Baseline[i];
                if (delta > 0.001f)
                {
                    raised++;
                    if (delta > worstRise)
                    {
                        worstRise = delta;
                        worstRiseAt = Points[i];
                    }
                }
                else if (delta < -0.001f)
                {
                    lowered++;
                    if (-delta > worstDrop) worstDrop = -delta;
                }
            }

            _samplesTaken += Points.Count;
            Log.Append(stageIdOrName)
                .Append("  raised=").Append(raised).Append('/').Append(Points.Count)
                .Append(" lowered=").Append(lowered)
                .Append(" worstRise=").Append(worstRise.ToString("F2")).Append('m');
            if (worstRise > 0.001f)
                Log.Append(" at ").Append(worstRiseAt.x.ToString("F0")).Append(',')
                    .Append(worstRiseAt.z.ToString("F0"));
            Log.Append(" worstDrop=").Append(worstDrop.ToString("F2")).Append('m');
            Log.AppendLine();
        }

        private static bool IsRoadSurfaceObject(GameObject go)
        {
            if (go.name.StartsWith("Road_", System.StringComparison.Ordinal))
                return true;

            for (var t = go.transform.parent; t != null; t = t.parent)
            {
                if (string.Equals(t.name, "Asphalt", System.StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>Baked terrain height at a world XZ, or NaN when no terrain covers it.</summary>
        private static float SampleGround(Vector3 world)
        {
            var terrains = Terrain.activeTerrains;
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null)
                    continue;

                var position = terrain.transform.position;
                var size = terrain.terrainData.size;
                if (world.x < position.x || world.z < position.z ||
                    world.x > position.x + size.x || world.z > position.z + size.z)
                    continue;

                return terrain.SampleHeight(new Vector3(world.x, 0f, world.z)) + position.y;
            }

            return float.NaN;
        }

        private static void WriteReport()
        {
            try
            {
                var root = Directory.GetParent(Application.dataPath);
                var directory = Path.Combine(root != null ? root.FullName : Application.dataPath, "artifacts", "probes");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "stage-terrain-movement.txt");
                var builder = new StringBuilder();
                builder.AppendLine("probe=stage-terrain-movement");
                builder.AppendLine("samplesTaken=" + _samplesTaken);
                builder.AppendLine("--- built terrain height under road centres, per stage boundary ---");
                builder.AppendLine("(baseline is the terrain as it stood when armed; a RAISE after");
                builder.AppendLine(" BuildEasyRoadsMeshes is ground moving under an already-built mesh)");
                builder.AppendLine(Log.ToString());
                File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
                Debug.Log("[WorldStageTerrainRecorder] report -> " + path);
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[WorldStageTerrainRecorder] could not write report: " + exception.Message);
            }
        }
    }
}
#endif
