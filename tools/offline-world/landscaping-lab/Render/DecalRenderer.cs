// Rasterises the SHARED decal geometry (LandscapeDecalBuilder) over recorded heights: brush outline,
// falloff ring and protected tint mask, one PNG each. No geometry maths lives here; this only projects and
// paints, so the lab image and the Unity mesh cannot describe different shapes.
using System;
using System.IO;
using Zombera.Landscaping;
using Zombera.LandscapingLab.World;
using Zombera.Sandbox.Render;

namespace Zombera.LandscapingLab.Render
{
    internal sealed class DecalRenderStats
    {
        public int PngCount;
        public int ClippedOutlinePoints;
        public int ClippedRingPoints;
    }

    internal static class DecalRenderer
    {
        public const int Size = 420;

        private static readonly Rgb ProtectedRed = new Rgb(222, 44, 38);
        private static readonly Rgb RingColor = new Rgb(255, 232, 150);
        private static readonly Rgb OutlineColor = new Rgb(245, 245, 245);
        private static readonly Rgb Faint = new Rgb(120, 120, 120);

        public static DecalRenderStats WriteAll(string directory, LandscapeDecalBuffers buffers, WorldData world)
        {
            Directory.CreateDirectory(directory);
            var stats = new DecalRenderStats();
            View view = View.Of(buffers);
            Raster heights = HeightBackdrop(view, world);
            string stem = KindName(buffers.Brush.Kind) + "-" + OpName(buffers.Op);

            Raster outline = heights.Clone();
            DrawOutline(outline, view, buffers, ColorOf(buffers.Op), 2);
            CountClipping(view, buffers, stats);
            outline.SavePng(Path.Combine(directory, stem + "-outline.png"));
            stats.PngCount++;

            Raster falloff = heights.Clone();
            Dim(falloff);
            DrawOutline(falloff, view, buffers, Faint, 1);
            DrawRing(falloff, view, buffers);
            falloff.SavePng(Path.Combine(directory, stem + "-falloff.png"));
            stats.PngCount++;

            Raster protectedMask = heights.Clone();
            FillProtection(protectedMask, view, buffers);
            DrawOutline(protectedMask, view, buffers, OutlineColor, 1);
            protectedMask.SavePng(Path.Combine(directory, stem + "-protected.png"));
            stats.PngCount++;
            return stats;
        }

        private static void CountClipping(View view, LandscapeDecalBuffers buffers, DecalRenderStats stats)
        {
            for (int i = 0; i < buffers.OutlinePointCount; i++)
            {
                if (!view.Contains(buffers.OutlineXZ[i * 2], buffers.OutlineXZ[i * 2 + 1]))
                {
                    stats.ClippedOutlinePoints++;
                }
            }

            for (int i = 0; i < buffers.FalloffRingPointCount; i++)
            {
                if (!view.Contains(buffers.FalloffRingXZ[i * 2], buffers.FalloffRingXZ[i * 2 + 1]))
                {
                    stats.ClippedRingPoints++;
                }
            }
        }

        private static Raster HeightBackdrop(View view, WorldData world)
        {
            var raster = new Raster(Size, Size, new Rgb(14, 14, 16));
            var heights = new float[Size * Size];
            float min = float.MaxValue;
            float max = float.MinValue;
            for (int py = 0; py < Size; py++)
            {
                for (int px = 0; px < Size; px++)
                {
                    view.Sample(px, py, out float wx, out float wz);
                    float height = world.HeightAtWorld(wx, wz);
                    heights[py * Size + px] = height;
                    if (height < min) min = height;
                    if (height > max) max = height;
                }
            }

            float span = max - min < 1f ? 1f : max - min;
            for (int py = 0; py < Size; py++)
            {
                for (int px = 0; px < Size; px++)
                {
                    float t = (heights[py * Size + px] - min) / span;
                    byte grey = (byte)Math.Min(210.0, 38.0 + 150.0 * t);
                    raster.SetPixel(px, py, new Rgb(grey, grey, (byte)Math.Min(255, grey + 6)));
                }
            }

            return raster;
        }

