// Extends an existing clipped road shoulder where the receiving terrain cuts below its footing.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private sealed class RoadVertexBuffer(int capacity, ShoulderSurface surface, DrivewayFrontages frontages) : List<float>(capacity)
        {
            internal DrivewayFrontages Frontages { get; } = frontages?.NewWorker();
            internal ShoulderSurface Surface { get; } = surface;
        }

        public sealed class ShoulderSurface
        {
            private readonly Func<float, float, float> _heightAt;
            private readonly float _step;
            private readonly List<float> _breaks = new(24);

            public ShoulderSurface(Func<float, float, float> heightAt, float step)
            {
                ArgumentNullException.ThrowIfNull(heightAt);
                if (!(step > 0f)) throw new ArgumentOutOfRangeException(nameof(step));
                _heightAt = heightAt;
                _step = step;
            }

            internal float HeightAt(Vector2 p) => _heightAt(p.x, p.y);

            internal void ExtendFoot(List<float> verts, Vector2 a, float ya, Vector2 b, float yb,
                Vector2 outside, Vector3 colorA, Vector3 colorB)
            {
                if ((b - a).sqrMagnitude < 1e-8f) return;
                _breaks.Clear();
                // A linear segment only changes terrain planes at grid lines and the cell's anti-diagonal.
                AddCrossings(a.x, b.x);
                AddCrossings(a.y, b.y);
                AddCrossings(a.x + a.y, b.x + b.y);
                _breaks.Add(1f);
                _breaks.Sort();
                var start = new Vector3(a.x, ya, a.y);
                var edge = start;
                var end = new Vector3(b.x, yb, b.y);
                var foot = Contact(edge);
                var color = colorA;
                var outward = new Vector3(outside.x, 0f, outside.y).normalized;
                var flip = (b.x - a.x) * outside.y < (b.y - a.y) * outside.x;
                var last = 0f;
                foreach (var t in _breaks)
                {
                    if (t <= last) continue;
                    var next = Vector3.Lerp(start, end, t);
                    var nextFoot = Contact(next);
                    var nextColor = Vector3.Lerp(colorA, colorB, t);
                    if (foot.y < edge.y || nextFoot.y < next.y)
                    {
                        var p0 = new Vector2(edge.x, edge.z);
                        var p1 = new Vector2(next.x, next.z);
                        EmitSmoothColoredOrientedQuad(verts, p0, edge.y, outward, color, p1, next.y, outward, nextColor,
                            p1, nextFoot.y, outward, nextColor, p0, foot.y, outward, color, flip);
                    }
                    edge = next; foot = nextFoot; color = nextColor; last = t;
                }
            }

            private Vector3 Contact(Vector3 edge) =>
                new(edge.x, MathF.Min(edge.y, _heightAt(edge.x, edge.z) - FootingEmbedM), edge.z);

            private void AddCrossings(float a, float b)
            {
                var lo = MathF.Min(a, b);
                var hi = MathF.Max(a, b);
                var first = (int)MathF.Floor(lo / _step) + 1;
                for (var cell = first; cell * _step < hi; cell++)
                    _breaks.Add((cell * _step - a) / (b - a));
            }
        }
    }
}
