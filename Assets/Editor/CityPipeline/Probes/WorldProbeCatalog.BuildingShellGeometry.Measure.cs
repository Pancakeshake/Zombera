#if UNITY_EDITOR
// WorldProbeCatalog.BuildingShellGeometry.Measure.cs
// The measurements behind WorldProbeCatalog.BuildingShellGeometry.cs. Split one-topic-per-file so each stays
// under the 500-line rule (AGENTS.md section 2).
//
// WHAT IS MEASURED, AND WHY EACH ONE IS HERE:
//
//   isReadable            A MeshCollider needs a CPU copy. This is the fact that decides whether a shell can be
//                         a collider at all.
//   gap at door height    The longest bare stretch of the wall ring, same measurement as
//                         BuildingShellDoorwayTests, so the two cannot silently disagree.
//   gap at window height  The same ring well above the door head. A gap that survives up here is a HOLE, not a
//                         doorway, and a shell blocker would leave a route through the building.
//   distance to the door  How far the middle of that gap is from the StairSocket anchor, in XZ. Only this can
//     anchor              separate "the opening is the front door" from "the opening is the longest run of wall
//                         between two windows", and the two call for opposite fixes.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        /// <summary>Where the shipped proxies live. Mirrors BuildingShellDoorwayTests' own constant.</summary>
        private const string ProxyPrefabFolder = "Assets/02_Shared/Proxies/Buildings_Complete";

        /// <summary>One measured proxy. Everything the report needs, so the report can be assembled after the
        /// meshes have gone out of scope.</summary>
        private sealed class ShellGeometryRow
        {
            public string Name;
            public string MeshName;
            public int VertexCount;
            public int SubMeshCount;
            public bool IsReadable;
            public bool HasStairSocket;
            public Vector2 DoorAnchorXZ;

            public bool DoorMeasured;
            public float DoorGapMeters;
            public Vector2 DoorGapCentreXZ;
            public float DoorGapAnchorDistance;
            public float DoorPerimeter;

            public bool WindowMeasured;
            public float WindowGapMeters;

            /// <summary>Longest bare perimeter run at each sampled height, paired with the height it was taken at.
            /// This profile is what separates a doorway (closed above the head) from a window band (closed below the
            /// sill) from a hole through the building (never closed).</summary>
            public readonly List<Vector2> GapByHeight = new();

            public int ShellColliders;
            public int CollidersOnBlockerLayer;
        }

        /// <summary>
        ///     Everything one proxy can be asked about its own shell: the mesh's readability, the wall ring at two
        ///     heights, and where the door anchor sits relative to the opening.
        /// </summary>
        private static ShellGeometryRow MeasureShellGeometry(GameObject prefab, string assetPath)
        {
            var shellFilter = FindShellMeshFilter(prefab);
            var mesh = shellFilter != null ? shellFilter.sharedMesh : null;
            if (mesh == null) return null;

            var row = new ShellGeometryRow
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(assetPath),
                MeshName = mesh.name,
                VertexCount = mesh.vertexCount,
                SubMeshCount = mesh.subMeshCount,
                IsReadable = mesh.isReadable
            };

            MeasureShellColliderState(prefab, row);

            // Readability gates the geometry, not the other way round: an unreadable mesh is exactly the case
            // this probe exists to report, so the row still comes back - it just has no gap numbers.
            if (!row.IsReadable) return row;

            var socket = FindStairSocket(prefab.transform);
            if (socket != null)
            {
                row.HasStairSocket = true;
                var local = prefab.transform.InverseTransformPoint(socket.position);
                row.DoorAnchorXZ = new Vector2(local.x, local.z);
            }

            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            if (vertices.Length == 0 || triangles.Length < 3) return row;

            var baseY = mesh.bounds.min.y;

            if (TryMeasureLongestGap(vertices, triangles, baseY + ShellDoorHeightMeters,
                    out row.DoorGapMeters, out row.DoorPerimeter, out row.DoorGapCentreXZ))
            {
                row.DoorMeasured = true;
                if (row.HasStairSocket)
                    row.DoorGapAnchorDistance = Vector2.Distance(row.DoorAnchorXZ, row.DoorGapCentreXZ);
            }

            row.WindowMeasured = TryMeasureLongestGap(vertices, triangles, baseY + ShellWindowHeightMeters,
                out row.WindowGapMeters, out _, out _);

            MeasureShellGapProfile(vertices, triangles, baseY, row);

            return row;
        }

        /// <summary>
        ///     The longest bare perimeter run at each height in the profile, so the report can show the SHAPE of the
        ///     opening rather than one number at one height.
        /// </summary>
        private static void MeasureShellGapProfile(
            Vector3[] vertices, int[] triangles, float baseY, ShellGeometryRow row)
        {
            for (var i = 0; i < ShellGapProfileHeightsMeters.Length; i++)
            {
                var height = ShellGapProfileHeightsMeters[i];
                row.GapByHeight.Add(TryMeasureLongestGap(vertices, triangles, baseY + height,
                    out var gap, out _, out _)
                    ? new Vector2(height, gap)
                    : new Vector2(height, -1f));
            }
        }

        /// <summary>Whether anything is already set up to block, and on which layer.</summary>
        private static void MeasureShellColliderState(GameObject prefab, ShellGeometryRow row)
        {
            var blockerLayer = Zombera.World.StreamingNavMeshTileService.NavMeshBlockerLayer;
            var colliders = prefab.GetComponentsInChildren<Collider>(true);
            row.ShellColliders = colliders.Length;

            for (var i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null && colliders[i].gameObject.layer == blockerLayer)
                    row.CollidersOnBlockerLayer++;
            }
        }

        // ---------------------------------------------------------------- mesh access

        /// <summary>
        ///     The shell renderer's own MeshFilter. Interior parts are excluded BY NAME, which is how the bake
        ///     itself separates them (ProxyMesh_Shell / ProxyMesh_Interior, set by
        ///     StreamedCityProxyGeometryHelper.SpawnOutputs).
        /// </summary>
        private static MeshFilter FindShellMeshFilter(GameObject prefab)
        {
            var filters = prefab.GetComponentsInChildren<MeshFilter>(true);
            for (var i = 0; i < filters.Length; i++)
            {
                var owner = filters[i] != null ? filters[i].gameObject : null;
                if (owner == null || filters[i].sharedMesh == null) continue;
                if (owner.name.IndexOf("Interior", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

                return filters[i];
            }

            return null;
        }

        /// <summary>First StairSocket/Door/Entrance anchor, or null. Same names the placement code looks for.</summary>
        private static Transform FindStairSocket(Transform root)
        {
            var nodes = root.GetComponentsInChildren<Transform>(true);
            for (var i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node == null) continue;

                for (var n = 0; n < DoorAnchorNames.Length; n++)
                {
                    if (node.name.StartsWith(DoorAnchorNames[n], System.StringComparison.OrdinalIgnoreCase))
                        return node;
                }
            }

            return null;
        }

        // ---------------------------------------------------------------- wall ring

        /// <summary>
        ///     The longest stretch of the footprint perimeter with no wall crossing at <paramref name="planeY" />,
        ///     with the middle of that stretch in local XZ.
        /// </summary>
        /// <remarks>
        ///     Crossings are projected onto the bounding RECTANGLE of the crossing cloud rather than of the renderer
        ///     bounds - a roof overhang or a porch would otherwise put real wall crossings outside the rectangle
        ///     being measured. Same method as BuildingShellDoorwayTests, so the two numbers are comparable.
        /// </remarks>
        private static bool TryMeasureLongestGap(
            Vector3[] vertices,
            int[] triangles,
            float planeY,
            out float longestGap,
            out float perimeter,
            out Vector2 gapCentre)
        {
            longestGap = 0f;
            perimeter = 0f;
            gapCentre = Vector2.zero;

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

            var stations = new List<Vector2>(points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                var xz = points[i];
                stations.Add(new Vector2(NearestEdgeStation(xz, minX, maxX, minZ, maxZ),
                    xz.x * 1000f + xz.y));
            }

            stations.Sort(CompareStation);

            var bestFrom = 0f;
            var bestTo = 0f;
            var longest = 0f;
            for (var i = 1; i < stations.Count; i++)
            {
                var run = stations[i].x - stations[i - 1].x;
                if (run <= longest) continue;

                longest = run;
                bestFrom = stations[i - 1].x;
                bestTo = stations[i].x;
            }

            // Wrap-around: the gap between the last crossing and the first, going back through the corner.
            var wrap = perimeter - (stations[stations.Count - 1].x - stations[0].x);
            if (wrap > longest)
            {
                longest = wrap;
                bestFrom = stations[stations.Count - 1].x;
                bestTo = stations[0].x + perimeter;
            }

            longestGap = longest;
            gapCentre = PerimeterStationToXZ(((bestFrom + bestTo) * 0.5f) % perimeter, minX, maxX, minZ, maxZ);
            return true;
        }

        private static int CompareStation(Vector2 left, Vector2 right) => left.x.CompareTo(right.x);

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

        /// <summary>
        ///     Clockwise perimeter distance of a point from the footprint's (minX, maxZ) corner. The projection is
        ///     by NEAREST EDGE rather than by a literal foot of perpendicular, so a point diagonally outside the
        ///     rectangle still lands somewhere sensible instead of collapsing onto a corner.
        /// </summary>
        private static float NearestEdgeStation(Vector2 point, float minX, float maxX, float minZ, float maxZ)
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

        /// <summary>Inverse of <see cref="NearestEdgeStation" />, so a gap's middle can be named in local XZ.</summary>
        private static Vector2 PerimeterStationToXZ(float station, float minX, float maxX, float minZ, float maxZ)
        {
            var width = Mathf.Max(0.01f, maxX - minX);
            var depth = Mathf.Max(0.01f, maxZ - minZ);
            station = Mathf.Repeat(station, 2f * (width + depth));

            if (station <= width) return new Vector2(minX + station, maxZ);
            if (station <= width + depth) return new Vector2(maxX, maxZ - (station - width));
            if (station <= 2f * width + depth) return new Vector2(maxX - (station - width - depth), minZ);
            return new Vector2(minX, minZ + (station - 2f * width - depth));
        }

        // ---------------------------------------------------------------- report

        private static void AppendShellGeometryReadability(StringBuilder builder, List<ShellGeometryRow> rows)
        {
            builder.AppendLine();
            builder.AppendLine("[can the shell be a collider at all?]");

            var readable = 0;
            var totalVerts = 0;
            var printed = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.IsReadable) readable++;
                totalVerts += row.VertexCount;

                if (printed >= 8) continue;

                printed++;
                builder.AppendLine("  " + row.Name + " mesh='" + row.MeshName + "' verts=" + row.VertexCount
                                   + " subMeshes=" + row.SubMeshCount
                                   + " isReadable=" + row.IsReadable
                                   + " colliders=" + row.ShellColliders
                                   + " onBlockerLayer=" + row.CollidersOnBlockerLayer);
            }

            builder.AppendLine("  measured=" + rows.Count + " isReadable=" + readable
                               + " meanVerts=" + (rows.Count > 0 ? totalVerts / rows.Count : 0));
            if (rows.Count > 0 && readable == 0)
            {
                builder.AppendLine("  >>> NO shell mesh is readable. A MeshCollider cannot use one, so 'bake the shell'");
                builder.AppendLine("      needs the mesh asset made readable (or regenerated) BEFORE it can work.");
            }
            else if (readable == rows.Count && rows.Count > 0)
            {
                builder.AppendLine("  >>> Every shell mesh is readable, so a MeshCollider can take it directly.");
            }
        }

        private static void AppendShellGeometryOpenings(StringBuilder builder, List<ShellGeometryRow> rows)
        {
            builder.AppendLine();
            builder.AppendLine("[where is the opening, and does it close above the door?]");

            var doorOpenings = 0;
            var throughHoles = 0;
            var atDoorAnchor = 0;
            var withAnchor = 0;
            var printed = 0;

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (!row.DoorMeasured) continue;

                var isOpening = row.DoorGapMeters >= ShellOpeningRunMeters;
                if (isOpening) doorOpenings++;
                if (row.HasStairSocket) withAnchor++;

                var runsThrough = row.WindowMeasured && row.WindowGapMeters >= ShellOpeningRunMeters;
                if (runsThrough) throughHoles++;

                var isTheDoor = row.HasStairSocket && row.DoorGapAnchorDistance <= ShellDoorAnchorToleranceMeters;
                if (isTheDoor) atDoorAnchor++;

                if (printed >= 12) continue;

                printed++;
                builder.AppendLine("  " + row.Name
                                   + " doorGap=" + row.DoorGapMeters.ToString("F2") + "m"
                                   + " windowGap=" + (row.WindowMeasured ? row.WindowGapMeters.ToString("F2") + "m" : "n/a")
                                   + " perimeter=" + row.DoorPerimeter.ToString("F1") + "m"
                                   + (row.HasStairSocket
                                       ? " anchorToGap=" + row.DoorGapAnchorDistance.ToString("F2") + "m"
                                       : " anchor=MISSING")
                                   + (isOpening ? "  <- OPENING" : "  <- closed")
                                   + (runsThrough ? "  <- gap survives at 2.6m (HOLE, not a doorway)" : string.Empty)
                                   + (isTheDoor ? "  <- at the door anchor" : string.Empty));
            }

            builder.AppendLine("  measured=" + rows.Count + " doorHeightOpenings=" + doorOpenings
                               + " gapAlsoAtWindowHeight=" + throughHoles
                               + " atDoorAnchor=" + atDoorAnchor + " withAnchor=" + withAnchor);
            AppendShellGeometryOpeningVerdict(builder, doorOpenings, throughHoles, atDoorAnchor, withAnchor);
        }

        private static void AppendShellGeometryOpeningVerdict(
            StringBuilder builder, int doorOpenings, int throughHoles, int atDoorAnchor, int withAnchor)
        {
            if (doorOpenings == 0)
            {
                builder.AppendLine("  >>> No shell has an opening at door height. The wall ring is closed, so baking the");
                builder.AppendLine("      shell walls every house up exactly like baking the footprint box would.");
                return;
            }

            if (throughHoles == doorOpenings && doorOpenings > 0)
            {
                builder.AppendLine("  >>> Every opening ALSO reads as a gap at 2.6 m, so these are full-height holes rather");
                builder.AppendLine("      than doorways - a shell blocker would leave a walkable route through the building.");
                return;
            }

            if (atDoorAnchor == 0 && withAnchor > 0)
            {
                builder.AppendLine("  >>> Openings exist but NONE is near the door anchor, so the longest gap is wall, not");
                builder.AppendLine("      the door. Treat these as modelling gaps, not as the way in.");
                return;
            }

            builder.AppendLine("  >>> " + atDoorAnchor + " of " + withAnchor + " shells have an opening at the door anchor that");
            builder.AppendLine("      closes above door height. That is a doorway, and a shell blocker leaves it walkable.");
        }

        /// <summary>
        ///     The gap-versus-height curve, which is the measurement that actually decides the fix.
        /// </summary>
        /// <remarks>
        ///     One number at one height cannot tell a door from a window from a hole. A DOORWAY is a gap at 1.2 m
        ///     that is GONE by 2.4 m. A WINDOW BAND is the reverse - closed low, open high. A gap present from the
        ///     kerb to the roof is a hole, and a shell blocker would leave a walkable route straight through the
        ///     building. The curve distinguishes all three without another scene load.
        /// </remarks>
        private static void AppendShellGeometryGapProfile(StringBuilder builder, List<ShellGeometryRow> rows)
        {
            builder.AppendLine();
            builder.AppendLine("[longest bare wall run, swept by height]");

            var measured = 0;
            var closedAtKerb = 0;
            var openAtKerb = 0;
            var printed = 0;

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.GapByHeight.Count == 0) continue;
                measured++;

                var kerb = row.GapByHeight[0].y;
                if (kerb >= 0f && kerb >= ShellOpeningRunMeters) openAtKerb++;
                else closedAtKerb++;

                if (printed >= 10) continue;

                printed++;
                builder.Append("  " + row.Name + " gap(m) by height: ");
                for (var h = 0; h < row.GapByHeight.Count; h++)
                {
                    var height = row.GapByHeight[h].x;
                    var gap = row.GapByHeight[h].y;
                    builder.Append(height.ToString("F2")).Append('m');
                    builder.Append(gap < 0f ? "=n/a " : "=" + gap.ToString("F2") + " ");
                }

                builder.AppendLine(kerb >= ShellOpeningRunMeters
                    ? " <- OPEN AT THE GROUND"
                    : " <- closed at the ground");
            }

            builder.AppendLine("  measured=" + measured + " closedAtGround=" + closedAtKerb
                               + " openAtGround=" + openAtKerb + " (heights " +
                               string.Join(",", ShellGapProfileHeightsMeters) + "m)");

            if (measured == 0)
            {
                builder.AppendLine("  NOT MEASURED: no readable shell mesh.");
                return;
            }

            if (closedAtKerb == measured)
            {
                builder.AppendLine("  >>> Every shell's wall ring is CLOSED at the ground, so the openings are windows");
                builder.AppendLine("      and modelling gaps rather than ways in. A shell blocker walls the ground floor");
                builder.AppendLine("      off completely, which is the same outcome the footprint box gave for the walls -");
                builder.AppendLine("      and unlike the box it leaves the door-height geometry to speak for itself.");
                return;
            }

            builder.AppendLine("  >>> " + openAtKerb + " of " + measured + " shells are OPEN at ground level, so a shell");
            builder.AppendLine("      blocker leaves a route in at those. Check the height column that closes before calling");
            builder.AppendLine("      it a doorway.");
        }

        private static void AppendShellGeometryVerdict(StringBuilder builder, List<ShellGeometryRow> rows)
        {
            builder.AppendLine();
            builder.AppendLine("[what the fix can rely on]");

            var readable = 0;
            var collidersOnLayer = 0;
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].IsReadable) readable++;
                collidersOnLayer += rows[i].CollidersOnBlockerLayer;
            }

            builder.AppendLine("  shellColliderFeasible=" + (readable > 0 ? "yes" : "NO")
                               + " (readable " + readable + " of " + rows.Count + ")");
            builder.AppendLine("  collidersAlreadyOnBlockerLayer=" + collidersOnLayer);
            builder.AppendLine("  A shell blocker is feasible exactly when the mesh can be read. Re-run this after any");
            builder.AppendLine("  proxy re-bake: WriteMeshAsset writes the mesh through AssetDatabase.CreateAsset, and");
            builder.AppendLine("  readability is a property of that write, not of the prefab.");
        }
    }
}
#endif
