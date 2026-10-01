#region

using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

#endregion

namespace Zombera.Tests.Editor.WorldSessionLoad
{
    /// <summary>
    ///     Does a building's exterior WALL have a doorway, or is it a closed ring?
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS IS THE QUESTION. Placed buildings are proxy clones with one box collider over the whole
    ///         footprint, and the 26 source building prefabs contain NO colliders at all - so nothing about a house
    ///         is in the NavMesh and units walk through its walls. The fix is to bake the shell as a blocker, and
    ///         whether that leaves the house ENTERABLE depends entirely on whether the shell geometry has an
    ///         opening at door height. A closed ring means baking the shell walls the house up exactly like baking
    ///         the box would.
    ///     </para>
    ///     <para>
    ///         WHY NOT BAKE AND ASK. A shell is walls only: vertical surface, no floor, so Recast has nothing
    ///         walkable to produce and a bake would answer nothing. A ray test against the placed proxy is
    ///         confounded by the full-footprint box collider that wraps it. So this measures the geometry itself.
    ///     </para>
    ///     <para>
    ///         THE MEASUREMENT. Collect every triangle edge that crosses a horizontal plane 1.2 m above the
    ///         building's base - those crossings are the wall ring at door height - project them to XZ, and walk
    ///         the boundary of the footprint measuring the largest stretch with no crossing on it. A doorway is a
    ///         gap of one to two metres; the longest run of bare perimeter on a closed house is a fraction of a
    ///         metre. The threshold sits an order of magnitude away from both.
    ///     </para>
    /// </remarks>
    public sealed class BuildingShellDoorwayTests
    {
        private const string ProxyFolder = "Assets/02_Shared/Proxies/Buildings_Complete";

        /// <summary>Height above the shell's own base at which the wall ring is measured.</summary>
        private const float DoorHeightMeters = 1.2f;

        /// <summary>Perimeter span with no wall crossing, in metres, that counts as an opening. A domestic doorway
        /// is 0.8-1.5 m; a closed wall's longest bare span is a fraction of a metre.</summary>
        private const float DoorwayRunMeters = 0.8f;

        [Test]
        public void ShellGeometry_ReportsTheLongestGapInItsWallRing()
        {
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { ProxyFolder });
            if (guids.Length == 0)
                Assert.Ignore("no proxy prefabs under '" + ProxyFolder + "' - nothing to measure");

            var tested = 0;
            var withOpening = 0;
            var closed = 0;
            var unreadable = 0;
            var lines = new List<string>();

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                var shell = FindShellMesh(prefab);
                if (shell == null)
                {
                    unreadable++;
                    continue;
                }

                if (!TryMeasureLongestGap(shell, prefab, out var longestGap, out var perimeter, out var crossings))
                {
                    unreadable++;
                    continue;
                }

                tested++;
                if (longestGap >= DoorwayRunMeters) withOpening++;
                else closed++;

                if (lines.Count < 12)
                {
                    lines.Add("  " + System.IO.Path.GetFileNameWithoutExtension(path)
                              + " perimeter=" + perimeter.ToString("F1") + "m crossings=" + crossings
                              + " longestGap=" + longestGap.ToString("F2") + "m"
                              + (longestGap >= DoorwayRunMeters ? "  <- OPENING" : "  <- closed"));
                }
            }

            for (var i = 0; i < lines.Count; i++) Debug.Log("[BuildingShellDoorway] " + lines[i]);

            Debug.Log("[BuildingShellDoorway] tested=" + tested + " withOpening=" + withOpening + " closed=" + closed
                      + " unreadableOrSkipped=" + unreadable
                      + " (opening threshold " + DoorwayRunMeters + "m at " + DoorHeightMeters + "m)");

