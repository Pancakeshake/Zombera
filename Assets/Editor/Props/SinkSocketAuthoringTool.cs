#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     Authors the REGISTRATION socket that drops a sink basin into a sink cabinet's cutout.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A SEPARATE TOOL FROM THE RUN SOCKETS, because it answers a different question. Run sockets join two
    ///     pieces edge to edge along a horizontal axis and are found by name on either side of a joint. This one
    ///     joins a piece that drops in FROM ABOVE, so the two sockets are seated by making them COINCIDE, not by
    ///     facing their forwards at each other.
    ///     </para>
    ///     <para>
    ///     THE CABINET SIDE IS MEASURED, AND IT NEEDED A HEIGHT MAP TO DO IT. A plain plan projection cannot find
    ///     a hole — triangles above and below it fill the region in and the silhouette comes back solid — and a
    ///     Y-sliced silhouette also failed here. A height field is the right instrument: a cutout is simply a
    ///     region whose top surface drops, and it yields the depth as well as the outline.
    ///     </para>
    ///     <para>
    ///     THE BASIN SIDE IS AN ESTIMATE, AND IS MARKED AS ONE. The basins carry no flat rim: their topmost
    ///     geometry is the TAP (Sink01's top 50 mm spans 0.15 x 0.03 m, Sink04's 0.01 x 0.14 m), so there is no
    ///     surface that says "this lands on the counter". The datum used is the highest height that still covers
    ///     a large part of the footprint, which finds the deck rather than the tap — but it is a heuristic, and
    ///     the report prints the value it chose so it can be checked and overridden.
    ///     </para>
    /// </remarks>
    public static class SinkSocketAuthoringTool
    {
        private const string KitchenFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen";
        private const string CutoutSuffix = "_Sink";
        private const string BasinPrefix = "Sink";

        /// <summary>Height-map resolution. Fine enough to bound a cutout to a centimetre.</summary>
        private const int Cells = 52;

        /// <summary>
        ///     A height within this of the top counts as "the top", so the counter surface and its cutout edges
        ///     are told apart from the recess.
        /// </summary>
        private const float TopBand = 0.05f;

        /// <summary>How much of the footprint a plateau must cover to be the deck rather than the tap.</summary>
        private const float DeckCoverage = 0.15f;

        /// <summary>Override for the basin's deck height, in the basin's own local Y. NaN = measure it.</summary>
        private const float DeckOverride = float.NaN;

        [MenuItem(MenuPaths.WorldProps + "Add Sink Registration Sockets", priority = -890)]
        private static void AddSinkSockets()
        {
            Debug.Log(Run());
        }

        public static string Run()
        {
            var report = new StringBuilder(8192);
            var cabinets = 0;
            var basins = 0;

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { KitchenFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var name = System.IO.Path.GetFileNameWithoutExtension(path);

                var isSinkCabinet = name.StartsWith("CabinetBase_", System.StringComparison.Ordinal) &&
                                    name.EndsWith(CutoutSuffix + " Variant", System.StringComparison.Ordinal);
                var isBasin = name.StartsWith(BasinPrefix, System.StringComparison.Ordinal);

                if (!isSinkCabinet && !isBasin) continue;

                report.Append("=== ").AppendLine(name);
                if (isSinkCabinet ? AuthorSinkCabinet(path, report) : AuthorBasin(path, report))
                {
                    if (isSinkCabinet) cabinets++;
                    else basins++;
                }

                report.AppendLine();
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            report.Insert(0, $"[SinkSocketAuthoringTool] {cabinets} sink cabinets and {basins} basins updated.\n");
            return report.ToString();
        }

        /// <summary>Puts a socket at the centre of the cutout, on the counter surface, facing up out of it.</summary>
        private static bool AuthorSinkCabinet(string path, StringBuilder report)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) return false;

            try
            {
                if (!TryHeightMap(contents, out var map, out var min, out var max))
                {
                    report.AppendLine("  !! could not measure");
                    return false;
                }

                if (!TryCutout(map, min, max, out var cutout))
                {
                    report.AppendLine("  !! no cutout found: no top-surface recess");
                    return false;
                }

                WriteSocket(contents.transform, PropSnapSockets.SocketSink,
                    new Vector3(cutout.CentreX, max.y, cutout.CentreZ),
                    Quaternion.LookRotation(Vector3.up, Vector3.forward), report);

                report.AppendLine($"  cutout X=[{cutout.MinX:F4},{cutout.MaxX:F4}] ({cutout.MaxX - cutout.MinX:F4} wide)  " +
                                  $"Z=[{cutout.MinZ:F4},{cutout.MaxZ:F4}] ({cutout.MaxZ - cutout.MinZ:F4} deep)");
                report.AppendLine($"  cutout centre X={cutout.CentreX:F4} Z={cutout.CentreZ:F4}, " +
                                  $"counter surface y={max.y:F4}, recess {max.y - cutout.Deepest:F4} m deep");

                PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
                return ok;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>Puts a socket on the basin's deck, facing down into the cabinet.</summary>
        private static bool AuthorBasin(string path, StringBuilder report)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) return false;

            try
            {
                if (!TryHeightMap(contents, out var map, out var min, out var max))
                {
                    report.AppendLine("  !! could not measure");
                    return false;
                }

                var deckY = float.IsNaN(DeckOverride) ? FindDeck(map, min, max) : DeckOverride;
                if (float.IsNaN(deckY))
                {
                    report.AppendLine("  !! no deck plateau found — an ESTIMATE is needed here, not a guess");
                    return false;
                }

                // Centre on the deck itself rather than on the bounds, which include the tap.
                CentreOf(map, min, max, deckY, out var centreX, out var centreZ);

                WriteSocket(contents.transform, PropSnapSockets.SocketSink,
                    new Vector3(centreX, deckY, centreZ),
                    Quaternion.LookRotation(Vector3.down, Vector3.forward), report);

                report.AppendLine($"  deck plane y={deckY:F4} LOCAL (an ESTIMATE — the basin has no flat rim; " +
                                  $"its top is the tap), deck centre X={centreX:F4} Z={centreZ:F4}");
                report.AppendLine($"  bounds Y=[{min.y:F4},{max.y:F4}] so the deck sits {max.y - deckY:F4} m " +
                                  "below the highest point");

                PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
                return ok;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        private static void WriteSocket(Transform root, string name, Vector3 localPosition,
            Quaternion localRotation, StringBuilder report)
        {
            var existing = root.Find(name);
            var socket = existing != null ? existing : new GameObject(name).transform;
            if (existing == null) socket.SetParent(root, false);

            socket.localPosition = localPosition;
            socket.localRotation = localRotation;
            socket.localScale = Vector3.one;
            report.AppendLine($"  {name} {(existing == null ? "added" : "set")} at {localPosition:F4} " +
                              $"fwd={socket.forward:F3}");
        }

        /// <summary>The region whose top surface drops well below the piece top.</summary>
        private static bool TryCutout(float[] map, Vector3 min, Vector3 max, out RectBounds cutout)
        {
            cutout = default;
            var threshold = max.y - TopBand;

            var minCol = int.MaxValue;
            var maxCol = int.MinValue;
            var minRow = int.MaxValue;
            var maxRow = int.MinValue;
            var deepest = float.MaxValue;
            var count = 0;

            for (var row = 0; row < Cells; row++)
            for (var col = 0; col < Cells; col++)
            {
                var y = map[row * Cells + col];
                if (float.IsNaN(y) || y >= threshold) continue;

                count++;
                minCol = Mathf.Min(minCol, col);
                maxCol = Mathf.Max(maxCol, col);
                minRow = Mathf.Min(minRow, row);
                maxRow = Mathf.Max(maxRow, row);
                deepest = Mathf.Min(deepest, y);
            }

            if (count == 0) return false;

            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;
            cutout = new RectBounds
            {
                MinX = min.x + sizeX * minCol / Cells,
                MaxX = min.x + sizeX * (maxCol + 1) / Cells,
                MaxZ = max.z - sizeZ * minRow / Cells,
                MinZ = max.z - sizeZ * (maxRow + 1) / Cells,
                Deepest = deepest,
            };

            return true;
        }

        /// <summary>
        ///     The deck: the HIGHEST height that still covers a decent share of the footprint. The tap covers a
        ///     few percent and would win a plain maximum; a deck covers a large fraction.
        /// </summary>
        private static float FindDeck(float[] map, Vector3 min, Vector3 max)
        {
            const int bins = 200;
            var span = max.y - min.y;
            if (span <= 0f) return float.NaN;

            var histogram = new int[bins];
            var covered = 0;

            foreach (var y in map)
            {
                if (float.IsNaN(y)) continue;
                covered++;
                var bin = Mathf.Clamp((int)((y - min.y) / span * (bins - 1)), 0, bins - 1);
                histogram[bin]++;
            }

            if (covered == 0) return float.NaN;

            var needed = Mathf.Max(1, Mathf.RoundToInt(covered * DeckCoverage));
            for (var bin = bins - 1; bin >= 0; bin--)
                if (histogram[bin] >= needed)
                    return min.y + span * bin / (bins - 1);

            return float.NaN;
        }

        private static void CentreOf(float[] map, Vector3 min, Vector3 max, float nearY, out float centreX,
            out float centreZ)
        {
            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;
            var minCol = int.MaxValue;
            var maxCol = int.MinValue;
            var minRow = int.MaxValue;
            var maxRow = int.MinValue;

            for (var row = 0; row < Cells; row++)
            for (var col = 0; col < Cells; col++)
            {
                var y = map[row * Cells + col];
                if (float.IsNaN(y) || Mathf.Abs(y - nearY) > 0.02f) continue;

                minCol = Mathf.Min(minCol, col);
                maxCol = Mathf.Max(maxCol, col);
                minRow = Mathf.Min(minRow, row);
                maxRow = Mathf.Max(maxRow, row);
            }

            if (minCol > maxCol)
            {
                centreX = 0f;
                centreZ = 0f;
                return;
            }

            centreX = min.x + sizeX * (minCol + maxCol + 1) * 0.5f / Cells;
            centreZ = max.z - sizeZ * (minRow + maxRow + 1) * 0.5f / Cells;
        }

        private struct RectBounds
        {
            public float MinX, MaxX, MinZ, MaxZ, Deepest;
            public float CentreX => (MinX + MaxX) * 0.5f;
            public float CentreZ => (MinZ + MaxZ) * 0.5f;
        }

        /// <summary>A triangle plus its plan bounding box, so a cell can reject it without any arithmetic.</summary>
        private struct PlanTriangle
        {
            public Vector3 A, B, C;
            public float MinX, MaxX, MinZ, MaxZ;
        }

        /// <summary>
        ///     Highest surface above each plan cell, in ROOT-LOCAL space. Only triangles whose plan projection
        ///     contains the cell contribute, and the height is interpolated barycentrically.
        /// </summary>
        /// <remarks>
        ///     THE PLAN BOUNDING BOX IS WHAT MAKES THIS FINISH. Testing every cell against every triangle is
        ///     52 x 52 x ~4000 = 11 M barycentric solves per prefab, and across fourteen prefabs that ran past
        ///     the 30 s command timeout — a main-thread block, which is the thing this project forbids. Almost
        ///     every triangle is nowhere near a given cell, and a four-comparison box reject throws them out
        ///     before any of the expensive work.
        /// </remarks>
        private static bool TryHeightMap(GameObject prefab, out float[] map, out Vector3 min, out Vector3 max)
        {
            map = null;
            min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            var triangles = new List<PlanTriangle>(8192);
            var toRoot = prefab.transform.worldToLocalMatrix;

            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;
                var indices = mesh.triangles;

                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    var a = matrix.MultiplyPoint3x4(vertices[indices[i]]);
                    var b = matrix.MultiplyPoint3x4(vertices[indices[i + 1]]);
                    var c = matrix.MultiplyPoint3x4(vertices[indices[i + 2]]);

                    triangles.Add(new PlanTriangle
                    {
                        A = a,
                        B = b,
                        C = c,
                        MinX = Mathf.Min(a.x, Mathf.Min(b.x, c.x)),
                        MaxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x)),
                        MinZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z)),
                        MaxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z)),
                    });

                    min = Vector3.Min(min, Vector3.Min(a, Vector3.Min(b, c)));
                    max = Vector3.Max(max, Vector3.Max(a, Vector3.Max(b, c)));
                }
            }

            if (triangles.Count == 0) return false;

            map = new float[Cells * Cells];
            var sizeX = max.x - min.x;
            var sizeZ = max.z - min.z;

            for (var row = 0; row < Cells; row++)
            {
                var z = max.z - sizeZ * (row + 0.5f) / Cells;
                for (var col = 0; col < Cells; col++)
                {
                    var x = min.x + sizeX * (col + 0.5f) / Cells;
                    map[row * Cells + col] = TopAt(triangles, x, z);
                }
            }

            return true;
        }

        private static float TopAt(List<PlanTriangle> triangles, float x, float z)
        {
            var best = float.NaN;

            for (var i = 0; i < triangles.Count; i++)
            {
                var t = triangles[i];

                if (x < t.MinX || x > t.MaxX || z < t.MinZ || z > t.MaxZ) continue;

                var denom = (t.B.z - t.C.z) * (t.A.x - t.C.x) + (t.C.x - t.B.x) * (t.A.z - t.C.z);
                if (Mathf.Abs(denom) < 1e-9f) continue;

                var w1 = ((t.B.z - t.C.z) * (x - t.C.x) + (t.C.x - t.B.x) * (z - t.C.z)) / denom;
                var w2 = ((t.C.z - t.A.z) * (x - t.C.x) + (t.A.x - t.C.x) * (z - t.C.z)) / denom;
                var w3 = 1f - w1 - w2;

                if (w1 < -0.001f || w2 < -0.001f || w3 < -0.001f) continue;

                var y = w1 * t.A.y + w2 * t.B.y + w3 * t.C.y;
                if (float.IsNaN(best) || y > best) best = y;
            }

            return best;
        }
    }
}
#endif
