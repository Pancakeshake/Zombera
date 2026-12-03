// Land available to a new surface street between two existing road networks.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private sealed class StreetAccessLand
        {
            private const float Cell = 40f;
            private readonly WorldTerrainSampler _terrain;
            private readonly Func<Vector2, bool> _isWater;
            private readonly Dictionary<long, List<WorldSimBuildingMeta>> _plots = new();

            public StreetAccessLand(WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings, Func<Vector2, bool> isWater)
            {
                _terrain = terrain;
                _isWater = isWater;
                if (buildings == null) return;
                foreach (var building in buildings) IndexFootprint(building);
            }

            private void IndexFootprint(WorldSimBuildingMeta b)
            {
                float radius = 0.5f * MathF.Sqrt(b.Width * b.Width + b.Depth * b.Depth);
                for (int x = Bucket(b.X - radius); x <= Bucket(b.X + radius); x++)
                    for (int z = Bucket(b.Z - radius); z <= Bucket(b.Z + radius); z++)
                    {
                        long key = CellKey(x, z);
                        if (!_plots.TryGetValue(key, out var plots)) _plots[key] = plots = new();
                        plots.Add(b);
                    }
            }

            public bool Allows(Vector2 a, Vector2 b, float halfWidth)
            {
                if (CrossesFootprint(a, b, halfWidth + 0.5f)) return false;
                var delta = b - a;
                float length = delta.magnitude;
                if (length < 0.01f) return true;
                var edge = new Vector2(-delta.y, delta.x) * (halfWidth / length);
                float step = _terrain == null ? 3f : Math.Clamp(_terrain.CellSize * 0.4f, 0.5f, 4f);
                int steps = Math.Max(1, (int)MathF.Ceiling(length / step));
                float previous = _terrain?.Sample(a.x, a.y) ?? 0f;
                for (int i = 0; i <= steps; i++)
                {
                    var p = a + delta * ((float)i / steps);
                    if (_isWater != null && (_isWater(p) || _isWater(p + edge) || _isWater(p - edge))) return false;
                    float height = _terrain?.Sample(p.x, p.y) ?? 0f;
                    if (!float.IsFinite(height) || MathF.Abs(height - previous) > length / steps * 0.175f) return false;
                    previous = height;
                }
                return true;
            }

            private bool CrossesFootprint(Vector2 a, Vector2 b, float radius)
            {
                if (_plots.Count == 0) return false;
                for (int x = Bucket(MathF.Min(a.x, b.x) - radius); x <= Bucket(MathF.Max(a.x, b.x) + radius); x++)
                    for (int z = Bucket(MathF.Min(a.y, b.y) - radius); z <= Bucket(MathF.Max(a.y, b.y) + radius); z++)
                        if (_plots.TryGetValue(CellKey(x, z), out var plots) && HitsPlot(plots, a, b, radius)) return true;
                return false;
            }

            private static bool HitsPlot(List<WorldSimBuildingMeta> plots, Vector2 a, Vector2 b, float radius)
            {
                foreach (var plot in plots)
                {
                    var axis = new Vector2(MathF.Cos(plot.YawRad), MathF.Sin(plot.YawRad));
                    var side = new Vector2(-axis.y, axis.x);
                    var origin = a - new Vector2(plot.X, plot.Z);
                    var delta = b - a;
                    float near = 0f, far = 1f;
                    if (ClipSlab(Vector2.Dot(origin, axis), Vector2.Dot(delta, axis), plot.Width * 0.5f + radius, ref near, ref far)
                        && ClipSlab(Vector2.Dot(origin, side), Vector2.Dot(delta, side), plot.Depth * 0.5f + radius, ref near, ref far))
                        return true;
                }
                return false;
            }

            private static bool ClipSlab(float origin, float delta, float extent, ref float near, ref float far)
            {
                if (MathF.Abs(delta) < 0.0001f) return MathF.Abs(origin) <= extent;
                float t0 = (-extent - origin) / delta, t1 = (extent - origin) / delta;
                near = MathF.Max(near, MathF.Min(t0, t1));
                far = MathF.Min(far, MathF.Max(t0, t1));
                return near <= far;
            }

            private static int Bucket(float v) => (int)MathF.Floor(v / Cell);
        }
    }
}
