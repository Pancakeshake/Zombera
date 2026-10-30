using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The assembly half of the beveled sidewalk/kerb band: turns the pure geometry produced by
    ///     <see cref="TryBuildBeveledBandGeometry" /> into an indexed mesh, and owns the slab-top ribbon.
    /// </summary>
    /// <remarks>
    ///     Split out of <c>RoadMeshBuilder.BeveledBand.cs</c> so that file stays under its length budget
    ///     and so the band's profile, stride and winding can be measured without a native Mesh. Nothing
    ///     about the sweep lives here - this file only assembles what the geometry pass returned.
    /// </remarks>
    public static partial class RoadMeshBuilder
    {
        /// <summary>
        ///     Appends the slab-top ribbon and every triangle of the band, in place.
        /// </summary>
        /// <remarks>
        ///     THE SLAB TOP GETS ITS OWN VERTICES. RecalculateNormals averages every face sharing a vertex,
        ///     so a top vertex shared with the kerb arris or the lot-side roll carries a normal tilted off
        ///     the slab - measured 1.09 degrees at the arris on a flat band at the shipped 0.20 m lift.
        ///     Writing a normal onto the mesh would not survive either: the layer accumulator re-runs
        ///     RecalculateNormals over the combined mesh. Splitting the vertices is the fix that does, and
        ///     it gives the top edges the hard crease the bevel is supposed to have.
        /// </remarks>
        private static void AppendBandTriangles(List<Vector3> verts, List<Vector2> uvs, List<int> tris)
        {
            var ringCount = verts.Count / BeveledBandProfilePoints;
            var topBase = verts.Count;
            for (var i = 0; i < ringCount; i++)
            {
                var ring = i * BeveledBandProfilePoints;
                verts.Add(verts[ring + LotTopProfileIndex]);
                uvs.Add(uvs[ring + LotTopProfileIndex]);
                verts.Add(verts[ring + RoadTopProfileIndex]);
                uvs.Add(uvs[ring + RoadTopProfileIndex]);
            }

            for (var i = 0; i < ringCount - 1; i++)
            {
                var i0 = i * BeveledBandProfilePoints;
                var i1 = (i + 1) * BeveledBandProfilePoints;
                for (var k = 0; k < BeveledBandProfilePoints - 1; k++)
                {
                    // k == the top face's side quad; the ribbon above owns that surface now.
                    if (k == TopFaceProfileIndex)
                        continue;
                    AddQuad(tris, i0 + k, i0 + k + 1, i1 + k + 1, i1 + k);
                }

                var t0 = topBase + i * 2;
                var t1 = topBase + (i + 1) * 2;
                AddQuad(tris, t0, t0 + 1, t1 + 1, t1);
            }
        }

        /// <summary>
        ///     Beveled sidewalk/curb band mesh between two polylines (inner road edge, outer lot edge).
        /// </summary>
        internal static Mesh BuildBeveledBandMeshBetweenPolylines(
            List<Vector2> outerPolyline,
            List<Vector2> innerPolyline,
            Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile,
            float bevelWidthMeters,
            float topLiftMeters,
            float outerEdgeDropMeters,
            float baseHeightMeters = -0.02f,
            float endBevelMeters = 0f,
            BandRampEnds rampEnds = BandRampEnds.None,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings = null,
            float sampleLiftMeters = 0f,
            float crossingTopOffsetMeters = 0f,
            float crossingLengthMultiplier = 1f)
        {
            if (!TryBuildBeveledBandGeometry(
                    outerPolyline, innerPolyline, sampleHeight, uvWorldUnitsPerTile, bevelWidthMeters,
                    topLiftMeters, outerEdgeDropMeters, baseHeightMeters, endBevelMeters, rampEnds,
                    crossings, sampleLiftMeters, crossingTopOffsetMeters, crossingLengthMultiplier,
                    out var verts, out var uvs, out var tris))
                return null;

            var mesh = new Mesh { name = "BeveledSidewalkBand" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
