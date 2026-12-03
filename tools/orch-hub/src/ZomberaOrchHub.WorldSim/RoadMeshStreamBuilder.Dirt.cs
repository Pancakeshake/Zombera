// Builds unpaved carriageways, compacted wheel paths and their transitions to terrain.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        // The renderer reads this continuous earth-tone ramp as a wear weight on the shared soil/gravel surface.
        private static readonly Vector3 LooseEarth = new(0.48f, 0.36f, 0.23f);
        private static readonly Vector3 PackedEarth = new(0.48f, 0.26f, 0.23f);
        private static readonly Vector3 VergeEarth = new(0.48f, 0.415f, 0.23f);
        private static readonly Vector3 TerrainFringe = new(0.48f, 0.47f, 0.23f);
        private const float ApronRed = 0.46f;

        public static bool IsDirtSurface(float r, float g, float b) =>
            r >= ApronRed - 0.004f && r <= LooseEarth.x + 0.004f && MathF.Abs(b - LooseEarth.z) <= 0.004f &&
            g >= PackedEarth.y - 0.004f && g <= TerrainFringe.y + 0.004f;

        // Red stores the engineered junction approach. Green stores the wheel recess and outside verge.
        public static float DirtApronWeight(float red) => Math.Clamp((LooseEarth.x - red) / (LooseEarth.x - ApronRed), 0f, 1f);

        public static float DirtClearance(float green)
        {
            var wheel = Math.Clamp((LooseEarth.y - green) / (LooseEarth.y - PackedEarth.y), 0f, 1f);
            var verge = Math.Clamp((green - LooseEarth.y) / (TerrainFringe.y - LooseEarth.y), 0f, 1f);
            return 0.05f - wheel * 0.032f - verge * 0.032f;
        }

        private readonly record struct TrackVertex(Vector2 Point, float Height, Vector3 Color);

        private static void EmitDirtTrack(List<float> verts, RoadGeom road, WorldTerrainSampler terrain, float fx, float fz, float radius2)
        {
            var ground = (verts as RoadVertexBuffer)?.Surface;
            Span<TrackVertex> previous = stackalloc TrackVertex[11];
            Span<TrackVertex> next = stackalloc TrackVertex[11];
            SampleTrackSection(road, 0, terrain, ground, previous);
            for (var i = 1; i < road.Pts.Count; i++)
            {
                SampleTrackSection(road, i, terrain, ground, next);
                if (IsSegInEmitRadius(road.Pts[i - 1], road.Pts[i], fx, fz, radius2))
                    EmitTrackSpan(verts, previous, next);
                next.CopyTo(previous);
            }
        }

        private static void SampleTrackSection(RoadGeom road, int i, WorldTerrainSampler terrain, ShoulderSurface ground, Span<TrackVertex> row)
        {
            var section = road.Sections[i];
            var center = road.Pts[i];
            var start = road.StartJunc >= 0 ? road.Cum[i] : float.MaxValue;
            var end = road.EndJunc >= 0 ? road.TotalLen - road.Cum[i] : float.MaxValue;
            var apron = 1f - Math.Clamp(MathF.Min(start, end) / 5f, 0f, 1f);
            row[5] = new TrackVertex(center, section.YCenter, LooseEarth);
            SampleTrackSide(row, -1, center, road.Left[i], section.YCenter, section.YLeft, road.HalfW[i], apron);
            SampleTrackSide(row, 1, center, road.Right[i], section.YCenter, section.YRight, road.HalfW[i], apron);
            for (int j = 0; j < row.Length; j++)
            {
                var vertex = row[j];
                float weight = j == 0 || j == row.Length - 1 ? 0f : apron;
                float y = (ground?.HeightAt(vertex.Point) ?? terrain.Sample(vertex.Point.x, vertex.Point.y)) + DirtClearance(vertex.Color.y);
                var color = vertex.Color;
                color.x += (ApronRed - LooseEarth.x) * weight;
                row[j] = new TrackVertex(vertex.Point, y + (vertex.Height - y) * weight, color);
            }
        }

        private static void SampleTrackSide(Span<TrackVertex> row, int side, Vector2 center, Vector2 edge,
            float crownY, float edgeY, float halfWidth, float apron)
        {
            // A vehicle leaves two broad, shallow depressions about 1.6 metres apart.
            float wheel = MathF.Min(0.80f, halfWidth * 0.46f);
            float shoulder = MathF.Min(0.32f, wheel * 0.4f);
            var inside = (wheel - shoulder) / halfWidth;
            var outside = (wheel + shoulder) / halfWidth;
            row[5 + side] = new TrackVertex(Vector2.Lerp(center, edge, inside), crownY + (edgeY - crownY) * inside, LooseEarth);
            row[5 + side * 2] = new TrackVertex(Vector2.Lerp(center, edge, wheel / halfWidth), crownY + (edgeY - crownY) * wheel / halfWidth - 0.032f * (1f - apron), Vector3.Lerp(PackedEarth, LooseEarth, apron));
            row[5 + side * 3] = new TrackVertex(Vector2.Lerp(center, edge, outside), crownY + (edgeY - crownY) * outside, LooseEarth);

            var outward = (edge - center).normalized;
            float wear = MathF.Sin(edge.x * 0.14f + edge.y * 0.22f) * 0.25f + MathF.Sin(edge.x * 0.48f - edge.y * 0.31f) * 0.17f;
            var verge = edge + outward * (wear * (1f - apron));
            row[5 + side * 4] = new TrackVertex(verge, edgeY, Vector3.Lerp(VergeEarth, LooseEarth, apron));
            row[5 + side * 5] = new TrackVertex(verge + outward * 0.78f, edgeY, TerrainFringe);
        }

        private static void EmitTrackSpan(List<float> verts, ReadOnlySpan<TrackVertex> a, ReadOnlySpan<TrackVertex> b)
        {
            for (var i = 1; i < a.Length; i++)
            {
                var l = a[i - 1]; var r = a[i]; var nextR = b[i]; var nextL = b[i - 1];
                EmitSmoothColoredDeckQuad(verts, l.Point, l.Height, Vector3.up, l.Color, r.Point, r.Height, Vector3.up, r.Color,
                    nextR.Point, nextR.Height, Vector3.up, nextR.Color, nextL.Point, nextL.Height, Vector3.up, nextL.Color);
            }
        }

        private static void EmitDirtJunction(List<float> verts, JunctionPatch patch, float height, WorldTerrainSampler terrain)
        {
            foreach (var arm in patch.Arms)
            {
                EmitEarthWedge(verts, patch, height, arm.MouthCW, arm.YCW, arm.MouthCenter, arm.YCenter);
                EmitEarthWedge(verts, patch, height, arm.MouthCenter, arm.YCenter, arm.MouthCCW, arm.YCCW);
            }
            foreach (var fillet in patch.Fillets)
            {
                if (fillet.Skip || fillet.Points.Count < 2) continue;
                var ys = ComputeFilletArcYs(fillet.Points, patch.Arms[fillet.ArmA], patch.Arms[fillet.ArmB], patch, terrain);
                for (var i = 1; i < ys.Length; i++)
                    EmitEarthWedge(verts, patch, height, fillet.Points[i - 1], ys[i - 1], fillet.Points[i], ys[i]);
            }
        }

        private static void EmitEarthWedge(List<float> verts, JunctionPatch patch, float height, Vector2 a, float ya, Vector2 b, float yb)
        {
            if (MathF.Abs(Cross2(patch.Centre, a, b)) <= 1e-4f) return;
            EmitTriNormal(verts, patch.Centre.x, height, patch.Centre.y, a.x, ya, a.y, b.x, yb, b.y,
                patch.PlaneNx, patch.PlaneNy, patch.PlaneNz, ApronRed, LooseEarth.y, LooseEarth.z);
        }
    }
}
