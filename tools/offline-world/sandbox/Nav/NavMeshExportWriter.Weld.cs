// NavMeshExportWriter.Weld.cs — the weld itself: the EXACT/NEAR split, the near-merge DISTANCE peak and
// the degenerate-triangle refusal.
//
// Split out of NavMeshExportWriter.cs so both files stay under the repo's 500-line rule (AGENTS.md §2), and
// the vertex/triangle passes are separate methods so each stays well under cognitive complexity 15.
// Brief 68: the guard is the largest max-axis distance of any NEAR merge to its 1 cm cell's FIRST vertex
// (MaxNearMergeMeters), not the near count; the count, the histogram and its per-axis split stay in
// NavMeshExportWeldMeasure.cs and are used only by the measure-only path.

using System;
using System.Collections.Generic;
using System.Globalization;

namespace Zombera.Sandbox.Nav
{
    internal static partial class NavMeshExportWriter
    {
        /// <summary>
        ///     Deduplicates vertices by their 1 cm key while keeping first-seen order. Each tile's own new
        ///     vertices stay a contiguous block, so <c>vertexStart</c> describes the vertices that tile
        ///     contributed; a seam shared with an earlier tile is referenced across ranges (as a global
        ///     welded mesh must). A merge counts as EXACT when the vertex agrees with the cell's first vertex
        ///     within <see cref="NavMeshExportFormat.WeldExactToleranceMeters"/> on every axis, and as NEAR
        ///     otherwise; the largest NEAR distance is tracked on the welded export for the guard, while the
        ///     COUNT is reported only. The kept vertex and its bytes are the first one either way, so the
        ///     welded output is unchanged.
        /// </summary>
        public static NavMeshExport Weld(NavMeshExport source, out int inputVertices, out int exactMerges,
            out int nearMerges)
        {
            return WeldMeasured(source, out inputVertices, out exactMerges, out nearMerges, null);
        }

        /// <summary>
        ///     The same weld, optionally recording the near merge distances into <paramref name="measure"/>.
        ///     A null measure is the normal path: it still tracks the largest near-merge distance and its tile
        ///     in two fields and one float, with no allocation, and the welded bytes are identical either way.
        ///     No guard is checked here (the caller decides what to do with the distance).
        /// </summary>
        public static NavMeshExport WeldMeasured(NavMeshExport source, out int inputVertices,
            out int exactMerges, out int nearMerges, NavWeldMeasure measure)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            inputVertices = source.Vertices.Count;
            exactMerges = 0;
            nearMerges = 0;
            var welded = CreateWeldTarget(source);
            var remap = WeldVertices(source, welded, measure, inputVertices, ref exactMerges, ref nearMerges);
            WeldTriangles(source, welded, remap, inputVertices);
            welded.Links.AddRange(source.Links);
            welded.Doors.AddRange(source.Doors);

            // The fixture's tiles list their own triangle ranges; weld kept triangle order, so copy those
            // verbatim from the source and only verify they cover the list.
            ValidateTriangleRanges(source, welded);
            CheckMergeAccounting(welded, inputVertices, exactMerges, nearMerges);

            if (measure != null)
            {
                measure.InputVertices = inputVertices;
                measure.ExactMerges = exactMerges;
                measure.NearMerges = nearMerges;
            }

            return welded;
        }

        /// <summary>Runs the weld only to measure it: no bin, no sidecar, no guard check.</summary>
        public static NavWeldMeasure Measure(NavMeshExport source)
        {
            var measure = new NavWeldMeasure();
            WeldMeasured(source, out _, out _, out _, measure);
            return measure;
        }

        private static NavMeshExport CreateWeldTarget(NavMeshExport source)
        {
            return new NavMeshExport
            {
                Seed = source.Seed,
                CacheVersion = source.CacheVersion,
                AgentType = source.AgentType,
                Flags = source.Flags,
                SettingsFingerprint = source.SettingsFingerprint,
                BlockerDigest = source.BlockerDigest
            };
        }

