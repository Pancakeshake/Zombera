#if UNITY_EDITOR
// SplineReferenceDump.cs
// Reads every reference spline a human has drawn in the bench scene and reports, for each one, its
// world-space knots, its fitted arc (centre + radius), and that arc's distance from the road
// centreline in the matching direction. The splines are ground truth for where the sidewalk should
// run, so the useful number is "how far is this curve from the road centre, and is it the road edge
// or the lot line".
//
// Queued through EditorJobQueue; writes artifacts/junction-probe/spline-reference.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Splines;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Dumps reference splines and their fitted arcs.</summary>
    public static class SplineReferenceDump
    {
        private const string OutRelative = "artifacts/junction-probe/spline-reference.txt";

        public static string Queue() => EditorJobQueue.TryBegin("spline reference dump", Run, out var error)
            ? "QUEUED -> " + OutRelative
            : "REFUSED: " + error;

        [MenuItem("Tools/World/Dump Spline Reference", priority = 80)]
        private static void Menu() => Debug.Log("[SplineReferenceDump] " + Queue());

        private static EditorJobResult Run()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(CityJunctionBench.ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                return EditorJobResult.Failure("bench scene not loaded");

            var sb = new StringBuilder();
            sb.AppendLine("REFERENCE SPLINES in the bench scene");

            var roads = ResolveRoads(scene);
            var mesh = CollectMeshSamples(scene);
            sb.AppendLine("road polylines available = " + (roads?.Count ?? 0));
            sb.AppendLine("sidewalk mesh samples    = " + mesh.Sidewalk.Count +
                          ", asphalt mesh samples = " + mesh.Asphalt.Count);
            sb.AppendLine();

            var containers = 0;
            foreach (var root in scene.GetRootGameObjects())
                AppendContainers(sb, root.transform, roads, mesh, ref containers);

            if (containers == 0)
                sb.AppendLine("no SplineContainer found");

            var path = Path.Combine(Directory.GetCurrentDirectory(), OutRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, sb.ToString());
            return EditorJobResult.Success("wrote " + OutRelative);
        }

        /// <summary>
        ///     The built road centrelines, taken from the builder that generated them. Without these the
        ///     splines can only be described in absolute coordinates, which does not say whether a curve is
        ///     on the curb or 30 m out in a field.
        /// </summary>
        private static IReadOnlyList<RoadPolyline> ResolveRoads(UnityEngine.SceneManagement.Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var builder = root.GetComponentInChildren<CityPrefabRoadNetworkBuilder>(true);
                if (builder != null)
                    return builder.CachedPolylines;
            }

            return null;
        }

        private static void AppendContainers(StringBuilder sb, Transform transform,
            IReadOnlyList<RoadPolyline> roads, MeshSamples mesh, ref int containers)
        {
            var container = transform.GetComponent<SplineContainer>();
            if (container != null)
            {
                containers++;
                AppendContainer(sb, transform, container, roads, mesh);
            }

            for (var i = 0; i < transform.childCount; i++)
                AppendContainers(sb, transform.GetChild(i), roads, mesh, ref containers);
        }

        private static void AppendContainer(StringBuilder sb, Transform owner,
            SplineContainer container, IReadOnlyList<RoadPolyline> roads, MeshSamples mesh)
        {
            sb.AppendLine("=== '" + owner.name + "' origin (" + F(owner.position.x) + ", " + F(owner.position.z) +
                          ")  splines=" + container.Splines.Count + " ===");

            for (var s = 0; s < container.Splines.Count; s++)
            {
                var spline = container.Splines[s];
                if (spline == null || spline.Count == 0)
                    continue;

                sb.AppendLine("  spline " + s + "  knots=" + spline.Count);
                var world = new List<Vector2>(spline.Count);
                for (var k = 0; k < spline.Count; k++)
                {
                    var p = owner.position + (Vector3)spline[k].Position;
                    world.Add(new Vector2(p.x, p.z));
                    sb.AppendLine("    [" + k.ToString("D2", CultureInfo.InvariantCulture) + "] (" +
                                  F(p.x).PadLeft(11) + ", " + F(p.z).PadLeft(11) + ")");
                }

                AppendFittedArc(sb, world);
                AppendRoadDistance(sb, world, roads);
                AppendMeshOffsets(sb, world, mesh);
            }

            sb.AppendLine();
        }

        /// <summary>
        ///     Distance from each spline knot to the nearest vertex of the BUILT sidewalk and the built
        ///     asphalt. This is the number that answers "how far off is the band from where the reference
        ///     says it goes", separately for the two edges, and it needs no assumption about radii.
        /// </summary>
        /// <remarks>
        ///     The two are expected to differ by roughly the kerb-to-edge distance. If the sidewalk offset
        ///     is large the band is not under the spline; if the sidewalk offset is small but the asphalt
        ///     offset is also small, the band is sitting ON the carriageway instead of beside it.
        /// </remarks>
        private static void AppendMeshOffsets(StringBuilder sb, List<Vector2> world, MeshSamples mesh)
        {
            if (mesh == null || mesh.Sidewalk.Count == 0)
            {
                sb.AppendLine("    mesh offsets  : (no sidewalk mesh found)");
                return;
            }

            var sideMin = float.MaxValue;
            var sideSum = 0f;
            var sideMax = 0f;
            var roadMin = float.MaxValue;
            var roadSum = 0f;
            var roadMax = 0f;

            for (var i = 0; i < world.Count; i++)
            {
                var toSidewalk = mesh.Nearest(mesh.Sidewalk, world[i]);
                var toAsphalt = mesh.Nearest(mesh.Asphalt, world[i]);
                sideSum += toSidewalk;
                roadSum += toAsphalt;
                if (toSidewalk < sideMin)
                    sideMin = toSidewalk;
                if (toSidewalk > sideMax)
                    sideMax = toSidewalk;
                if (toAsphalt < roadMin)
                    roadMin = toAsphalt;
                if (toAsphalt > roadMax)
                    roadMax = toAsphalt;
            }

            var count = world.Count;
            sb.AppendLine("    sidewalk offset : min " + F(sideMin) + "  mean " + F(sideSum / count) +
                          "  max " + F(sideMax) + "   (0 = the band is under this curve)");
            sb.AppendLine("    asphalt  offset : min " + F(roadMin) + "  mean " + F(roadSum / count) +
                          "  max " + F(roadMax));
        }

        /// <summary>Vertex samples of the built sidewalk and asphalt meshes.</summary>
        private sealed class MeshSamples
        {
            public readonly List<Vector2> Sidewalk = new();
            public readonly List<Vector2> Asphalt = new();

            public float Nearest(List<Vector2> samples, Vector2 point)
            {
                var best = float.MaxValue;
                for (var i = 0; i < samples.Count; i++)
                {
                    var distance = (samples[i] - point).sqrMagnitude;
                    if (distance < best)
                        best = distance;
                }

                return best < float.MaxValue ? Mathf.Sqrt(best) : float.MaxValue;
            }
        }

        private static MeshSamples CollectMeshSamples(UnityEngine.SceneManagement.Scene scene)
        {
            var samples = new MeshSamples();
            foreach (var root in scene.GetRootGameObjects())
            {
                var sidewalks = FindDeep(root.transform, ProceduralRoadNetworkNames.Sidewalks);
                if (sidewalks != null)
                    Collect(sidewalks, samples.Sidewalk);

                var asphalt = FindDeep(root.transform, ProceduralRoadNetworkNames.Asphalt);
                if (asphalt != null)
                    Collect(asphalt, samples.Asphalt);
            }

            return samples;
        }

        private static void Collect(Transform folder, List<Vector2> into)
        {
            for (var c = 0; c < folder.childCount; c++)
            {
                var child = folder.GetChild(c);
                var filter = child.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                    continue;

                var verts = filter.sharedMesh.vertices;
                var localToWorld = child.localToWorldMatrix;
                for (var v = 0; v < verts.Length; v++)
                {
                    var world = localToWorld.MultiplyPoint3x4(verts[v]);
                    into.Add(new Vector2(world.x, world.z));
                }
            }
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            if (parent.name == name)
                return parent;
            for (var i = 0; i < parent.childCount; i++)
            {
                var hit = FindDeep(parent.GetChild(i), name);
                if (hit != null)
                    return hit;
            }

            return null;
        }

        /// <summary>
        ///     Distance from each knot to the nearest road centreline, which is the measurement that says
        ///     what the curve actually IS. The bench ring's centrelines sit at +/-216 with a 28 m corner
        ///     radius, so a curb (road edge) reads 5.0, a lot line reads 7.4, and anything well outside that
        ///     band is not tracing the sidewalk at all.
        /// </summary>
        private static void AppendRoadDistance(StringBuilder sb, List<Vector2> world,
            IReadOnlyList<RoadPolyline> roads)
        {
            if (roads == null || roads.Count == 0)
            {
                sb.AppendLine("    road distance : (no cached road polylines available)");
                return;
            }

            var min = float.MaxValue;
            var max = 0f;
            var sum = 0f;
            for (var i = 0; i < world.Count; i++)
            {
                var distance = NearestRoadDistance(world[i], roads);
                if (distance < min)
                    min = distance;
                if (distance > max)
                    max = distance;
                sum += distance;
            }

            sb.AppendLine("    road distance : min " + F(min) + "  mean " + F(sum / world.Count) +
                          "  max " + F(max) + "   (curb 5.0, lot line 7.4)");
        }

        private static float NearestRoadDistance(Vector2 point, IReadOnlyList<RoadPolyline> roads)
        {
            var best = float.MaxValue;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                for (var p = 0; p < road.pointsXZ.Count - 1; p++)
                {
                    var a = road.pointsXZ[p];
                    var b = road.pointsXZ[p + 1];
                    var delta = b - a;
                    var lenSq = delta.sqrMagnitude;
                    var t = lenSq > 0.000001f ? Mathf.Clamp01(Vector2.Dot(point - a, delta) / lenSq) : 0f;
                    var distance = Vector2.Distance(point, a + delta * t);
                    if (distance < best)
                        best = distance;
                }
            }

            return best;
        }

        /// <summary>
        ///     Fits a circle to the best contiguous run of knots, then reports the implied distance from
        ///     the city's arterial centreline. On the bench the ring centreline sits at +/-216 on each axis
        ///     with a 28 m corner radius, so a curve on the ROAD EDGE reads 23 m about a centre 5 m inside
        ///     the ring corner, and the LOT LINE reads 20.6 m.
        /// </summary>
        private static void AppendFittedArc(StringBuilder sb, List<Vector2> world)
        {
            var bestStart = -1;
            var bestCount = 0;
            var bestCentre = Vector2.zero;
            var bestRadius = 0f;

            // Try every contiguous window of at least 5 knots and keep the one whose points sit most
            // tightly on a circle. A straight tail fits no circle and scores badly, so it is ignored.
            for (var start = 0; start < world.Count - 4; start++)
            {
                for (var end = start + 4; end < world.Count; end++)
                {
                    var count = end - start + 1;
                    if (count <= bestCount)
                        continue;

                    if (!TryFitCircle(world, start, end, out var centre, out var radius, out var deviation))
                        continue;
                    if (deviation > 0.35f)
                        continue;

                    bestStart = start;
                    bestCount = count;
                    bestCentre = centre;
                    bestRadius = radius;
                }
            }

            if (bestStart < 0)
            {
                sb.AppendLine("    fitted arc    : none - no contiguous run lies on a circle (straight run)");
                return;
            }

            sb.AppendLine("    fitted arc    : knots " + bestStart + ".." + (bestStart + bestCount - 1) +
                          "   centre (" + F(bestCentre.x) + ", " + F(bestCentre.y) + ")   radius " +
                          F(bestRadius));
            sb.AppendLine("    implied road offset = R(28) - radius = " + F(28f - bestRadius) +
                          "   (5.0 = road half width / road edge, 7.4 = lot line)");
        }

        private static bool TryFitCircle(List<Vector2> points, int start, int end, out Vector2 centre,
            out float radius, out float deviation)
        {
            centre = Vector2.zero;
            radius = 0f;
            deviation = float.MaxValue;

            var a = points[start];
            var b = points[(start + end) / 2];
            var c = points[end];
            if (!TryCircleThrough(a, b, c, out centre, out radius))
                return false;

            var worst = 0f;
            for (var i = start; i <= end; i++)
            {
                var deviationAtPoint = Mathf.Abs(Vector2.Distance(points[i], centre) - radius);
                if (deviationAtPoint > worst)
                    worst = deviationAtPoint;
            }

            deviation = worst;
            return true;
        }

        private static bool TryCircleThrough(Vector2 p1, Vector2 p2, Vector2 p3, out Vector2 centre,
            out float radius)
        {
            centre = Vector2.zero;
            radius = 0f;

            double ax = p1.x, ay = p1.y, bx = p2.x, by = p2.y, cx = p3.x, cy = p3.y;
            var d = 2d * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            if (Math.Abs(d) < 1e-9)
                return false;

            var ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) +
                      (cx * cx + cy * cy) * (ay - by)) / d;
            var uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) +
                      (cx * cx + cy * cy) * (bx - ax)) / d;

            centre = new Vector2((float)ux, (float)uy);
            radius = Vector2.Distance(p1, centre);
            return radius > 0.01f && radius < 5000f;
        }

        private static string F(float value) => value.ToString("F3", CultureInfo.InvariantCulture);
    }
}
#endif
