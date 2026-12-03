// Fits each ordered river guide to real cross-sections of the conditioned stream bed.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotInlandWater
    {
        private const int HalfProfile = 10;
        private const float ProfileStep = 3f;
        private const float MinimumDepth = 0.22f;
        private readonly record struct Section(Vector2 Left, Vector2 Right, Vector2 Flow, float Level);

        private void AddRiver(Vector2[] guide, Func<Vector2,float> bed)
        {
            var path = SampleGuide(guide);
            var reach = new List<Section>();
            var body = new Body(false);
            for (int i = 0; i < path.Count; i++)
            {
                var flow = (path[Math.Min(i+1, path.Count-1)] - path[Math.Max(0, i-1)]).Normalized();
                var ceiling = reach.Count > 0 ? reach[^1].Level : float.PositiveInfinity;
                if (!TrySection(path[i], flow, bed, ceiling, out var section))
                {
                    if (reach.Count == 0) continue;
                    FinishReach(body, reach);
                    if (!TrySection(path[i], flow, bed, float.PositiveInfinity, out section)) continue;
                }
                if (reach.Count > 0 && !CanJoin(reach[^1], section, bed)) FinishReach(body, reach);
                reach.Add(section);
            }
            FinishReach(body, reach);
            Register(body);
        }

        private static List<Vector2> SampleGuide(Vector2[] guide)
        {
            var result = new List<Vector2> { guide[0] };
            for (int i = 1; i < guide.Length; i++)
            {
                var start = result[^1];
                var length = start.DistanceTo(guide[i]);
                if (length < 0.5f) continue;
                int count = Math.Max(1, (int)MathF.Ceiling(length / 8f));
                for (int k = 1; k <= count; k++) result.Add(start.Lerp(guide[i], (float)k / count));
            }
            return result;
        }

        private bool TrySection(Vector2 p, Vector2 flow, Func<Vector2,float> bed, float ceiling, out Section section)
        {
            section = default;
            if (flow.LengthSquared() < 0.5f || TrySample(p, out _)) return false;
            if (_data.IsWater(p.X,p.Y) && _data.WaterY(p.X,p.Y,float.PositiveInfinity) == 0f && bed(p) < 0.25f) return false;
            var across = new Vector2(-flow.Y, flow.X);
            Span<float> h = stackalloc float[HalfProfile*2 + 1];
            for (int i = 0; i < h.Length; i++) h[i] = bed(p + across * ((i-HalfProfile)*ProfileStep));
            // Seek the local thalweg within 12 m of the exported line. An unconfined sidehill cannot form a channel.
            int lowest = HalfProfile;
            for (int i = HalfProfile-4; i <= HalfProfile+4; i++)
                if (h[i] < h[lowest]) lowest = i;
            float leftBank = Highest(h[..lowest]), rightBank = Highest(h[(lowest+1)..]);
            float availableDepth = MathF.Min(leftBank, rightBank) - h[lowest];
            if (availableDepth < 0.4f) return false;
            float depth = Math.Clamp(availableDepth * 0.55f, 0.38f, 1.65f);
            float level = MathF.Min(ceiling, h[lowest] + depth);
            if (level < h[lowest] + MinimumDepth) return false;
            float left = ShoreOffset(h, lowest, -1, level), right = ShoreOffset(h, lowest, 1, level);
            if (right-left < 1.6f) return false;
            section = new(p + across*left, p + across*right, flow, level);
            return true;
        }

        private static float Highest(ReadOnlySpan<float> h)
        {
            var max = float.NegativeInfinity;
            foreach (var y in h) max = MathF.Max(max, y);
            return max;
        }

        private static float ShoreOffset(ReadOnlySpan<float> h, int start, int step, float level)
        {
            int i = start;
            while (h[i] < level) i += step;
            float t = (level - h[i-step]) / (h[i] - h[i-step]);
            return (i - step + step*t - HalfProfile) * ProfileStep;
        }

        private static bool CanJoin(Section a, Section b, Func<Vector2,float> bed)
        {
            float length = ((a.Left+a.Right)*0.5f).DistanceTo((b.Left+b.Right)*0.5f);
            if (a.Level - b.Level > length * 0.35f || b.Level > a.Level + 0.001f) return false;
            // All four corners must be convex so the interpolated centerline stays within its banks.
            var left = b.Left - a.Left; var right = b.Right - a.Right;
            var widthA = a.Right - a.Left; var widthB = b.Right - b.Left;
            if (left.Cross(widthA) <= 0.01f || left.Cross(widthB) <= 0.01f
                || right.Cross(widthA) <= 0.01f || right.Cross(widthB) <= 0.01f) return false;
            var midpoint = (a.Left+a.Right+b.Left+b.Right) * 0.25f;
            return bed(midpoint) < (a.Level+b.Level)*0.5f - 0.025f;
        }

        private static void FinishReach(Body body, List<Section> reach)
        {
            if (reach.Count >= 4)
            {
                for (int i = 0; i < reach.Count; i++) AppendSection(body, reach[i], i, reach.Count);
            }
            reach.Clear();
        }

        private static void AppendSection(Body body, Section row, int rowIndex, int count)
        {
            var mid = (row.Left+row.Right)*0.5f;
            float widthScale = rowIndex == 0 || rowIndex == count-1 ? 0.28f : 1f;
            int k = body.Vertices.Count;
            body.Vertex(mid.Lerp(row.Left, widthScale), row.Level, row.Flow);
            body.Vertex(mid.Lerp(row.Right, widthScale), row.Level, row.Flow);
            if (rowIndex == 0) return;
            body.Indices.Add(k-2); body.Indices.Add(k); body.Indices.Add(k-1);
            body.Indices.Add(k-1); body.Indices.Add(k); body.Indices.Add(k+1);
        }
    }
}
