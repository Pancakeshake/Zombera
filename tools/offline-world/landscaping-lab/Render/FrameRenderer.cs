// before / after / diff frames for every scenario. Blue = cut, red = fill.
// The protect mask is a grey overlay; every frame uses the same world bounds.
using System;
using System.IO;
using Zombera.Landscaping;
using Zombera.Sandbox.Render;

namespace Zombera.LandscapingLab.Render
{
    internal static class FrameRenderer
    {
        public const int Size = 512;
        private const float MinViewMeters = 40f;

        private static readonly Rgb Cut = new Rgb(45, 95, 255);
        private static readonly Rgb Fill = new Rgb(255, 65, 45);
        private static readonly Rgb DiffBackground = new Rgb(34, 34, 38);
        private static readonly Rgb ProtectGrey = new Rgb(145, 145, 145);

        public static void WriteAll(string directory, HeightPatch before, HeightPatch after,
                                    ProtectionMask mask, float[] delta)
        {
            Directory.CreateDirectory(directory);
            View view = View.Of(before);
            Range range = Range.Of(before, after);
            RenderHeight(view, before, mask, range).SavePng(Path.Combine(directory, "before.png"));
            RenderHeight(view, after, mask, range).SavePng(Path.Combine(directory, "after.png"));
            RenderDiff(view, after, delta, mask).SavePng(Path.Combine(directory, "diff.png"));
        }

        /// <summary>Renders every pass with ONE absolute range so the progressive dig is visible.</summary>
        public static void WriteSnapshots(string directory, System.Collections.Generic.IList<HeightPatch> snapshots,
                                          HeightPatch baseline, ProtectionMask mask)
        {
            if (snapshots.Count == 0) return;
            View view = View.Of(baseline);
            Range range = Range.Of(baseline, snapshots[snapshots.Count - 1]);
            for (int i = 0; i < snapshots.Count; i++)
            {
                string path = Path.Combine(directory, "pass" + i + ".png");
                RenderHeight(view, snapshots[i], mask, range).SavePng(path);
            }
        }

        private static Raster RenderHeight(View view, HeightPatch patch, ProtectionMask mask, Range range)
        {
            var raster = new Raster(Size, Size, new Rgb(12, 12, 14));
            for (int py = 0; py < Size; py++)
            {
                for (int px = 0; px < Size; px++)
                {
                    view.Sample(px, py, out float wx, out float wz);
                    if (!view.ToLocal(patch, wx, wz, out int lx, out int lz)) continue;
                    float h = patch.Metres[lz * patch.Width + lx];
                    Rgb color = HeightColor(range.Normalize(h), Shade(patch, lx, lz));
                    color = Overlay(color, mask, lx, lz);
                    raster.SetPixel(px, py, color);
                }
            }

            return raster;
        }

        private static Raster RenderDiff(View view, HeightPatch patch, float[] delta, ProtectionMask mask)
        {
            var raster = new Raster(Size, Size, DiffBackground);
            for (int py = 0; py < Size; py++)
            {
                for (int px = 0; px < Size; px++)
                {
                    view.Sample(px, py, out float wx, out float wz);
                    if (!view.ToLocal(patch, wx, wz, out int lx, out int lz)) continue;
                    int index = lz * patch.Width + lx;
                    if (index >= delta.Length) continue;
                    float value = delta[index];
                    Rgb color = DiffBackground;
                    if (value < 0f) color = Rgb.Lerp(DiffBackground, Cut, Math.Min(1f, -value / 1.5f));
                    else if (value > 0f) color = Rgb.Lerp(DiffBackground, Fill, Math.Min(1f, value / 1.5f));
                    color = Overlay(color, mask, lx, lz);
                    raster.SetPixel(px, py, color);
                }
            }

            return raster;
        }

        private static Rgb HeightColor(float t, float shade)
        {
            Rgb low = new Rgb(42, 66, 120);
            Rgb mid = new Rgb(78, 128, 78);
            Rgb high = new Rgb(150, 133, 102);
            Rgb color = t < 0.5f ? Rgb.Lerp(low, mid, t * 2f) : Rgb.Lerp(mid, high, (t - 0.5f) * 2f);
            return new Rgb(
                (byte)Math.Min(255f, color.R * shade),
                (byte)Math.Min(255f, color.G * shade),
                (byte)Math.Min(255f, color.B * shade));
        }

