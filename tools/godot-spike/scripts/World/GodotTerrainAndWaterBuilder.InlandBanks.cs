// Bakes a world-space freshwater level and footprint for shading the exposed banks and submerged bed.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        private static void BindInlandBanks(ShaderMaterial material, GodotWorldSceneData data, GodotInlandWater water)
        {
            if (water == null || data.GridW <= 0 || data.GridH <= 0 || data.Cell <= 0f) return;
            var bank = new InlandBankRaster(data);
            bank.Bind(material, water.Triangles);
        }

        internal static bool InlandBankHeightSelfTest()
        {
            var data = new GodotWorldSceneData { GridW = 8, GridH = 8, Cell = 15f, OriginX = -75f, OriginZ = 225f };
            Vector3 Point(int x, float y, int z) => new(data.OriginX + (x + 0.5f) * 7.5f, y, data.OriginZ + (z + 0.5f) * 7.5f);
            GodotInlandWater.Triangle[] surfaces =
            [
                new(Point(0, -15, 0), Point(4, -15, 0), Point(0, -15, 4), true),
                new(Point(8, 20, 8), Point(12, 26, 8), Point(8, 18, 12), false)
            ];
            using var image = new InlandBankRaster(data).BuildImage(surfaces);
            var lake = image.GetPixel(1, 1);
            var bed = image.GetPixel(9, 9);
            var edge = image.GetPixel(9, 7);
            float Level(Color sample) => -15f + 41f * (256f * sample.R + sample.G) / (257f * sample.B);
            return lake.B == 1f && lake.A == 0f && MathF.Abs(Level(lake) + 15f) < 0.01f
                && bed.A == 1f && MathF.Abs(Level(bed) - 21f) < 0.01f
                && edge.B > 0.1f && edge.B < 0.9f && edge.A == edge.B && MathF.Abs(Level(edge) - 21.5f) < 0.01f
                && image.GetPixel(15, 0).B == 0f;
        }

        private sealed class InlandBankRaster
        {
            private readonly Vector2 _origin, _step;
            private readonly int _width, _height;
            private readonly float _radius;
            private byte[] _pixels;
            private float[] _distanceSquared;
            private float _minLevel, _levelRange;

            public InlandBankRaster(GodotWorldSceneData data)
            {
                _origin = new Vector2(data.OriginX, data.OriginZ);
                var extent = new Vector2(data.GridW, data.GridH) * data.Cell;
                _width = Math.Clamp(Mathf.CeilToInt(extent.X / 7.5f), 1, 2048);
                _height = Math.Clamp(Mathf.CeilToInt(extent.Y / 7.5f), 1, 2048);
                _step = extent / new Vector2(_width, _height);
                _radius = 1.8f * MathF.Max(_step.X, _step.Y);
            }

            public void Bind(ShaderMaterial material, IEnumerable<GodotInlandWater.Triangle> triangles)
            {
                using var image = BuildImage(triangles);
                if (image == null) return;
                material.SetShaderParameter("inland_bank_map", ImageTexture.CreateFromImage(image));
                material.SetShaderParameter("inland_bank_levels", new Vector2(_minLevel, _levelRange));
                material.SetShaderParameter("inland_bank_bounds", new Vector4(_origin.X, _origin.Y,
                    1f / (_width * _step.X), 1f / (_height * _step.Y)));
            }

            public Image BuildImage(IEnumerable<GodotInlandWater.Triangle> triangles)
            {
                _minLevel = float.PositiveInfinity;
                var maxLevel = float.NegativeInfinity;
                foreach (var t in triangles)
                {
                    _minLevel = MathF.Min(_minLevel, MathF.Min(t.A.Y, MathF.Min(t.B.Y, t.C.Y)));
                    maxLevel = MathF.Max(maxLevel, MathF.Max(t.A.Y, MathF.Max(t.B.Y, t.C.Y)));
                }
                if (!float.IsFinite(_minLevel)) return null;
                _levelRange = MathF.Max(1f, maxLevel - _minLevel);
                _distanceSquared = new float[_width * _height];
                Array.Fill(_distanceSquared, float.PositiveInfinity);
                _pixels = new byte[_width * _height * 4];
                foreach (var t in triangles) Rasterize(t);
                return Image.CreateFromData(_width, _height, false, Image.Format.Rgba8, _pixels);
            }

            private void Rasterize(GodotInlandWater.Triangle t)
            {
                var a = Xz(t.A);
                var b = Xz(t.B);
                var c = Xz(t.C);
                var ab = b - a;
                var ac = c - a;
                float determinant = ab.Cross(ac);
                if (MathF.Abs(determinant) < 0.0001f) return;
                var fringe = Vector2.One * _radius;
                var lo = (a.Min(b).Min(c) - fringe - _origin) / _step;
                var hi = (a.Max(b).Max(c) + fringe - _origin) / _step;
                int x0 = Math.Max(0, Mathf.FloorToInt(lo.X)), x1 = Math.Min(_width - 1, Mathf.CeilToInt(hi.X));
                int z0 = Math.Max(0, Mathf.FloorToInt(lo.Y)), z1 = Math.Min(_height - 1, Mathf.CeilToInt(hi.Y));
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var p = _origin + new Vector2(x + 0.5f, z + 0.5f) * _step;
                    var d = p - a;
                    float u = d.Cross(ac) / determinant, v = ab.Cross(d) / determinant;
                    float level = t.A.Y + u * (t.B.Y - t.A.Y) + v * (t.C.Y - t.A.Y);
                    float dist2 = 0f;
                    if (MathF.Min(u, v) < 0f || u + v > 1f)
                    {
                        dist2 = float.PositiveInfinity;
                        NearestEdge(p, t.A, t.B, ref level, ref dist2);
                        NearestEdge(p, t.B, t.C, ref level, ref dist2);
                        NearestEdge(p, t.C, t.A, ref level, ref dist2);
                    }
                    Store(x + z * _width, level, dist2, t.IsLake);
                }
            }

            private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);

            private static void NearestEdge(Vector2 p, Vector3 a, Vector3 b, ref float level, ref float best)
            {
                var delta = Xz(b) - Xz(a);
                float along = Mathf.Clamp((p - Xz(a)).Dot(delta) / MathF.Max(delta.LengthSquared(), 0.00001f), 0f, 1f);
                float dist2 = p.DistanceSquaredTo(Xz(a) + delta * along);
                if (dist2 >= best) return;
                best = dist2;
                level = Mathf.Lerp(a.Y, b.Y, along);
            }

            private void Store(int index, float level, float dist2, bool isLake)
            {
                if (dist2 >= _distanceSquared[index] || dist2 >= _radius * _radius) return;
                _distanceSquared[index] = dist2;
                int coverage = Mathf.RoundToInt(255f * (1f - Mathf.SmoothStep(0f, _radius, MathF.Sqrt(dist2))));
                // Premultiplying both the height and the river flag keeps bilinear samples valid at dry texels.
                int height = Mathf.RoundToInt(65535f * Mathf.Clamp((level - _minLevel) / _levelRange, 0f, 1f) * (coverage / 255f));
                int offset = index * 4;
                _pixels[offset] = (byte)(height >> 8);
                _pixels[offset + 1] = (byte)height;
                _pixels[offset + 2] = (byte)coverage;
                _pixels[offset + 3] = isLake ? (byte)0 : (byte)coverage;
            }
        }
    }
}