        /// <summary>
        ///     The tile pass: fills <paramref name="welded"/>'s vertices and tile rows and returns the
        ///     source-index to welded-index remap the triangle pass needs.
        /// </summary>
        private static uint[] WeldVertices(NavMeshExport source, NavMeshExport welded, NavWeldMeasure measure,
            int inputVertices, ref int exactMerges, ref int nearMerges)
        {
            var map = new Dictionary<(long X, long Y, long Z), uint>(inputVertices);
            var remap = new uint[inputVertices];
            var nextSourceVertex = 0;
            foreach (var tile in source.Tiles)
            {
                if (tile.VertexStart != nextSourceVertex)
                {
                    throw new FormatException("tile (" + tile.X + "," + tile.Z + ") vertexStart "
                                              + tile.VertexStart + " is not the next source vertex " + nextSourceVertex);
                }

                var start = (uint)welded.Vertices.Count;
                var end = tile.VertexStart + tile.VertexCount;
                if (end > (uint)inputVertices) throw new FormatException("tile vertex range exceeds the vertex list");
                for (var index = (int)tile.VertexStart; index < (int)end; index++)
                {
                    var vertex = source.Vertices[index];
                    var key = NavMeshExportFormat.WeldKey(vertex.X, vertex.Y, vertex.Z);
                    if (!map.TryGetValue(key, out var assigned))
                    {
                        assigned = (uint)welded.Vertices.Count;
                        map.Add(key, assigned);
                        welded.Vertices.Add(vertex);
                    }
                    else
                    {
                        AccountMerge(welded, vertex, assigned, tile, measure, ref exactMerges, ref nearMerges);
                    }

                    remap[index] = assigned;
                }

                welded.Tiles.Add(tile with
                {
                    VertexStart = start,
                    VertexCount = (uint)welded.Vertices.Count - start
                });
                nextSourceVertex = (int)end;
            }

            if (nextSourceVertex != inputVertices)
            {
                throw new FormatException("tile vertex ranges cover " + nextSourceVertex + " of "
                                          + inputVertices + " vertices");
            }

            return remap;
        }

        /// <summary>
        ///     Books an existing-cell vertex as an EXACT or NEAR merge and, for a NEAR one, keeps the largest
        ///     distance and the tile that produced it - the guard's two values, with no allocation.
        /// </summary>
        private static void AccountMerge(NavMeshExport welded, NavVertex vertex, uint assigned, NavTile tile,
            NavWeldMeasure measure, ref int exactMerges, ref int nearMerges)
        {
            if (IsExactMerge(vertex, welded.Vertices[(int)assigned]))
            {
                exactMerges++;
                return;
            }

            nearMerges++;
            var distance = MaxAxisDistance(vertex, welded.Vertices[(int)assigned]);
            if (distance > welded.WeldNearMaxMeters)
            {
                welded.WeldNearMaxMeters = distance;
                welded.WeldNearMaxTileX = tile.X;
                welded.WeldNearMaxTileZ = tile.Z;
            }

            measure?.AddNearMerge(vertex, welded.Vertices[(int)assigned], tile.X, tile.Z);
        }

        /// <summary>
        ///     The triangle pass, after the remap is complete; per-tile tri ranges stay valid because welding
        ///     never reorders or drops a triangle. Refuses a triangle the weld collapses to two equal indices.
        /// </summary>
        private static void WeldTriangles(NavMeshExport source, NavMeshExport welded, uint[] remap,
            int inputVertices)
        {
            for (var index = 0; index < source.Triangles.Count; index++)
            {
                var triangle = source.Triangles[index];
                if (triangle.A >= inputVertices || triangle.B >= inputVertices || triangle.C >= inputVertices)
                {
                    throw new FormatException("triangle " + index + " references a vertex outside the list");
                }

                var a = remap[triangle.A];
                var b = remap[triangle.B];
                var c = remap[triangle.C];
                if (BecameDegenerate(a, b, c, triangle))
                {
                    throw new FormatException("weld produced a degenerate triangle " + index + " (" + a + ","
                                              + b + "," + c + ") in tile "
                                              + TriangleTile(welded, index)
                                              + ": two or three corners landed in the same 1 cm cell");
                }

                welded.Triangles.Add(new NavTriangle(a, b, c, triangle.Area));
            }
        }