        private static void Dim(Raster raster)
        {
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    Rgb pixel = raster.PixelAt(x, y);
                    raster.SetPixel(x, y, new Rgb((byte)(pixel.R * 0.6f), (byte)(pixel.G * 0.6f),
                                                  (byte)(pixel.B * 0.6f)));
                }
            }
        }

        private static void DrawOutline(Raster raster, View view, LandscapeDecalBuffers buffers, Rgb color,
                                        int thickness)
        {
            DrawClosed(raster, view, buffers.OutlineXZ, buffers.OutlinePointCount, color, thickness);
        }

        private static void DrawRing(Raster raster, View view, LandscapeDecalBuffers buffers)
        {
            DrawClosed(raster, view, buffers.FalloffRingXZ, buffers.FalloffRingPointCount, RingColor, 2);
        }

        private static void DrawClosed(Raster raster, View view, float[] points, int count, Rgb color,
                                       int thickness)
        {
            if (count < 2)
            {
                return;
            }

            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                view.ToPixel(points[i * 2], points[i * 2 + 1], out float ax, out float ay);
                view.ToPixel(points[next * 2], points[next * 2 + 1], out float bx, out float by);
                raster.Line(ax, ay, bx, by, color, thickness);
            }
        }

        private static void FillProtection(Raster raster, View view, LandscapeDecalBuffers buffers)
        {
            for (int t = 0; t < buffers.TriangleIndexCount; t += 3)
            {
                int ia = buffers.Triangles[t];
                int ib = buffers.Triangles[t + 1];
                int ic = buffers.Triangles[t + 2];
                FillTriangle(raster, view, buffers, ia, ib, ic);
            }
        }

        private static void FillTriangle(Raster raster, View view, LandscapeDecalBuffers buffers, int ia, int ib,
                                         int ic)
        {
            view.ToPixel(buffers.Positions[ia * 3], buffers.Positions[ia * 3 + 2], out float ax, out float ay);
            view.ToPixel(buffers.Positions[ib * 3], buffers.Positions[ib * 3 + 2], out float bx, out float by);
            view.ToPixel(buffers.Positions[ic * 3], buffers.Positions[ic * 3 + 2], out float cx, out float cy);
            float area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
            if (Math.Abs(area) < 1e-6f)
            {
                return;
            }

            int minX = Clamp((int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))));
            int maxX = Clamp((int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
            int minY = Clamp((int)Math.Floor(Math.Min(ay, Math.Min(by, cy))));
            int maxY = Clamp((int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float w0 = ((bx - px) * (cy - py) - (cx - px) * (by - py)) / area;
                    float w1 = ((cx - px) * (ay - py) - (ax - px) * (cy - py)) / area;
                    float w2 = 1f - w0 - w1;
                    if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f)
                    {
                        continue;
                    }

                    float protection = w0 * buffers.Protection[ia] + w1 * buffers.Protection[ib] +
                                       w2 * buffers.Protection[ic];
                    if (protection <= 0.01f)
                    {
                        continue;
                    }

                    raster.SetPixel(x, y, Rgb.Lerp(raster.PixelAt(x, y), ProtectedRed,
                                                   Math.Min(1f, protection * 0.85f)));
                }
            }
        }

        private static int Clamp(int value)
        {
            return value < 0 ? 0 : (value >= Size ? Size - 1 : value);
        }

        private static Rgb ColorOf(LandscapeOp op)
        {
            LandscapeDecalColor color = LandscapeDecalPalette.ForOp(op);
            return new Rgb(color.R, color.G, color.B);
        }

        private static string KindName(BrushKind kind) => kind == BrushKind.Circle ? "circle" : "rect";

        private static string OpName(LandscapeOp op)
        {
            switch (op)
            {
                case LandscapeOp.Raise:
                    return "raise";
                case LandscapeOp.Flatten:
                    return "flatten";
                case LandscapeOp.Smooth:
                    return "smooth";
                default:
                    return "dig";
            }
        }

        private readonly struct View
        {
            private readonly float _minX;
            private readonly float _minZ;
            private readonly float _span;

            private View(float minX, float minZ, float span)
            {
                _minX = minX;
                _minZ = minZ;
                _span = span;
            }

            public static View Of(LandscapeDecalBuffers buffers)
            {
                float width = buffers.MaxX - buffers.MinX;
                float depth = buffers.MaxZ - buffers.MinZ;
                float span = Math.Max(width, depth) * 1.3f;
                if (span < 4f) span = 4f;
                return new View(buffers.MinX - (span - width) * 0.5f,
                                buffers.MinZ - (span - depth) * 0.5f, span);
            }

            public void Sample(int px, int py, out float wx, out float wz)
            {
                wx = _minX + (px + 0.5f) / Size * _span;
                wz = _minZ + (py + 0.5f) / Size * _span;
            }

            public void ToPixel(float wx, float wz, out float px, out float py)
            {
                px = (wx - _minX) / _span * Size;
                py = (wz - _minZ) / _span * Size;
            }

            public bool Contains(float wx, float wz)
            {
                return wx >= _minX && wz >= _minZ && wx <= _minX + _span && wz <= _minZ + _span;
            }
        }
    }
}
