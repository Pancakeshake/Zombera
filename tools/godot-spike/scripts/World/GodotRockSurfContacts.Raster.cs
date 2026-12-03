// Bake metre distances and outward normals from the actual sea-level intersections.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotRockSurfContacts
    {
        private readonly struct Segment
        {
            internal readonly Vector2 A, B, Delta, Normal;
            internal readonly float InvLengthSquared;

            internal Segment(Vector2 a, Vector2 b, Vector2 outward)
            {
                A = a; B = b; Delta = b - a;
                Normal = outward.Normalized();
                InvLengthSquared = 1f / MathF.Max(Delta.LengthSquared(), 1e-12f);
            }

            internal Vector2 Offset(Vector2 p)
            {
                var ap = p - A;
                return ap - Delta * Math.Clamp(ap.Dot(Delta) * InvLengthSquared, 0f, 1f);
            }
        }

        private sealed record Feature(Rect2 Bounds, Segment[] Edges, bool IsCliff)
        {
            internal static Feature Contour(Vector2[] polygon)
            {
                if (polygon == null || polygon.Length < 3) return null;
                var bounds = new Rect2(polygon[0], Vector2.Zero);
                float area = 0f;
                var p = polygon[^1];
                foreach (var q in polygon)
                {
                    if (!q.IsFinite()) return null;
                    area += (p - polygon[0]).Cross(q - polygon[0]);
                    bounds = bounds.Expand(q);
                    p = q;
                }
                if (MathF.Abs(area) < 1e-6f) return null;
                var edges = new Segment[polygon.Length];
                for (int i = 0; i < edges.Length; i++)
                {
                    var q = polygon[i];
                    var d = q - p;
                    edges[i] = new Segment(p, q, new Vector2(d.Y, -d.X) * MathF.Sign(area));
                    p = q;
                }
                return new Feature(bounds, edges, false);
            }

            internal static Feature Cliff(GodotSurfEdge e)
            {
                if (!e.A.IsFinite() || !e.B.IsFinite() || !e.Seaward.IsFinite() || e.A == e.B || e.Seaward == Vector2.Zero)
                    return null;
                return new Feature(new Rect2(e.A, Vector2.Zero).Expand(e.B), new[] { new Segment(e.A, e.B, e.Seaward) }, true);
            }
        }

        private static byte[] Rasterize(Vector2 origin, List<Feature> features)
        {
            // Texel zero is the neighbouring page's last interior texel.
            var first = origin - Vector2.One * (0.5f * Texel);
            int count = Side * Side;
            var distance = new float[count];
            Array.Fill(distance, Reach);
            var rgba = new byte[4 * count];
            for (int i = 0; i < count; i++)
            {
                rgba[4 * i] = 255;
                rgba[4 * i + 1] = rgba[4 * i + 2] = 128;
            }
            foreach (var f in features)
                if (f.IsCliff) Stamp(first, f, distance, rgba);
            foreach (var f in features)
                if (!f.IsCliff) Stamp(first, f, distance, rgba);
            return rgba;
        }

        private static void Stamp(Vector2 first, Feature feature, float[] distance, byte[] rgba)
        {
            var bounds = feature.Bounds.Grow(Reach);
            var min = ((Vector2I)((bounds.Position - first) / Texel).Ceil()).Max(Vector2I.Zero);
            var max = ((Vector2I)((bounds.End - first) / Texel).Floor()).Min(new Vector2I(Side - 1, Side - 1));
            for (int z = min.Y; z <= max.Y; z++)
            for (int x = min.X; x <= max.X; x++)
            {
                int index = z * Side + x;
                var point = first + new Vector2(x * Texel, z * Texel);
                if (feature.IsCliff) WriteCliff(index, point, feature.Edges[0], distance, rgba);
                else WriteRock(index, point, feature.Edges, distance, rgba);
            }
        }

        private static void WriteCliff(int i, Vector2 p, Segment edge, float[] distance, byte[] rgba)
        {
            var offset = edge.Offset(p);
            float sq = offset.LengthSquared();
            if (sq >= distance[i] * distance[i]) return;
            float signed = MathF.Sqrt(sq);
            if (offset.Dot(edge.Normal) < 0f) signed = -signed;
            Encode(i, signed, offset, edge.Normal, true, distance, rgba);
        }

        private static void WriteRock(int i, Vector2 p, Segment[] edges, float[] distance, byte[] rgba)
        {
            bool inside = false;
            float nearest = float.MaxValue;
            Vector2 offset = default, normal = default;
            foreach (ref readonly var edge in edges.AsSpan())
            {
                if ((edge.A.Y > p.Y) != (edge.B.Y > p.Y) &&
                    p.X - edge.A.X < edge.Delta.X * (p.Y - edge.A.Y) / edge.Delta.Y) inside = !inside;
                var delta = edge.Offset(p);
                float sq = delta.LengthSquared();
                if (sq >= nearest) continue;
                nearest = sq;
                offset = delta;
                normal = edge.Normal;
            }
            float signed = MathF.Sqrt(nearest) * (inside ? -1f : 1f);
            if (signed < distance[i]) Encode(i, signed, offset, normal, false, distance, rgba);
        }

        private static void Encode(int i, float signed, Vector2 offset, Vector2 fallback, bool cliff, float[] distance, byte[] rgba)
        {
            var outward = MathF.Abs(signed) > 1e-5f ? offset / signed : fallback;
            distance[i] = signed;
            int k = 4 * i;
            rgba[k] = Pack(signed / Reach);
            rgba[k + 1] = Pack(outward.X);
            rgba[k + 2] = Pack(outward.Y);
            rgba[k + 3] = cliff ? (byte)255 : (byte)0;
        }

        private static byte Pack(float signedUnit) => (byte)Math.Clamp((int)MathF.Round((signedUnit + 1f) * 127.5f), 0, 255);
    }
}
