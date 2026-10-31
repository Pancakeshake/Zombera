using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>Variable-width road strips used to taper highway asphalt into tunnel apertures.</summary>
    public static partial class RoadMeshBuilder
    {
        public static Mesh BuildVariableWidthStripMeshWithHeightSampler(
            List<Vector2> polylineXZ,
            Func<Vector2, float> sampleWidth,
            Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile = 4f)
        {
            if (polylineXZ == null || polylineXZ.Count < 2 || sampleWidth == null || sampleHeight == null)
                return null;

            var samples = ResamplePolyline(polylineXZ, 4f);
            if (samples.Count < 2)
                return null;

            return BuildVariableWidthStrip(samples, sampleWidth, sampleHeight, uvWorldUnitsPerTile);
        }

        private static Mesh BuildVariableWidthStrip(
            IReadOnlyList<Vector2> samples,
            Func<Vector2, float> sampleWidth,
            Func<Vector2, float> sampleHeight,
            float uvWorldUnitsPerTile)
        {
            var verts = new List<Vector3>(samples.Count * 2);
            var uvs = new List<Vector2>(samples.Count * 2);
            var uvs1 = new List<Vector3>(samples.Count * 2);
            var tris = new List<int>((samples.Count - 1) * 6);
            var tile = Mathf.Max(0.25f, uvWorldUnitsPerTile);

            var alongMeters = 0f;
            for (var i = 0; i < samples.Count; i++)
            {
                if (i > 0)
                    alongMeters += Vector2.Distance(samples[i - 1], samples[i]);
                AppendVariableWidthPair(samples, i, sampleWidth, sampleHeight, tile, alongMeters, verts, uvs, uvs1);
            }
            AppendStripTriangles(verts, samples.Count, tris);

            var mesh = new Mesh { name = "RoadStripVariableWidth" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uvs1);
            mesh.SetTriangles(tris, 0, true);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AppendVariableWidthPair(
            IReadOnlyList<Vector2> samples,
            int index,
            Func<Vector2, float> sampleWidth,
            Func<Vector2, float> sampleHeight,
            float tile,
            float alongMeters,
            List<Vector3> verts,
            List<Vector2> uvs,
            List<Vector3> uvs1)
        {
            var point = samples[index];
            var tangent = ResolveTangent(samples, index);
            var right = new Vector2(tangent.y, -tangent.x);
            var halfWidth = Mathf.Max(0.5f, sampleWidth(point)) * 0.5f;
            var leftOffset = -right * halfWidth;
            var rightOffset = right * halfWidth;

            // Miter limit and per-corner height, identical in purpose to the fixed-width strip builder:
            // a corner may not step further back along travel than a fraction of the adjoining segment,
            // and each corner takes the height sampled at its own XZ instead of the centreline's.
            var hasPrev = index > 0;
            var hasNext = index < samples.Count - 1;
            var dIn = hasPrev ? (point - samples[index - 1]).normalized : tangent;
            var dOut = hasNext ? (samples[index + 1] - point).normalized : tangent;
            var lenIn = hasPrev ? Vector2.Distance(samples[index - 1], point) : float.MaxValue;
            var lenOut = hasNext ? Vector2.Distance(point, samples[index + 1]) : float.MaxValue;
            var turn = MiterPinch(dIn, dOut);
            leftOffset *= turn;
            rightOffset *= turn;
            leftOffset = ClampMiterStep(leftOffset, dIn, lenIn);
            leftOffset = ClampMiterStep(leftOffset, dOut, lenOut);
            rightOffset = ClampMiterStep(rightOffset, dIn, lenIn);
            rightOffset = ClampMiterStep(rightOffset, dOut, lenOut);

            var leftXZ = point + leftOffset;
            var rightXZ = point + rightOffset;
            verts.Add(new Vector3(leftXZ.x, sampleHeight(leftXZ), leftXZ.y));
            verts.Add(new Vector3(rightXZ.x, sampleHeight(rightXZ), rightXZ.y));
            uvs.Add(leftXZ / tile);
            uvs.Add(rightXZ / tile);
            // See RoadMeshBuilder.MeshBuild.cs for the TEXCOORD1 contract.
            uvs1.Add(new Vector3(-1f, alongMeters, halfWidth));
            uvs1.Add(new Vector3(1f, alongMeters, halfWidth));
        }

        private static Vector2 ResolveTangent(IReadOnlyList<Vector2> samples, int index)
        {
            Vector2 tangent;
            if (index == 0)
                tangent = samples[1] - samples[0];
            else if (index == samples.Count - 1)
                tangent = samples[index] - samples[index - 1];
            else
                tangent = samples[index + 1] - samples[index - 1];
            return tangent.sqrMagnitude > 0.0001f ? tangent.normalized : Vector2.up;
        }

        private static void AppendStripTriangles(List<Vector3> verts, int sampleCount, List<int> tris)
        {
            for (var i = 0; i < sampleCount - 1; i++)
            {
                var i0 = i * 2;
                AddUpwardTriangle(verts, tris, i0, i0 + 2, i0 + 1);
                AddUpwardTriangle(verts, tris, i0 + 2, i0 + 3, i0 + 1);
            }
        }
    }
}