        /// <summary>Every source vertex that vanished must have been booked as an EXACT or NEAR merge.</summary>
        private static void CheckMergeAccounting(NavMeshExport welded, int inputVertices, int exactMerges,
            int nearMerges)
        {
            var merged = inputVertices - welded.Vertices.Count;
            if (exactMerges + nearMerges != merged)
            {
                throw new FormatException("weld accounted for " + (exactMerges + nearMerges) + " of "
                                          + merged + " merges");
            }
        }

        /// <summary>
        ///     True when the merged vertex agrees with the cell's FIRST vertex within 1e-4 m on every axis;
        ///     bit-identical duplicates pass trivially. Anything else is a near merge (a genuine collapse).
        /// </summary>
        private static bool IsExactMerge(NavVertex vertex, NavVertex first)
        {
            const double tolerance = NavMeshExportFormat.WeldExactToleranceMeters;
            return Math.Abs((double)vertex.X - first.X) <= tolerance
                   && Math.Abs((double)vertex.Y - first.Y) <= tolerance
                   && Math.Abs((double)vertex.Z - first.Z) <= tolerance;
        }

        /// <summary>The near merge's error: the largest per-axis distance to the cell's first vertex.</summary>
        private static double MaxAxisDistance(NavVertex vertex, NavVertex first)
        {
            var dx = Math.Abs((double)vertex.X - first.X);
            var dy = Math.Abs((double)vertex.Y - first.Y);
            var dz = Math.Abs((double)vertex.Z - first.Z);
            return Math.Max(dx, Math.Max(dy, dz));
        }

        /// <summary>
        ///     True when the WELD collapsed a non-degenerate source triangle (two corners now share one welded
        ///     index). A source triangle that was already degenerate is left alone: it is not the weld's doing.
        /// </summary>
        private static bool BecameDegenerate(uint a, uint b, uint c, NavTriangle source)
        {
            var weldedDegenerate = a == b || b == c || a == c;
            var sourceDegenerate = source.A == source.B || source.B == source.C || source.A == source.C;
            return weldedDegenerate && !sourceDegenerate;
        }

        /// <summary>The tile row whose triangle range owns <paramref name="triangleIndex"/>, for error text.</summary>
        private static string TriangleTile(NavMeshExport welded, int triangleIndex)
        {
            foreach (var tile in welded.Tiles)
            {
                if (triangleIndex >= tile.TriStart && triangleIndex < tile.TriStart + tile.TriCount)
                    return "(" + tile.X + "," + tile.Z + ")";
            }

            return "(unknown)";
        }

        /// <summary>Invariant metre text for the guard's error message, so a culture cannot change it.</summary>
        private static string Meters(double value)
        {
            return value.ToString("0.000000", CultureInfo.InvariantCulture);
        }

        private static void ValidateTriangleRanges(NavMeshExport source, NavMeshExport welded)
        {
            foreach (var tile in source.Tiles)
            {
                if (tile.TriStart + tile.TriCount > (uint)welded.Triangles.Count)
                {
                    throw new FormatException("tile (" + tile.X + "," + tile.Z + ") triangle range exceeds the list");
                }
            }

            var covered = 0u;
            foreach (var tile in welded.Tiles) covered += tile.TriCount;
            if (covered != welded.Triangles.Count)
            {
                throw new FormatException("tile triangle ranges cover " + covered + " of "
                                          + welded.Triangles.Count + " triangles");
            }
        }
    }
}
