// Resolve short breaking crests only in the coastal strips where rocky formations occur.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainAndWaterBuilder
    {
        private HashSet<Vector2I> _breakingCells;

        private HashSet<Vector2I> FindBreakingCells()
        {
            var cells = new HashSet<Vector2I>();
            var origin = new Vector2(_data.OriginX, _data.OriginZ);
            foreach (var site in _grader.Bluffs.Sites)
            {
                // Includes the offshore stack and the smaller remnant beyond it.
                var extent = site.Along.Abs() * (site.HalfLength + 25f) + site.Inland.Abs() * 86f;
                var lo = (Vector2I)((site.Origin - extent - origin) / _data.Cell).Floor().Max(Vector2.Zero);
                var hi = (Vector2I)((site.Origin + extent - origin) / _data.Cell).Ceil().Min(new Vector2(_data.GridW-1, _data.GridH-1));
                for (int z = lo.Y; z <= hi.Y; z++)
                for (int x = lo.X; x <= hi.X; x++)
                {
                    var offset = origin + new Vector2(x + 0.5f, z + 0.5f) * _data.Cell - site.Origin;
                    float inland = offset.Dot(site.Inland);
                    if (inland < -86f || inland > 30f || MathF.Abs(offset.Dot(site.Along)) > site.HalfLength + 25f) continue;
                    if (TryGetWaterCell(x, z, out var h) && h == Vector4.Zero) cells.Add(new Vector2I(x,z));
                }
            }
            return cells;
        }

        private sealed class SurfMesh
        {
            private const int Steps = 6;
            private readonly List<Vector3> _points = new();
            private readonly List<Vector2> _uv = new();
            private readonly List<int> _indices = new();

            internal void AddQuad(Vector2 p, float width, Vector4 h)
            {
                int a = _points.Count;
                _points.Add(new Vector3(p.X, h.X, p.Y));
                _points.Add(new Vector3(p.X + width, h.Y, p.Y));
                _points.Add(new Vector3(p.X, h.Z, p.Y + width));
                _points.Add(new Vector3(p.X + width, h.W, p.Y + width));
                for (int i = 0; i < 4; i++) _uv.Add(Vector2.Zero);
                Triangle(a, a+1, a+2);
                Triangle(a+1, a+3, a+2);
            }

            internal void AddBreakerCell(Vector2 p, float width, Vector2I key, HashSet<Vector2I> cells)
            {
                bool left = cells.Contains(key + Vector2I.Left), right = cells.Contains(key + Vector2I.Right);
                bool top = cells.Contains(key + Vector2I.Up), bottom = cells.Contains(key + Vector2I.Down);
                var weights = new Vector4(
                    CornerWeight(left,top,cells,key+new Vector2I(-1,-1)),
                    CornerWeight(right,top,cells,key+new Vector2I(1,-1)),
                    CornerWeight(left,bottom,cells,key+new Vector2I(-1,1)),
                    CornerWeight(right,bottom,cells,key+new Vector2I(1,1)));
                int side = Steps+1, start = _points.Count;
                Span<int> corners = stackalloc int[side*side];
                for (int z = 0; z <= Steps; z++)
                for (int x = 0; x <= Steps; x++)
                {
                    bool coarseX = (x == 0 && !left) || (x == Steps && !right);
                    bool coarseZ = (z == 0 && !top) || (z == Steps && !bottom);
                    int ix = coarseZ ? NearestEnd(x) : x, iz = coarseX ? NearestEnd(z) : z;
                    corners[z*side+x] = start + iz*side + ix;
                    var point = p + new Vector2(x,z) * (width/Steps);
                    _points.Add(new Vector3(point.X, 0f, point.Y));
                    float u = x/(float)Steps, v = z/(float)Steps;
                    float weight = Mathf.Lerp(Mathf.Lerp(weights.X,weights.Y,u),Mathf.Lerp(weights.Z,weights.W,u),v);
                    _uv.Add(new Vector2(weight,0f));
                }
                for (int z = 0; z < Steps; z++)
                for (int x = 0; x < Steps; x++)
                {
                    int a = z*side+x;
                    Triangle(corners[a],corners[a+1],corners[a+side]);
                    Triangle(corners[a+1],corners[a+side+1],corners[a+side]);
                }
            }

            private static int NearestEnd(int coordinate) => coordinate < Steps/2 ? 0 : Steps;

            private static float CornerWeight(bool horizontal, bool vertical, HashSet<Vector2I> cells, Vector2I diagonal)
                => horizontal && vertical && cells.Contains(diagonal) ? 1f : 0f;

            private void Triangle(int a, int b, int c)
            {
                if (a == b || a == c || b == c) return;
                _indices.Add(a); _indices.Add(b); _indices.Add(c);
            }

            internal ArrayMesh Build()
            {
                if (_points.Count == 0) return null;
                var normals = new Vector3[_points.Count];
                Array.Fill(normals, Vector3.Up);
                using var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = _points.ToArray();
                arrays[(int)Mesh.ArrayType.Normal] = normals;
                arrays[(int)Mesh.ArrayType.TexUV] = _uv.ToArray();
                arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();
                var mesh = new ArrayMesh();
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
                return mesh;
            }
        }
    }
}
