using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Continuous pale sidewalk crossing strips across commercial driveway mouths (with sloped
    ///     verge skirts stitched smoothly to terrain so no vertical lip forms) and residential
    ///     front-walk-to-landing joins that bridge height differences with zero grass gap.
    /// </summary>
    public static partial class DrivewayApronPlacer
    {
        public const float ContinuousSidewalkWidthMeters = 2.0f;
        public const float VergeSkirtWidthMeters = 0.85f;
        public const float LandingJoinOverlapMeters = 0.35f;
        public const float MaxStepFreeSlopeMeters = 0.14f;

        /// <summary>
        ///     Builds a continuous level pale sidewalk mesh spanning across a commercial driveway mouth
        ///     with a sloped outer verge skirt stitched smoothly down into terrain height (no exposed vertical lip).
        /// </summary>
        public static Mesh BuildContinuousDrivewaySidewalkMesh(
            SidewalkDrivewayCrossing crossing,
            Func<Vector2, float> resolveHeight,
            float sidewalkWidthMeters = ContinuousSidewalkWidthMeters,
            float vergeSkirtMeters = VergeSkirtWidthMeters,
            float surfaceLiftMeters = 0.04f)
        {
            if (resolveHeight == null || crossing.BoundsXZ.width < 0.5f || crossing.BoundsXZ.height < 0.5f)
                return null;

            var outward = crossing.HasStreetEdge
                ? crossing.OutwardDirXZ.normalized
                : (crossing.RampAlongX ? Vector2.down : Vector2.left);
            var along = new Vector2(-outward.y, outward.x);
            var openingWidth = crossing.RampAlongX ? crossing.BoundsXZ.width : crossing.BoundsXZ.height;
            var halfSpan = openingWidth * 0.5f + 0.5f;
            var origin = crossing.HasStreetEdge ? crossing.StreetEdgeCenterXZ : crossing.BoundsXZ.center;

            // Level walking strip sits at the average of the two curb-edge sidewalk elevations so
            // pedestrians never drop through a trench across the commercial driveway mouth.
            var startXZ = origin - along * halfSpan;
            var endXZ = origin + along * halfSpan;
            var yWalkA = resolveHeight(startXZ + outward * (sidewalkWidthMeters * 0.5f)) + surfaceLiftMeters;
            var yWalkB = resolveHeight(endXZ + outward * (sidewalkWidthMeters * 0.5f)) + surfaceLiftMeters;

            var stations = Mathf.Max(3, Mathf.CeilToInt((halfSpan * 2f) / 1.5f) + 1);
            var verts = new List<Vector3>(stations * 4);
            var uvs = new List<Vector2>(stations * 4);
            var tris = new List<int>((stations - 1) * 18);

            for (var s = 0; s < stations; s++)
            {
                var u = (float)s / (stations - 1);
                var baseXZ = Vector2.Lerp(startXZ, endXZ, u);
                var yLevel = Mathf.Lerp(yWalkA, yWalkB, u);

                var pLot = baseXZ;
                var pWalkIn = baseXZ + outward * 0.05f;
                var pWalkOut = baseXZ + outward * sidewalkWidthMeters;
                var pVerge = baseXZ + outward * (sidewalkWidthMeters + vergeSkirtMeters);

                // Inner edge meets lot paving smoothly; outer verge skirt stitches directly to terrain.
                var yLot = Mathf.Min(yLevel, resolveHeight(pLot) + surfaceLiftMeters);
                var yVerge = resolveHeight(pVerge) - 0.02f;

                verts.Add(new Vector3(pLot.x, yLot, pLot.y));
                verts.Add(new Vector3(pWalkIn.x, yLevel, pWalkIn.y));
                verts.Add(new Vector3(pWalkOut.x, yLevel, pWalkOut.y));
                verts.Add(new Vector3(pVerge.x, yVerge, pVerge.y));

                var vCoord = u * (halfSpan * 2f) * 0.5f;
                uvs.Add(new Vector2(0f, vCoord));
                uvs.Add(new Vector2(0.05f, vCoord));
                uvs.Add(new Vector2(0.80f, vCoord));
                uvs.Add(new Vector2(1f, vCoord));
            }

            for (var s = 0; s < stations - 1; s++)
            {
                var r0 = s * 4;
                var r1 = (s + 1) * 4;
                for (var strip = 0; strip < 3; strip++)
                {
                    AddUpwardQuad(verts, tris, r0 + strip, r1 + strip, r1 + strip + 1, r0 + strip + 1);
                }
            }

            var mesh = new Mesh { name = "ContinuousDrivewaySidewalk" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        ///     Builds a residential front-walk mesh from the street sidewalk directly into the house
        ///     front landing endpoint (<paramref name="landingEdgeXZ"/> + overlap), inserting a graded
        ///     transition / step ramp whenever landing height differs from sidewalk ground height.
        /// </summary>
        public static Mesh BuildFrontWalkToLandingMesh(
            Vector2 sidewalkJoinXZ,
            Vector2 landingEdgeXZ,
            float walkWidthMeters,
            Func<Vector2, float> resolveHeight,
            float landingTopY,
            float surfaceLiftMeters = 0.04f)
        {
            if (resolveHeight == null || walkWidthMeters < 0.5f)
                return null;

            var delta = landingEdgeXZ - sidewalkJoinXZ;
            var len = delta.magnitude;
            if (len < 0.25f)
                return null;

            var dir = delta / len;
            var right = new Vector2(-dir.y, dir.x) * (walkWidthMeters * 0.5f);
            // Overlap both ends slightly so neither the sidewalk nor the front landing shows a turf seam.
            var startXZ = sidewalkJoinXZ - dir * 0.20f;
            var endXZ = landingEdgeXZ + dir * LandingJoinOverlapMeters;
            var totalLen = Vector2.Distance(startXZ, endXZ);

            var steps = Mathf.Max(3, Mathf.CeilToInt(totalLen / 1.25f) + 1);
            var yStart = resolveHeight(startXZ) + surfaceLiftMeters;
            var yEnd = Mathf.Max(landingTopY, resolveHeight(endXZ) + surfaceLiftMeters);

            var verts = new List<Vector3>(steps * 2);
            var uvs = new List<Vector2>(steps * 2);
            var tris = new List<int>((steps - 1) * 6);

            for (var i = 0; i < steps; i++)
            {
                var t = (float)i / (steps - 1);
                var p = Vector2.Lerp(startXZ, endXZ, t);
                var groundY = resolveHeight(p) + surfaceLiftMeters;
                var rampY = Mathf.Lerp(yStart, yEnd, Mathf.SmoothStep(0f, 1f, t));
                var y = Mathf.Max(groundY, rampY);

                var l = p - right;
                var r = p + right;
                verts.Add(new Vector3(l.x, y, l.y));
                verts.Add(new Vector3(r.x, y, r.y));
                uvs.Add(new Vector2(0f, t * totalLen));
                uvs.Add(new Vector2(1f, t * totalLen));
            }

            for (var i = 0; i < steps - 1; i++)
            {
                var row = i * 2;
                AddUpwardQuad(verts, tris, row, row + 2, row + 3, row + 1);
            }

            var mesh = new Mesh { name = "ResidentialFrontWalkLandingJoin" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddUpwardQuad(List<Vector3> verts, List<int> tris, int a, int b, int c, int d)
        {
            AddUpwardTri(verts, tris, a, b, c);
            AddUpwardTri(verts, tris, a, c, d);
        }

        private static void AddUpwardTri(List<Vector3> verts, List<int> tris, int a, int b, int c)
        {
            var cross = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (cross.y < 0f)
            {
                tris.Add(a);
                tris.Add(c);
                tris.Add(b);
            }
            else
            {
                tris.Add(a);
                tris.Add(b);
                tris.Add(c);
            }
        }
    }
}
