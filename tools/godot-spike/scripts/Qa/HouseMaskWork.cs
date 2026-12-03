// Count exact vertex-shader texture fetches over the fixture mesh vertices and verify every mask decision.
using Godot;
using System;
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    internal static class HouseMaskWork
    {
        private sealed class Mask
        {
            internal readonly int Count;
            internal readonly Vector3 Min, Max;
            internal readonly Vector2 Scale;
            private readonly int _side, _slices;
            private readonly float _floorScale;
            internal readonly float[] Rows;
            internal long Reads;
            internal Mask(ShaderMaterial m, bool indexed, float[] source = null)
            {
                Count = m.GetShaderParameter("active_entrance_count").AsInt32();
                if (Count == 0) return;
                Min = m.GetShaderParameter("opening_bounds_min").AsVector3(); Max = m.GetShaderParameter("opening_bounds_max").AsVector3();
                if (indexed)
                {
                    Scale = m.GetShaderParameter("opening_grid_scale").AsVector2();
                    _side = m.GetShaderParameter("opening_grid_side").AsInt32();
                    _slices = m.GetShaderParameter("opening_floor_count").AsInt32();
                    _floorScale = m.GetShaderParameter("opening_floor_scale").AsSingle();
                }
                if (source != null) { Rows = source; return; }
                using var pixels = m.GetShaderParameter("active_entrances").As<Texture2D>().GetImage();
                var bytes = pixels.GetData(); Rows = new float[bytes.Length / 4]; Buffer.BlockCopy(bytes, 0, Rows, 0, bytes.Length);
            }

            internal bool Hidden(Vector3 position, int role)
            {
                if (Count == 0 || position.X < Min.X || position.Y < Min.Y || position.Z < Min.Z ||
                    position.X > Max.X || position.Y > Max.Y || position.Z > Max.Z) return false;
                int first = 0, len = Count;
                if (Scale.X > 0)
                {
                    int x = Math.Clamp((int)MathF.Floor((position.X - Min.X) * Scale.X), 0, _side - 1);
                    int z = Math.Clamp((int)MathF.Floor((position.Z - Min.Z) * Scale.Y), 0, _side - 1);
                    int y = Math.Clamp((int)MathF.Floor((position.Y - Min.Y) * _floorScale), 0, _slices - 1);
                    int header = (x + _side * (z + _side * y)) * 8 + (role == 9 ? 2 : 0);
                    first = (int)Rows[header]; len = (int)Rows[header + 1]; Reads++;
                }
                for (int i = first; i < first + len; i++) if (Hit(position, role, i * 8)) return true;
                return false;
            }

            private bool Hit(Vector3 p, int role, int k)
            {
                Reads++;
                float x = p.X - Rows[k], z = p.Z - Rows[k + 2], r = Rows[k + 3] + 0.3f;
                if (x * x + z * z > r * r) return false;
                Reads++;
                float y = p.Y - Rows[k + 1];
                return ((role == 9) == (Rows[k + 7] > 0.5f)) && y >= -0.06f && y <= Rows[k + 6] + 0.06f &&
                    MathF.Abs(x * Rows[k + 4] + z * Rows[k + 5]) < 0.22f && MathF.Abs(x * Rows[k + 5] - z * Rows[k + 4]) <= Rows[k + 3] + 0.04f;
            }
        }

        internal static bool TestWindow(ShaderMaterial material, float[] encodedMask, Vector3 at) =>
            new Mask(material, true, encodedMask).Hidden(at, 9);

        internal static string Compare(string mode, List<(Mesh Mesh, Transform3D Frame)> lots, ShaderMaterial original, ShaderMaterial candidate)
        {
            var a = new Mask(original, false); var b = new Mask(candidate, true);
            var cached = new Dictionary<Mesh, (Vector3[] Pos, Vector2[] Key)>();
            long eligible = 0, disagreements = 0;
            foreach (var lot in lots)
            {
                if (!cached.TryGetValue(lot.Mesh, out var vertices))
                {
                    using var arrays = lot.Mesh.SurfaceGetArrays(0);
                    vertices = (arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array(), arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array());
                    cached.Add(lot.Mesh, vertices);
                }
                for (int i = 0; i < vertices.Pos.Length; i++)
                {
                    int role = Mathf.RoundToInt(vertices.Key[i].Y);
                    if (role is not (5 or 9 or 14 or 17)) continue;
                    eligible++;
                    var p = lot.Frame * vertices.Pos[i];
                    if (a.Hidden(p, role) != b.Hidden(p, role)) disagreements++;
                }
            }
            if (disagreements != 0) throw new InvalidOperationException($"{mode}: {disagreements} mask disagreements");
            return $"{mode},{a.Count},{eligible},{a.Reads},{b.Reads},{disagreements}";
        }
    }
}
