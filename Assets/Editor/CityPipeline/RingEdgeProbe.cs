#if UNITY_EDITOR
// RingEdgeProbe.cs
// Measures where the built sidewalk band actually sits, at named world positions, and reports the
// distances that decide whether it is right: how far the band's outer and inner edges are from the
// road centreline, and how far the spline reference is from each.
//
// Queued through EditorJobQueue; writes artifacts/junction-probe/ring-edge.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Measures the band's edges against the roads and the reference splines.</summary>
    public static partial class RingEdgeProbe
    {
        private const string OutRelative = "artifacts/junction-probe/ring-edge.txt";

        public static string Queue() => EditorJobQueue.TryBegin("ring edge probe", Run, out var error)
            ? "QUEUED -> " + OutRelative
            : "REFUSED: " + error;

        [MenuItem("Tools/World/Probe Ring Edges", priority = 81)]
        private static void Menu() => Debug.Log("[RingEdgeProbe] " + Queue());

        private static EditorJobResult Run()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(CityJunctionBench.ScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                return EditorJobResult.Failure("bench scene not loaded");

            var roads = ResolveRoads(scene);
            var sb = new StringBuilder();
            sb.AppendLine("ROAD POLYLINES (centreline)");            if (roads != null)
            {
                for (var i = 0; i < roads.Count; i++)
                {
                    var road = roads[i];
                    if (road?.pointsXZ == null || road.pointsXZ.Count == 0)
                        continue;

                    var minX = float.MaxValue;
                    var maxX = float.MinValue;
                    var minZ = float.MaxValue;
                    var maxZ = float.MinValue;
                    for (var p = 0; p < road.pointsXZ.Count; p++)
                    {
                        minX = Mathf.Min(minX, road.pointsXZ[p].x);
                        maxX = Mathf.Max(maxX, road.pointsXZ[p].x);
                        minZ = Mathf.Min(minZ, road.pointsXZ[p].y);
                        maxZ = Mathf.Max(maxZ, road.pointsXZ[p].y);
                    }

                    sb.AppendLine("  road " + i.ToString("D2") + " " + road.roadClass.ToString().PadRight(8) +
                                  " width=" + F(road.widthMeters).PadLeft(6) +
                                  "  X[" + F(minX) + ".." + F(maxX) + "]  Z[" + F(minZ) + ".." + F(maxZ) + "]");
                }
            }

            AppendRoadShapes(sb, roads);
            AppendCornerCurveFits(sb, roads);

            AppendAsphaltCornerProfile(sb, scene, "TOP-RIGHT", new Vector2(188f, 188f), 28f);
            AppendAsphaltCornerProfile(sb, scene, "BOTTOM-RIGHT", new Vector2(188f, -220f), 28f);

            AppendCornerArcSpans(sb, roads, "TOP-RIGHT", new Vector2(188f, 188f));
            AppendCornerArcSpans(sb, roads, "BOTTOM-RIGHT", new Vector2(188f, -220f));

            sb.AppendLine();
            sb.AppendLine("SIDEWALK BAND CROSS-SECTIONS");
            sb.AppendLine("  (distance from the named road centreline to the nearest band vertex,");
            sb.AppendLine("   road edge = 5.0, lot line = 7.4)");
            sb.AppendLine();

            AppendSection(sb, scene, roads, "right edge, mid-height", new Vector2(216f, 60f));
            AppendSection(sb, scene, roads, "bottom edge, mid-width", new Vector2(30f, -248f));
            AppendSection(sb, scene, roads, "bottom-right corner", new Vector2(202f, -234f));
            AppendSection(sb, scene, roads, "bottom-left corner", new Vector2(-202f, -234f));
            AppendSection(sb, scene, roads, "top-right corner", new Vector2(202f, 202f));

            AppendCornerRadii(sb, scene, "bottom-right", new Vector2(188f, -220f));
            AppendCornerRadii(sb, scene, "bottom-left", new Vector2(-188f, -220f));
            AppendCornerRadii(sb, scene, "top-right", new Vector2(188f, 188f));

            AppendEdgeProfile(sb, scene, "TOP edge  (z = +216, x -150..150)", new Vector2(-150f, 216f),
                new Vector2(150f, 216f), new Vector2(0f, -1f));
            AppendEdgeProfile(sb, scene, "BOTTOM edge (z = -248, x -216..216)", new Vector2(-150f, -248f),
                new Vector2(150f, -248f), new Vector2(0f, 1f));
            AppendEdgeProfile(sb, scene, "RIGHT edge (x = +216, z -84..15)", new Vector2(216f, -84f),
                new Vector2(216f, 15f), new Vector2(-1f, 0f));
            AppendEdgeProfile(sb, scene, "LEFT edge (x = -216, z -84..15)", new Vector2(-216f, -84f),
                new Vector2(-216f, 15f), new Vector2(1f, 0f));

            AppendCrossSection(sb, scene, "top edge, mid-span", new Vector2(30f, 216f), Vector2.up);
            AppendCrossSection(sb, scene, "bottom edge x=30 (narrow)",
                new Vector2(30f, -248f), Vector2.up, 0.6f);
            AppendCrossSection(sb, scene, "bottom edge x=-100 (narrow)",
                new Vector2(-100f, -248f), Vector2.up, 0.6f);
            AppendCrossSection(sb, scene, "right edge, mid-span", new Vector2(216f, -35f), Vector2.right);

            AppendRoadProfile(sb, scene, roads, "road 18 (bottom-right chamfer, 110.1,-248 -> 216,-200)",
                new Vector2(110.101f, -248f), new Vector2(216f, -200f));
            AppendRoadProfile(sb, scene, roads, "road 17 (bottom-left chamfer, -216,-200 -> -150,-248)",
                new Vector2(-216f, -200f), new Vector2(-150f, -248f));

            AppendCornerBlockOutline(sb, "top-right corner block", new Vector2(205f, 205f),
                new Vector2(188f, 188f), 20.6f);
            AppendCornerBlockOutline(sb, "bottom-right corner block", new Vector2(205f, -237f),
                new Vector2(188f, -220f), 20.6f);

            // Unbiased corner test: only band verts INSIDE the corner quadrant and within 26 m of the arc
            // centre. An earlier version searched 45 m and the block's FAR edge (z = -207.4, radius 12.6)
            // dominated the result, which read as "the band is 8 m too near the centre" for a band that was
            // in fact correct. Restricting the window is what makes the two corners comparable.
            AppendCornerQuadrantRadii(sb, "top-right corner quadrant", new Vector2(188f, 188f), true, true);
            AppendCornerQuadrantRadii(sb, "bottom-right corner quadrant", new Vector2(188f, -220f), true, false);
            AppendCornerQuadrantRadii(sb, "bottom-left corner quadrant", new Vector2(-188f, -220f), false, false);

            AppendFittedCornerArcs(sb);

            AppendRoundedBlockDump(sb);

            var path = Path.Combine(Directory.GetCurrentDirectory(), OutRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            File.WriteAllText(path, sb.ToString());
            return EditorJobResult.Success("wrote " + OutRelative);
        }

        /// <summary>
        ///     Fits a circle to the band vertices in each corner quadrant and reports the centre and radius it
        ///     actually has.
        /// </summary>
        /// <remarks>
        ///     This replaces an assumption that was wrong and cost real time: the check above compares band
        ///     radii against an ASSUMED arc centre taken from the road's corner. When the two bottom corners
        ///     came out reading 17-21 m it looked like the band was 2 m inside the road, but that is only a
        ///     valid reading if the assumed centre is the band's. Fitting the band's own arc settles where it
        ///     actually is, and the difference between the fitted centre and the road's is then a fact rather
        ///     than an inference.
        /// </remarks>

        private static List<Vector2> CollectBandNear(UnityEngine.SceneManagement.Scene scene, Vector2 at,
            float radius)
        {
            var result = new List<Vector2>();
            foreach (var root in scene.GetRootGameObjects())
            {
                var sidewalks = FindDeep(root.transform, ProceduralRoadNetworkNames.Sidewalks);
                if (sidewalks == null)
                    continue;

                for (var c = 0; c < sidewalks.childCount; c++)
                {
                    var child = sidewalks.GetChild(c);
                    var filter = child.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null)
                        continue;

                    var verts = filter.sharedMesh.vertices;
                    var localToWorld = child.localToWorldMatrix;
                    for (var v = 0; v < verts.Length; v++)
                    {
                        var world = localToWorld.MultiplyPoint3x4(verts[v]);
                        var flat = new Vector2(world.x, world.z);
                        if (Vector2.Distance(flat, at) <= radius)
                            result.Add(flat);
                    }
                }

                return result;
            }

            return result;
        }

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
    }
}
#endif
