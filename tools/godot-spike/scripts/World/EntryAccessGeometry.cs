// Batch the visible entrance profiles into a single shared-material surface; each toe meets three sampled ground points.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class EntryAccessGeometry
    {
        private readonly List<Vector3> _vertices = new(), _normals = new();
        private readonly List<Vector2> _pbr = new(), _keys = new();
        private readonly List<Color> _colors = new();
        private readonly List<int> _indices = new();
        private GodotKitLibrary.Finish _finish;

        public void Reset()
        {
            _vertices.Clear(); _normals.Clear(); _pbr.Clear(); _keys.Clear(); _colors.Clear(); _indices.Clear();
        }

        public void Add(BuildingEntryAccess p)
        {
            float sill = p.Threshold.Y, foot = p.FootCenter;
            float baseY = MathF.Min(sill, MathF.Min(foot, MathF.Min(p.FootLeft, p.FootRight))) - 0.35f;
            Landing(p, sill, baseY);
            int count = Math.Max(1, p.Steps);
            for (int s = 0; s < count; s++)
            {
                float y0 = Mathf.Lerp(sill, foot, (float)s / count), y1 = Mathf.Lerp(sill, foot, (s + 1f) / count);
                float z0 = p.Landing + p.Run * s / count, z1 = p.Landing + p.Run * (s + 1f) / count;
                if (p.Steps > 0) Riser(p, z0, y0, y1);
                Strip(p, z0, z1, p.Steps > 0 ? y1 : y0, y1, baseY);
            }
            float z = p.Landing + p.Run, h = p.Width * 0.5f;
            ToeHalf(p, -h, 0, z, p.FootLeft, foot, baseY);
            ToeHalf(p, 0, h, z, foot, p.FootRight, baseY);
            if (p.Steps < 3) return;
            AddRail(p, -h - 0.025f);
            AddRail(p, h + 0.025f);
        }

        private static Vector3 At(BuildingEntryAccess p, float side, float z, float y) =>
            (p.RunStart + p.RunRight * side + p.RunOut * (z - p.Landing)) with { Y = y };

        private void Landing(BuildingEntryAccess p, float y, float bottom)
        {
            var r = p.Right * (p.Width * 0.5f); var front = p.Threshold + p.Out * p.Landing;
            var a = p.Threshold - r; var b = p.Threshold + r; var c = front + r; var d = front - r;
            _finish = p.TreadFinish;
            Quad(a,b,c,d);
            _finish = p.RiserFinish;
            Quad(d, d with {Y=bottom}, a with {Y=bottom}, a);
            Quad(b, b with {Y=bottom}, c with {Y=bottom}, c);
            Quad(c, c with {Y=bottom}, d with {Y=bottom}, d);
        }

        private void Strip(BuildingEntryAccess p, float z0, float z1, float y0, float y1, float bottom)
        {
            float h = p.Width * 0.5f;
            var a = At(p, -h, z0, y0); var b = At(p, h, z0, y0); var c = At(p, h, z1, y1); var d = At(p, -h, z1, y1);
            _finish = p.TreadFinish;
            Quad(a, b, c, d);
            _finish = p.RiserFinish;
            Quad(d, At(p, -h, z1, bottom), At(p, -h, z0, bottom), a);
            Quad(b, At(p, h, z0, bottom), At(p, h, z1, bottom), c);
        }

        private void Riser(BuildingEntryAccess p, float z, float from, float to)
        {
            float h = p.Width * 0.5f;
            _finish = p.RiserFinish;
            Quad(At(p, -h, z, from), At(p, h, z, from), At(p, h, z, to), At(p, -h, z, to));
        }

        private void ToeHalf(BuildingEntryAccess p, float x0, float x1, float z, float y0, float y1, float bottom)
        {
            _finish = GodotKitLibrary.Finish.ConcreteFloor;
            var a = At(p, x0, z, p.FootCenter); var b = At(p, x1, z, p.FootCenter);
            var c = At(p, x1, p.Length, y1); var d = At(p, x0, p.Length, y0);
            Quad(a, b, c, d);
            if (x0 < 0) Quad(d, At(p, x0, p.Length, bottom), At(p, x0, z, bottom), a);
            if (x1 > 0) Quad(b, At(p, x1, z, bottom), At(p, x1, p.Length, bottom), c);
        }

        private void AddRail(BuildingEntryAccess p, float side)
        {
            _finish = p.TreadFinish == GodotKitLibrary.Finish.Deck ? GodotKitLibrary.Finish.Deck : GodotKitLibrary.Finish.Galvanised;
            const float railHeight = 0.90f;
            var top = At(p, side, p.Landing - 0.12f, p.Threshold.Y);
            var bottom = At(p, side, p.Landing + p.Run - 0.08f, p.FootCenter);
            int spans = Math.Max(1, (int)MathF.Ceiling(top.DistanceTo(bottom) / 1.35f));
            for (int i = 0; i <= spans; i++)
            {
                float t = (float)i / spans;
                var point = top.Lerp(bottom, t);
                // Embed each post below its local tread so a stepped run leaves no suspended uprights.
                Bar(point - Vector3.Up * 0.18f, point + Vector3.Up * railHeight, p.RunRight, 0.034f);
            }
            Bar(top + Vector3.Up * railHeight, bottom + Vector3.Up * railHeight, p.RunRight, 0.048f);
            Bar(top + Vector3.Up * 0.48f, bottom + Vector3.Up * 0.48f, p.RunRight, 0.025f);
        }

        private void Bar(Vector3 a, Vector3 b, Vector3 right, float thickness)
        {
            var across = right * (0.5f * thickness);
            var depth = (b - a).Normalized().Cross(right) * (0.5f * thickness);
            var a0 = a - across - depth; var a1 = a + across - depth;
            var a2 = a + across + depth; var a3 = a - across + depth;
            var offset = b - a;
            Quad(a0, a1, a2, a3); Quad(a3 + offset, a2 + offset, a1 + offset, a0 + offset);
            Quad(a1, a0, a0 + offset, a1 + offset); Quad(a2, a1, a1 + offset, a2 + offset);
            Quad(a3, a2, a2 + offset, a3 + offset); Quad(a0, a3, a3 + offset, a0 + offset);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int first = _vertices.Count;
            var normal = (c - a).Cross(b - a).Normalized();
            _vertices.Add(a); _vertices.Add(b); _vertices.Add(c); _vertices.Add(d);
            for (int i = 0; i < 4; i++)
            {
                _normals.Add(normal); _pbr.Add(new Vector2(0.8f, 0f));
                _keys.Add(new Vector2((int)_finish + 1, 8));
                var tint = _finish == GodotKitLibrary.Finish.Galvanised ? new Color(0.21f, 0.24f, 0.25f, 0f) : new Color(0.43f, 0.40f, 0.35f, 0f);
                _colors.Add(tint);
            }
            _indices.Add(first); _indices.Add(first + 1); _indices.Add(first + 2);
            _indices.Add(first); _indices.Add(first + 2); _indices.Add(first + 3);
        }

        public ArrayMesh Commit()
        {
            var mesh = new ArrayMesh();
            if (_indices.Count == 0) return mesh;
            using var a = new Godot.Collections.Array(); a.Resize((int)Mesh.ArrayType.Max);
            a[(int)Mesh.ArrayType.Vertex] = _vertices.ToArray(); a[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
            a[(int)Mesh.ArrayType.Color] = _colors.ToArray(); a[(int)Mesh.ArrayType.TexUV] = _pbr.ToArray();
            a[(int)Mesh.ArrayType.TexUV2] = _keys.ToArray(); a[(int)Mesh.ArrayType.Index] = _indices.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a);
            return mesh;
        }
    }
}
