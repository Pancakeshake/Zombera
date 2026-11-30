using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    public static partial class RoadMeshBuilder
    {
        private static Mesh BuildStripMesh(Terrain terrain, List<Vector2> polylineXZ, float widthMeters)
        {
            if (terrain == null || terrain.terrainData == null) return null;
            if (polylineXZ == null || polylineXZ.Count < 2) return null;

            var originY = terrain.transform.position.y;
            var half = Mathf.Max(0.5f, widthMeters) * 0.5f;
            var samples = ResamplePolyline(polylineXZ, Mathf.Clamp(widthMeters * 0.35f, 2.5f, 8f));
            if (samples.Count < 2) return null;

            var verts = new List<Vector3>(samples.Count * 2);
            var uvs = new List<Vector2>(samples.Count * 2);
            var uvs1 = new List<Vector3>(samples.Count * 2);
            var tris = new List<int>((samples.Count - 1) * 6);

            var totalLen = 0f;
            for (var i = 1; i < samples.Count; i++) totalLen += Vector2.Distance(samples[i - 1], samples[i]);
            totalLen = Mathf.Max(0.01f, totalLen);

            var u = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                var p = samples[i];
                var wpos = new Vector3(p.x, 0f, p.y);

                ComputeClampedStripEdges(samples, i, half, out var leftOff, out var rightOff);
                var leftXZ = p + leftOff;
                var rightXZ = p + rightOff;
                var yCenter = terrain.SampleHeight(wpos) + originY + 0.15f;
                var yL = Mathf.Max(yCenter, terrain.SampleHeight(new Vector3(leftXZ.x, 0f, leftXZ.y)) + originY + 0.12f);
                var yR = Mathf.Max(yCenter, terrain.SampleHeight(new Vector3(rightXZ.x, 0f, rightXZ.y)) + originY + 0.12f);
                var left = new Vector3(leftXZ.x, yL, leftXZ.y);
                var rightV = new Vector3(rightXZ.x, yR, rightXZ.y);

                if (i > 0) u += Vector2.Distance(samples[i - 1], p) / totalLen;

                verts.Add(left);
                verts.Add(rightV);
                uvs.Add(new Vector2(0f, u));
                uvs.Add(new Vector2(1f, u));
                uvs1.Add(new Vector3(-1f, u * totalLen, half));
                uvs1.Add(new Vector3(1f, u * totalLen, half));
            }

            for (var i = 0; i < samples.Count - 1; i++)
            {
                var i0 = i * 2;
                AddUpwardTriangle(verts, tris, i0, i0 + 2, i0 + 1);
                AddUpwardTriangle(verts, tris, i0 + 2, i0 + 3, i0 + 1);
            }

            var mesh = new Mesh { name = "RoadStrip" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uvs1);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void ComputeClampedStripEdges(
            List<Vector2> samples, int i, float half, out Vector2 leftOff, out Vector2 rightOff)
        {
            var p = samples[i];
            var tangent = i switch
            {
                0 => (ToV3(samples[1]) - ToV3(samples[0])).normalized,
                _ when i == samples.Count - 1 => (ToV3(samples[i]) - ToV3(samples[^2])).normalized,
                _ => (ToV3(samples[i + 1]) - ToV3(samples[i - 1])).normalized
            };
            if (tangent.sqrMagnitude < 0.0001f) tangent = Vector3.forward;
            var right = Vector3.Cross(Vector3.up, tangent).normalized;
            var right2 = new Vector2(right.x, right.z);
            var dIn = i > 0 ? (p - samples[i - 1]).normalized : new Vector2(tangent.x, tangent.z);
            var dOut = i < samples.Count - 1 ? (samples[i + 1] - p).normalized : new Vector2(tangent.x, tangent.z);
            var lenIn = i > 0 ? Vector2.Distance(samples[i - 1], p) : float.MaxValue;
            var lenOut = i < samples.Count - 1 ? Vector2.Distance(p, samples[i + 1]) : float.MaxValue;
            var pinch = MiterPinch(dIn, dOut);
            leftOff = ClampMiterStep(ClampMiterStep(-right2 * (half * pinch), dIn, lenIn), dOut, lenOut);
            rightOff = ClampMiterStep(ClampMiterStep(right2 * (half * pinch), dIn, lenIn), dOut, lenOut);
        }

        private static Vector3 ToV3(Vector2 xz) => new Vector3(xz.x, 0f, xz.y);

        /// <summary>Fraction of an adjoining segment a corner offset may step backward along travel.</summary>
        private const float MiterStepFraction = 0.45f;

        /// <summary>
        ///     Width scale for a corner, ramping from 1 at 90 degrees of turn to 0 at a full reversal.
        ///     This is the miter limit: it is the widest band whose inner and outer corners can still be
        ///     joined without the quad crossing itself.
        /// </summary>
        private static float MiterPinch(Vector2 incoming, Vector2 outgoing)
        {
            var dot = Vector2.Dot(incoming.normalized, outgoing.normalized);
            return Mathf.Clamp01((1f + dot) * 2f);
        }

        /// <summary>
        ///     Limits a corner offset's component opposite <paramref name="direction" /> to a fraction of
        ///     <paramref name="segmentMeters" />. A step longer than the segment puts the corner behind the
        ///     previous cross-section, which is what reverses a quad's winding at a sharp turn; pulling it
        ///     forward keeps the quad convex. Straight runs and gentle curves are untouched.
        /// </summary>
        private static Vector2 ClampMiterStep(Vector2 offset, Vector2 direction, float segmentMeters)
        {
            if (segmentMeters <= 0.0001f || segmentMeters == float.MaxValue)
                return offset;

            var along = offset.x * direction.x + offset.y * direction.y;
            var limit = -MiterStepFraction * segmentMeters;
            if (along >= limit)
                return offset;

            return offset - direction * (along - limit);
        }

        /// <summary>
        ///     Emits a triangle only when it faces up. A residual reversed quad - a hairpin the miter limit
        ///     could not pinch without collapsing the whole cross-section - is dropped rather than shipped
        ///     inverted; a downward face renders as a hole from above and as a black shard from below, which
        ///     is worse than the missing sliver. Also keeps degenerate (zero-area) slivers out of the mesh.
        /// </summary>
        private static void AddUpwardTriangle(List<Vector3> verts, List<int> tris, int a, int b, int c)
        {
            var cross = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (cross.magnitude * 0.5f < 1e-6f || cross.y <= 0f)
                return;

            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
        }

        private static Mesh BuildStripMeshFromPolylines(
            IReadOnlyList<Vector3> sourceMarkers,
            List<Vector2> polylineXZ,
            float widthMeters)
        {
            if (sourceMarkers == null || sourceMarkers.Count < 2 || polylineXZ == null || polylineXZ.Count < 2) return null;

            var half = Mathf.Max(0.5f, widthMeters) * 0.5f;
            var samples = ResamplePolyline(polylineXZ, Mathf.Clamp(widthMeters * 0.35f, 2.5f, 8f));
            if (samples.Count < 2) return null;

            var verts = new List<Vector3>(samples.Count * 2);
            var uvs = new List<Vector2>(samples.Count * 2);
            var uvs1 = new List<Vector3>(samples.Count * 2);
            var tris = new List<int>((samples.Count - 1) * 6);

            var totalLen = 0f;
            for (var i = 1; i < samples.Count; i++) totalLen += Vector2.Distance(samples[i - 1], samples[i]);
            totalLen = Mathf.Max(0.01f, totalLen);

            var u = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                var p = samples[i];
                var wpos = new Vector3(p.x, 0f, p.y);

                ComputeClampedStripEdges(samples, i, half, out var leftOff, out var rightOff);
                var y = SampleClosestMarkerHeight(sourceMarkers, wpos);

                var left = new Vector3(wpos.x + leftOff.x, y, wpos.z + leftOff.y);
                var rightV = new Vector3(wpos.x + rightOff.x, y, wpos.z + rightOff.y);

                if (i > 0) u += Vector2.Distance(samples[i - 1], p) / totalLen;

                verts.Add(left);
                verts.Add(rightV);
                uvs.Add(new Vector2(0f, u));
                uvs.Add(new Vector2(1f, u));
                uvs1.Add(new Vector3(-1f, u * totalLen, half));
                uvs1.Add(new Vector3(1f, u * totalLen, half));
            }

            for (var i = 0; i < samples.Count - 1; i++)
            {
                var i0 = i * 2;
                AddUpwardTriangle(verts, tris, i0, i0 + 2, i0 + 1);
                AddUpwardTriangle(verts, tris, i0 + 2, i0 + 3, i0 + 1);
            }

            var mesh = new Mesh { name = "SidewalkStrip" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uvs1);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh BuildStripMeshWithHeightSampler(
            List<Vector2> polylineXZ,
            float widthMeters,
            System.Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile = 0f,
            System.Func<Vector2, float> sampleGround = null,
            float groundClearanceMeters = 0f) =>
            BuildStripMeshWithHeightSampler(polylineXZ, widthMeters, sampleHeight, uvWorldUnitsPerTile,
                sampleGround, groundClearanceMeters, false);

        internal static Mesh BuildStripMeshWithHeightSampler(
            List<Vector2> polylineXZ, float widthMeters, System.Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile, System.Func<Vector2, float> sampleGround,
            float groundClearanceMeters, bool levelCrossSections)
        {
            if (polylineXZ == null || polylineXZ.Count < 2 || sampleHeight == null)
                return null;

            var half = Mathf.Max(0.5f, widthMeters) * 0.5f;
            return BuildStripMeshWithHeightSampler(
                polylineXZ, half, half, sampleHeight, uvWorldUnitsPerTile, 0, sampleGround, groundClearanceMeters,
                levelCrossSections);
        }

        private static Mesh BuildStripMeshWithHeightSampler(
            List<Vector2> polylineXZ,
            float innerOffsetMeters,
            float outerOffsetMeters,
            System.Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile,
            int sideSign = 0,
            System.Func<Vector2, float> sampleGround = null,
            float groundClearanceMeters = 0f,
            bool levelCrossSections = false)
        {
            if (polylineXZ == null || polylineXZ.Count < 2 || sampleHeight == null)
                return null;

            var symmetricHalf = innerOffsetMeters > 0f && Mathf.Approximately(innerOffsetMeters, outerOffsetMeters);
            var useCenterlineOffsets = sideSign != 0;
            var half = symmetricHalf ? innerOffsetMeters : (outerOffsetMeters - innerOffsetMeters) * 0.5f;
            var tile = Mathf.Max(0.25f, uvWorldUnitsPerTile);
            var useWorldTiling = tile > 0f;
            var useWorldPositionUvs = useWorldTiling && !useCenterlineOffsets;

            var samples = symmetricHalf
                ? ResamplePolyline(polylineXZ, Mathf.Clamp(half * 0.7f, 2.5f, 8f))
                : polylineXZ;
            if (samples.Count < 2)
                return null;

            var verts = new List<Vector3>(samples.Count * 2);
            var uvs = new List<Vector2>(samples.Count * 2);
            var uvs1 = new List<Vector3>(samples.Count * 2);
            var tris = new List<int>((samples.Count - 1) * 6);

            var normalizedUvTotalLen = 0f;
            if (!useWorldPositionUvs && !useWorldTiling)
            {
                for (var j = 1; j < samples.Count; j++)
                    normalizedUvTotalLen += Vector2.Distance(samples[j - 1], samples[j]);
                normalizedUvTotalLen = Mathf.Max(0.01f, normalizedUvTotalLen);
            }

            var alongMeters = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                var p = samples[i];
                Vector3 tangent = i switch
                {
                    0 => (ToV3(samples[1]) - ToV3(samples[0])).normalized,
                    _ when i == samples.Count - 1 => (ToV3(samples[i]) - ToV3(samples[^2])).normalized,
                    _ => (ToV3(samples[i + 1]) - ToV3(samples[i - 1])).normalized
                };

                if (tangent.sqrMagnitude < 0.0001f)
                    tangent = Vector3.forward;

                var right = Vector3.Cross(Vector3.up, tangent).normalized;
                var right2 = new Vector2(right.x, right.z);
                Vector2 innerOffset;
                Vector2 outerOffset;
                if (useCenterlineOffsets)
                {
                    var sign = sideSign < 0 ? -1f : 1f;
                    innerOffset = right2 * (innerOffsetMeters * sign);
                    outerOffset = right2 * (outerOffsetMeters * sign);
                }
                else
                {
                    innerOffset = -right2 * half;
                    outerOffset = right2 * half;
                }

                // MITER LIMIT. At a sharp turn the inner corner's offset has a component pointing BACK along the
                // travel direction. When that backward step is larger than the segment it joins, the corner lands
                // behind the previous cross-section and the quad between them reverses - the flipped triangles.
                // Clamp that step to a fraction of each adjoining segment, so the band pinches at the corner
                // instead of folding through itself. Only the backward component is touched, and only when it
                // exceeds the limit, so a straight or gently curving run keeps its exact width and profile.
                var hasPrev = i > 0;
                var hasNext = i < samples.Count - 1;
                var dIn = hasPrev ? (p - samples[i - 1]).normalized : new Vector2(tangent.x, tangent.z);
                var dOut = hasNext ? (samples[i + 1] - p).normalized : new Vector2(tangent.x, tangent.z);
                var lenIn = hasPrev ? Vector2.Distance(samples[i - 1], p) : float.MaxValue;
                var lenOut = hasNext ? Vector2.Distance(p, samples[i + 1]) : float.MaxValue;

                // A band cannot be as wide as its own corner radius: past roughly 120 degrees of turn the
                // inner edge is longer than the segment it joins, and no offset placement keeps the quad
                // convex. Pinch the band as the turn approaches a reversal (dot -> -1), which keeps the
                // quad convex instead of folding it. Straight runs and ordinary bends stay at full width.
                var turn = MiterPinch(dIn, dOut);
                innerOffset *= turn;
                outerOffset *= turn;

                innerOffset = ClampMiterStep(innerOffset, dIn, lenIn);
                innerOffset = ClampMiterStep(innerOffset, dOut, lenOut);
                outerOffset = ClampMiterStep(outerOffset, dIn, lenIn);
                outerOffset = ClampMiterStep(outerOffset, dOut, lenOut);

                // PER-CORNER HEIGHT. The band used to take the CENTRELINE sample for both corners, so on a
                // cross-sloped bed the downhill corner was held at the centreline height and floated above the
                // ground - measured up to 18.8 m. Sampling each corner's own XZ makes the strip follow the
                // terrain across its width: on a levelled bed the two samples are equal and the band is still
                // flat, and where the bed is not level the surface meets it instead of hanging over it.
                var innerXZ = p + innerOffset;
                var outerXZ = p + outerOffset;
                var innerV = new Vector3(innerXZ.x, sampleHeight(levelCrossSections ? p : innerXZ), innerXZ.y);
                var outerV = new Vector3(outerXZ.x, sampleHeight(levelCrossSections ? p : outerXZ), outerXZ.y);

                // PER-CORNER GROUND CLAMP. Kept as a final raise-only guard: the corner sample above is the
                // caller's design surface (profile + lift, or a graded approach), and this guarantees it can
                // never finish under the ground it spans.
                if (sampleGround != null && groundClearanceMeters > 0f)
                {
                    innerV.y = Mathf.Max(innerV.y, sampleGround(new Vector2(innerV.x, innerV.z)) + groundClearanceMeters);
                    outerV.y = Mathf.Max(outerV.y, sampleGround(new Vector2(outerV.x, outerV.z)) + groundClearanceMeters);
                }

                if (i > 0)
                    alongMeters += Vector2.Distance(samples[i - 1], p);

                // TEXCOORD1 = (acrossSigned, alongMeters, halfWidthMeters).
                //
                // uv0 is world-tiled, so it cannot say where the road centre or its kerbs are, and
                // without that a shader has nowhere to put wheel tracks or lane markings. This
                // channel carries road-relative metres instead: acrossSigned is -1 at the inner edge
                // and +1 at the outer, and halfWidth is the real half-width, so lateral metres from
                // the centreline = acrossSigned * halfWidth. See Zombera/RoadSurface.
                var acrossHalfWidth = Mathf.Abs(half);
                var uv1Inner = new Vector3(-1f, alongMeters, acrossHalfWidth);
                var uv1Outer = new Vector3(1f, alongMeters, acrossHalfWidth);

                float uvAlong;
                float uvAcrossInner;
                float uvAcrossOuter;
                if (useWorldPositionUvs)
                {
                    verts.Add(innerV);
                    verts.Add(outerV);
                    uvs.Add(new Vector2(innerV.x / tile, innerV.z / tile));
                    uvs.Add(new Vector2(outerV.x / tile, outerV.z / tile));
                    uvs1.Add(uv1Inner);
                    uvs1.Add(uv1Outer);
                    continue;
                }

                if (useWorldTiling)
                {
                    uvAlong = alongMeters / tile;
                    uvAcrossInner = 0f;
                    uvAcrossOuter = Mathf.Abs(outerOffsetMeters - innerOffsetMeters) / tile;
                }
                else
                {
                    uvAlong = alongMeters / normalizedUvTotalLen;
                    uvAcrossInner = 0f;
                    uvAcrossOuter = 1f;
                }

                verts.Add(innerV);
                verts.Add(outerV);
                uvs.Add(new Vector2(uvAcrossInner, uvAlong));
                uvs.Add(new Vector2(uvAcrossOuter, uvAlong));
                uvs1.Add(uv1Inner);
                uvs1.Add(uv1Outer);
            }

            for (var i = 0; i < samples.Count - 1; i++)
            {
                var i0 = i * 2;
                AddUpwardTriangle(verts, tris, i0, i0 + 2, i0 + 1);
                AddUpwardTriangle(verts, tris, i0 + 2, i0 + 3, i0 + 1);
            }

            var mesh = new Mesh { name = "RoadStrip" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uvs1);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Mesh BuildAxisAlignedQuadXZ(
            Rect rect,
            System.Func<Vector2, float> sampleHeight,
            float liftMeters = 0f,
            float uvWorldUnitsPerTile = 2f)
        {
            if (sampleHeight == null || rect.width < 0.01f || rect.height < 0.01f)
                return null;

            var tile = Mathf.Max(0.25f, uvWorldUnitsPerTile);
            var corners = new Vector2[4]
            {
                new(rect.xMin, rect.yMin),
                new(rect.xMax, rect.yMin),
                new(rect.xMax, rect.yMax),
                new(rect.xMin, rect.yMax)
            };

            var verts = new Vector3[4];
            for (var i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                verts[i] = new Vector3(c.x, sampleHeight(c) + liftMeters, c.y);
            }

            var uSpan = rect.width / tile;
            var vSpan = rect.height / tile;
            var uvs = new Vector2[4]
            {
                new(0f, 0f),
                new(uSpan, 0f),
                new(uSpan, vSpan),
                new(0f, vSpan)
            };

            var tris = new[] { 0, 2, 1, 0, 3, 2 };
            var mesh = new Mesh { name = "AxisAlignedQuad" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