        private static float Shade(HeightPatch patch, int x, int z)
        {
            int x0 = x > 0 ? x - 1 : x;
            int x1 = x < patch.Width - 1 ? x + 1 : x;
            int z0 = z > 0 ? z - 1 : z;
            int z1 = z < patch.Height - 1 ? z + 1 : z;
            float dx = patch.Metres[z * patch.Width + x1] - patch.Metres[z * patch.Width + x0];
            float dz = patch.Metres[z1 * patch.Width + x] - patch.Metres[z0 * patch.Width + x];
            float light = 0.78f + 0.22f * (float)Math.Tanh(dx * 1.5f + dz * 0.8f);
            return light;
        }

        private static Rgb Overlay(Rgb color, ProtectionMask mask, int lx, int lz)
        {
            if (mask == null) return color;
            if (lx < 0 || lz < 0 || lx >= mask.Width || lz >= mask.Height) return color;
            float blend = mask.GetBlend(lx, lz);
            return blend <= 0f ? color : Rgb.Lerp(color, ProtectGrey, 0.55f * blend);
        }

        private readonly struct Range
        {
            private readonly float _min;
            private readonly float _span;

            private Range(float min, float max)
            {
                _min = min;
                _span = max - min < 0.01f ? 0.01f : max - min;
            }

            public static Range Of(HeightPatch first, HeightPatch second)
            {
                float min = float.MaxValue;
                float max = float.MinValue;
                Scan(first, ref min, ref max);
                Scan(second, ref min, ref max);
                return new Range(min, max);
            }

            private static void Scan(HeightPatch patch, ref float min, ref float max)
            {
                for (int i = 0; i < patch.Metres.Length; i++)
                {
                    if (patch.Metres[i] < min) min = patch.Metres[i];
                    if (patch.Metres[i] > max) max = patch.Metres[i];
                }
            }

            public float Normalize(float height)
            {
                float t = (height - _min) / _span;
                return t < 0f ? 0f : (t > 1f ? 1f : t);
            }
        }

        private readonly struct View
        {
            public readonly float MinX;
            public readonly float MinZ;
            public readonly float WidthMeters;
            public readonly float HeightMeters;
            private readonly float _pitch;

            private View(float minX, float minZ, float widthMeters, float heightMeters, float pitch)
            {
                MinX = minX;
                MinZ = minZ;
                WidthMeters = widthMeters;
                HeightMeters = heightMeters;
                _pitch = pitch;
            }

            public static View Of(HeightPatch patch)
            {
                float pitch = LandscapeConstants.SamplePitch;
                float minX = patch.OriginX * pitch;
                float minZ = patch.OriginZ * pitch;
                float width = (patch.Width - 1) * pitch;
                float height = (patch.Height - 1) * pitch;
                if (width < MinViewMeters) width = MinViewMeters;
                if (height < MinViewMeters) height = MinViewMeters;
                float cx = patch.OriginX * pitch + (patch.Width - 1) * pitch * 0.5f;
                float cz = patch.OriginZ * pitch + (patch.Height - 1) * pitch * 0.5f;
                return new View(cx - width * 0.5f, cz - height * 0.5f, width, height, pitch);
            }

            public void Sample(int px, int py, out float worldX, out float worldZ)
            {
                worldX = MinX + (px + 0.5f) / Size * WidthMeters;
                worldZ = MinZ + (py + 0.5f) / Size * HeightMeters;
            }

            public bool ToLocal(HeightPatch patch, float worldX, float worldZ, out int lx, out int lz)
            {
                lx = (int)Math.Round((worldX - patch.OriginX * _pitch) / _pitch);
                lz = (int)Math.Round((worldZ - patch.OriginZ * _pitch) / _pitch);
                return lx >= 0 && lz >= 0 && lx < patch.Width && lz < patch.Height;
            }
        }
    }
}
