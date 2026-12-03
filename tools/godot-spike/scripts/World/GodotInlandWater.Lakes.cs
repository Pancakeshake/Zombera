// Finds the connected basin and shoreline that the final graded landscape can physically retain.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotInlandWater
    {
        private sealed class LakeBasin
        {
            // The six neighbours are the edges of the same two triangles used to clip each grid square.
            private static readonly Vector2I[] Neighbors = [new(-1,0),new(1,0),new(0,-1),new(0,1),new(1,-1),new(-1,1)];
            private readonly Vector2 _origin;
            private readonly int _width, _height;
            private readonly float _step;
            private readonly float[] _bed;
            private readonly bool[] _wet;

            internal LakeBasin(Vector2[] boundary, Func<Vector2,float> bed)
            {
                var lo = boundary[0]; var hi = lo;
                foreach (var p in boundary) { lo = lo.Min(p); hi = hi.Max(p); }
                // Include nearby natural banks while keeping work bounded even for large legacy exports.
                _step = MathF.Max(7.5f, MathF.Max(hi.X-lo.X, hi.Y-lo.Y) / 160f);
                _origin = lo - Vector2.One * 90f;
                _width = (int)MathF.Ceiling((hi.X-lo.X+180f)/_step)+1;
                _height = (int)MathF.Ceiling((hi.Y-lo.Y+180f)/_step)+1;
                _bed = new float[_width*_height]; _wet = new bool[_bed.Length];
                for (int i = 0; i < _bed.Length; i++) _bed[i] = bed(Point(i));
            }

            internal Body Fill(Vector2[] shore, float authoredLevel)
            {
                var body = new Body(true);
                var spill = SpillElevations();
                int seed = DeepestInterior(shore, authoredLevel, spill);
                if (seed < 0) return body;
                // A lake with a breached rim settles just beneath the lowest pass leading out of its basin.
                float level = MathF.Min(authoredLevel, spill[seed] - 0.12f);
                FloodFrom(seed, level);
                for (int z = 0; z < _height-1; z++) AddRow(body, z, level);
                return body;
            }

            private float[] SpillElevations()
            {
                var spill = new float[_bed.Length];
                Array.Fill(spill, float.PositiveInfinity);
                var queue = new PriorityQueue<int,float>();
                void Seed(int i) { if (!float.IsPositiveInfinity(spill[i])) return; spill[i] = _bed[i]; queue.Enqueue(i, spill[i]); }
                for (int x = 0; x < _width; x++) { Seed(x); Seed((_height-1)*_width+x); }
                for (int z = 1; z < _height-1; z++) { Seed(z*_width); Seed(z*_width+_width-1); }
                while (queue.TryDequeue(out int i, out float y))
                {
                    foreach (var offset in Neighbors)
                    {
                        int n = Neighbor(i, offset);
                        if (n < 0 || !float.IsPositiveInfinity(spill[n])) continue;
                        spill[n] = MathF.Max(y, _bed[n]);
                        queue.Enqueue(n, spill[n]);
                    }
                }
                return spill;
            }

            private int DeepestInterior(Vector2[] shore, float authored, float[] spill)
            {
                float bestDepth = 0.25f; int seed = -1;
                for (int i = 0; i < _bed.Length; i++)
                {
                    float depth = MathF.Min(authored, spill[i]-0.12f) - _bed[i];
                    if (depth <= bestDepth || !Inside(Point(i), shore)) continue;
                    bestDepth = depth; seed = i;
                }
                return seed;
            }

            private static bool Inside(Vector2 p, Vector2[] shore)
            {
                bool inside = false; var a = shore[^1];
                foreach (var b in shore)
                {
                    if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X) inside = !inside;
                    a = b;
                }
                return inside;
            }

            private void FloodFrom(int seed, float level)
            {
                var queue = new Queue<int>(); queue.Enqueue(seed); _wet[seed] = true;
                while (queue.TryDequeue(out var i))
                {
                    foreach (var d in Neighbors)
                    {
                        int n = Neighbor(i, d);
                        if (n < 0 || _wet[n] || _bed[n] >= level) continue;
                        _wet[n] = true; queue.Enqueue(n);
                    }
                }
            }

            private int Neighbor(int i, Vector2I d)
            {
                int x = i % _width + d.X, z = i / _width + d.Y;
                return (uint)x < (uint)_width && (uint)z < (uint)_height ? z * _width + x : -1;
            }

            private Vector2 Point(int i) => _origin + new Vector2(i % _width, i / _width) * _step;

            private void AddRow(Body body, int z, float level)
            {
                for (int x = 0; x < _width-1; x++)
                {
                    int i = z*_width+x;
                    if (Full(i))
                    {
                        int last = i;
                        while (x+1 < _width-1 && Full(last+1)) { x++; last++; }
                        AppendFace(body, [Point(i), Point(last+1), Point(last+1+_width), Point(i+_width)], level);
                        continue;
                    }
                    ClipTriangle(body, i, i+1, i+_width, level);
                    ClipTriangle(body, i+1, i+1+_width, i+_width, level);
                }
            }

            private bool Full(int i) => _wet[i] && _wet[i+1] && _wet[i+_width] && _wet[i+_width+1];

            private void ClipTriangle(Body body, int a, int b, int c, float level)
            {
                if (!_wet[a] && !_wet[b] && !_wet[c]) return;
                ReadOnlySpan<int> corners = [a,b,c];
                Span<Vector2> polygon = stackalloc Vector2[4];
                int count = 0, prev = c;
                foreach (int i in corners)
                {
                    if (_wet[i] != _wet[prev])
                    {
                        float t = (level-_bed[prev]) / (_bed[i]-_bed[prev]);
                        polygon[count++] = Point(prev).Lerp(Point(i), t);
                    }
                    if (_wet[i]) polygon[count++] = Point(i);
                    prev = i;
                }
                AppendFace(body, polygon[..count], level);
            }

            private static void AppendFace(Body body, ReadOnlySpan<Vector2> p, float level)
            {
                int start = body.Vertices.Count;
                foreach (var point in p) body.Vertex(point, level, Vector2.Zero);
                for (int i = 2; i < p.Length; i++)
                {
                    if (MathF.Abs((p[i-1]-p[0]).Cross(p[i]-p[0])) <= 0.0001f) continue;
                    body.Indices.Add(start); body.Indices.Add(start+i-1); body.Indices.Add(start+i);
                }
            }
        }
    }
}
