// Extract the authored moving parts at a portal. Casings stay on the building; left/right leaves retain their own hinge.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class HouseDoorLeafAsset
    {
        internal readonly Mesh[] Full = new Mesh[2], Lower = new Mesh[2];
        internal bool Reverse, Overhead;
        internal float SplitFraction = 1f;

        private readonly record struct Key(Vector3 Base, Vector3 Outward, float Width, float Height, string Profile, string Axis, float? Split, bool Interior);
        private readonly record struct Corner(Vector3 Point, Vector3 Normal, Color Color, Vector2 Pbr, Vector2 Surface);
        private static readonly ConditionalWeakTable<Mesh, Dictionary<Key, HouseDoorLeafAsset>> Cache = new();
        // Activation visits the portals of a kit together. Keep only the most recent decoded mesh per LOD.
        private static readonly SourceArrays[] Recent = new SourceArrays[2];

        internal static HouseDoorLeafAsset Extract(Mesh mesh, Vector3 center, Vector3 outward, float width, float height,
            string profile, string axis, float? split, bool interior)
        {
            if (mesh == null || mesh.GetSurfaceCount() == 0 || width <= 0 || height <= 0) return null;
            var cache = Cache.GetOrCreateValue(mesh);
            var key = new Key(center, outward, width, height, profile, axis, split, interior);
            if (cache.TryGetValue(key, out var cached)) return cached;
            return cache[key] = Build(mesh, key);
        }

        private static HouseDoorLeafAsset Build(Mesh mesh, Key key)
        {
            Vector3 right = new(-key.Outward.Z, 0, key.Outward.X);
            var axis = key.Axis == "x" ? Vector3.Right : key.Axis == "z" ? Vector3.Back : right.Normalized();
            if (axis.IsZeroApprox()) return null;
            var back = axis.Cross(Vector3.Up);
            float split = key.Split.GetValueOrDefault(key.Width);
            if (split < 0.2f || key.Width - split < 0.2f) split = key.Width;
            var asset = new HouseDoorLeafAsset { Reverse = axis.Dot(right) < 0, SplitFraction = split / key.Width, Overhead = key.Profile == "sectional" };
            ref var data = ref Recent[key.Interior ? 1 : 0];
            if (data == null || data.Id != mesh.GetInstanceId()) data = new SourceArrays(mesh);
            var faces = data.Select(key.Base, axis, key.Width, key.Height);
            asset.MakeLeaf(0, data, faces, key, axis, back, 0f, split);
            if (split < key.Width) asset.MakeLeaf(1, data, faces, key, axis, back, split, key.Width);
            if (asset.Full[0] == null || (split < key.Width && asset.Full[1] == null)) return null;
            return asset;
        }

        private sealed class SourceArrays
        {
            public readonly ulong Id;
            public readonly Vector3[] Positions, Normals;
            public readonly Vector2[] Pbr, Keys;
            public readonly Color[] Colors;
            public readonly int[] Indices;
            private readonly Dictionary<Vector3I, List<int>> _cells = new();
            private readonly List<int> _selected = new();

            public SourceArrays(Mesh mesh)
            {
                Id = mesh.GetInstanceId();
                var array = mesh.SurfaceGetArrays(0);
                Positions = array[(int)Mesh.ArrayType.Vertex].AsVector3Array(); Normals = array[(int)Mesh.ArrayType.Normal].AsVector3Array();
                Pbr = array[(int)Mesh.ArrayType.TexUV].AsVector2Array(); Keys = array[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
                Colors = array[(int)Mesh.ArrayType.Color].AsColorArray(); Indices = array[(int)Mesh.ArrayType.Index].AsInt32Array();
                for (int i = 0; i + 2 < Indices.Length && Keys.Length != 0; i += 3)
                {
                    int role = Mathf.RoundToInt(Keys[Indices[i]].Y);
                    if (role is not (5 or 11 or 12 or 14 or 16 or 17)) continue;
                    var mid = (Positions[Indices[i]] + Positions[Indices[i + 1]] + Positions[Indices[i + 2]]) / 3f;
                    var cell = Cell(mid);
                    if (!_cells.TryGetValue(cell, out var bucket)) _cells[cell] = bucket = new List<int>(64);
                    bucket.Add(i);
                }
            }

            public List<int> Select(Vector3 center, Vector3 axis, float width, float height)
            {
                _selected.Clear();
                var half = axis.Abs() * (width * 0.5f) + new Vector3(0.25f, 0.05f, 0.25f);
                var min = Cell(center - half); var max = Cell(center + half + Vector3.Up * height);
                for (int x = min.X; x <= max.X; x++)
                for (int z = min.Z; z <= max.Z; z++) SelectHeight(x, z, min.Y, max.Y);
                return _selected;
            }

            private void SelectHeight(int x, int z, int min, int max)
            {
                for (int y = min; y <= max; y++)
                    if (_cells.TryGetValue(new(x, y, z), out var bucket)) _selected.AddRange(bucket);
            }

            private static Vector3I Cell(Vector3 world) => (Vector3I)(world / 4f).Floor();
        }

        private void MakeLeaf(int part, SourceArrays src, List<int> faces, Key key, Vector3 axis, Vector3 back, float lo, float hi)
        {
            using var full = new SurfaceTool(); using var low = new SurfaceTool();
            full.Begin(Mesh.PrimitiveType.Triangles); low.Begin(Mesh.PrimitiveType.Triangles);
            bool anyFull = false, anyLow = false;
            Span<Corner> corners = stackalloc Corner[3];
            float sign = part == 0 ? 1f : -1f;
            float hingeAlong = part == 0 ? lo : hi;
            float span = hi - lo;
            foreach (int i in faces)
            {
                int first = src.Indices[i];
                int role = Mathf.RoundToInt(src.Keys[first].Y);
                if (!(key.Interior ? role is 11 or 12 or 16 : role is 5 or 14 or 17)) continue;
                var mid = (src.Positions[first] + src.Positions[src.Indices[i + 1]] + src.Positions[src.Indices[i + 2]]) / 3f - key.Base;
                float along = mid.Dot(axis) + key.Width * 0.5f;
                if (along < lo - 0.008f || along > hi + 0.008f || MathF.Abs(mid.Dot(back)) > 0.23f || mid.Y < -0.035f || mid.Y > key.Height + 0.04f) continue;
                for (int k = 0; k < 3; k++)
                {
                    int idx = src.Indices[i + k];
                    var rel = src.Positions[idx] - key.Base;
                    var normal = src.Normals[idx];
                    Vector3 pt = new((rel.Dot(axis) + key.Width * 0.5f - hingeAlong) * sign * HouseDoorLeafBatch.Width / span,
                        rel.Y * HouseDoorLeafBatch.Height / key.Height, rel.Dot(back) * sign);
                    Vector3 n = new(normal.Dot(axis) * sign * span / HouseDoorLeafBatch.Width,
                        normal.Y * key.Height / HouseDoorLeafBatch.Height, normal.Dot(back) * sign);
                    corners[k] = new(pt, n.Normalized(), src.Colors[idx], src.Pbr[idx], src.Keys[idx]);
                    Emit(full, corners[k]);
                }
                anyFull = true;
                anyLow |= EmitBelowSill(low, corners, key.Height);
            }
            if (anyFull) { full.Index(); Full[part] = full.Commit(); }
            if (anyLow) { low.Index(); Lower[part] = low.Commit(); }
        }

        private static bool EmitBelowSill(SurfaceTool surface, Span<Corner> triangle, float height)
        {
            Span<Corner> clipped = stackalloc Corner[4];
            int count = 0;
            float top = HouseDoorLeafBatch.Sill * HouseDoorLeafBatch.Height / height;
            for (int i = 0; i < 3; i++)
            {
                var a = triangle[i]; var b = triangle[(i + 1) % 3];
                if (a.Point.Y <= top) clipped[count++] = a;
                if ((a.Point.Y < top && b.Point.Y > top) || (a.Point.Y > top && b.Point.Y < top))
                {
                    float t = (top - a.Point.Y) / (b.Point.Y - a.Point.Y);
                    clipped[count++] = a with { Point = a.Point.Lerp(b.Point, t), Normal = a.Normal.Lerp(b.Normal, t).Normalized() };
                }
            }
            for (int i = 1; i + 1 < count; i++) { Emit(surface, clipped[0]); Emit(surface, clipped[i]); Emit(surface, clipped[i + 1]); }
            return count >= 3;
        }

        private static void Emit(SurfaceTool surface, Corner v)
        {
            surface.SetColor(v.Color); surface.SetNormal(v.Normal); surface.SetUV(v.Pbr); surface.SetUV2(v.Surface);
            surface.AddVertex(v.Point);
        }
    }
}