            if (tested == 0)
                Assert.Ignore("no shell mesh was readable; skipped=" + unreadable);
        }

        /// <summary>The proxy's shell renderer's mesh, or null. Interiors are excluded: they are a different mesh
        /// and they are not what a blocker would bake.</summary>
        private static Mesh FindShellMesh(GameObject prefab)
        {
            var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < filters.Length; i++)
            {
                var owner = filters[i] != null ? filters[i].gameObject : null;
                if (owner == null || filters[i].sharedMesh == null) continue;
                if (owner.name.IndexOf("Interior", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

                return filters[i].sharedMesh;
            }

            return null;
        }

        /// <summary>
        ///     Longest stretch of the footprint perimeter with no wall crossing at door height.
        /// </summary>
        /// <remarks>
        ///     Crossing points are pushed out to the bounding rectangle that CONTAINS them - the smallest
        ///     axis-aligned box around the shell's own ring crossings - and measured along that rectangle's
        ///     perimeter. Using the crossing cloud rather than the renderer bounds matters: a roof overhang or a
        ///     porch in the bounds would otherwise put real wall crossings outside the rectangle being measured.
        /// </remarks>
        private static bool TryMeasureLongestGap(
            Mesh mesh, GameObject prefab, out float longestGap, out float perimeter, out int crossings)
        {
            longestGap = 0f;
            perimeter = 0f;
            crossings = 0;

            if (!mesh.isReadable) return false;

            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            if (vertices.Length == 0 || triangles.Length < 3) return false;

            // The shell mesh is in the prefab's local space at the root; its own y=0 is the building base because
            // the proxy preserves the source pivot.
            var planeY = mesh.bounds.min.y + DoorHeightMeters;
            var points = new List<Vector2>();

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = vertices[triangles[t]];
                var b = vertices[triangles[t + 1]];
                var c = vertices[triangles[t + 2]];
                AddCrossing(a, b, planeY, points);
                AddCrossing(b, c, planeY, points);
                AddCrossing(c, a, planeY, points);
            }

            crossings = points.Count;
            if (points.Count < 4) return false;

            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;
            for (var i = 0; i < points.Count; i++)
            {
                minX = Mathf.Min(minX, points[i].x);
                maxX = Mathf.Max(maxX, points[i].x);
                minZ = Mathf.Min(minZ, points[i].y);
                maxZ = Mathf.Max(maxZ, points[i].y);
            }

            var width = Mathf.Max(0.01f, maxX - minX);
            var depth = Mathf.Max(0.01f, maxZ - minZ);
            perimeter = 2f * (width + depth);

            // Project each crossing onto the rectangle's perimeter as a distance from its top-left corner going
            // clockwise, then take the largest empty interval around the circle.
            var stations = new List<float>(points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                var edge = NearestEdge(points[i], minX, maxX, minZ, maxZ);
                stations.Add(edge);
            }

            stations.Sort();
            var longest = 0f;
            for (var i = 1; i < stations.Count; i++)
                longest = Mathf.Max(longest, stations[i] - stations[i - 1]);
            // Wrap-around: the gap between the last crossing and the first, going back through the corner.
            longest = Mathf.Max(longest, perimeter - (stations[stations.Count - 1] - stations[0]));

            longestGap = longest;
            return true;
        }

        /// <summary>Clockwise perimeter distance of a point from the footprint's top-left corner.</summary>
        private static float NearestEdge(Vector2 point, float minX, float maxX, float minZ, float maxZ)
        {
            var width = Mathf.Max(0.01f, maxX - minX);
            var depth = Mathf.Max(0.01f, maxZ - minZ);

            var toLeft = Mathf.Abs(point.x - minX);
            var toRight = Mathf.Abs(maxX - point.x);
            var toTop = Mathf.Abs(maxZ - point.y);
            var toBottom = Mathf.Abs(point.y - minZ);

            var smallest = Mathf.Min(Mathf.Min(toLeft, toRight), Mathf.Min(toTop, toBottom));

            if (Mathf.Approximately(smallest, toTop)) return Mathf.Clamp(point.x - minX, 0f, width);
            if (Mathf.Approximately(smallest, toRight)) return width + Mathf.Clamp(maxZ - point.y, 0f, depth);
            if (Mathf.Approximately(smallest, toBottom)) return width + depth + Mathf.Clamp(maxX - point.x, 0f, width);
            return 2f * width + depth + Mathf.Clamp(point.y - minZ, 0f, depth);
        }

        /// <summary>Adds the point where a triangle edge crosses the horizontal plane, if it does.</summary>
        private static void AddCrossing(Vector3 a, Vector3 b, float planeY, List<Vector2> into)
        {
            var da = a.y - planeY;
            var db = b.y - planeY;
            if (da == 0f && db == 0f) return;
            if ((da > 0f) == (db > 0f)) return;

            var t = da / (da - db);
            into.Add(new Vector2(a.x + (b.x - a.x) * t, a.z + (b.z - a.z) * t));
        }
    }
}
