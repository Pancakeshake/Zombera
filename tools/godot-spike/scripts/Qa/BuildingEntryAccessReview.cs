// Catalog-wide numerical check of the actual shared staircase/ramp mesh, including its cross-sloped toe.
using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class BuildingEntryAccessReview
    {
        internal static void Check(string kit, KitGroundFloor floor)
        {
            if (floor?.Doors is not { Length: > 0 }) throw new InvalidDataException($"{kit} has no grounded entrances.");
            HouseGarageReview.CheckOnce();
            var builder = new EntryAccessGeometry();
            var transform = new Transform3D(new Basis(Vector3.Up, -0.86f) * Basis.FromScale(new(1.16f, 0.88f, 0.93f)), new(33f, 16f, -41f));
            foreach (var d in floor.Doors)
            {
                var sill = transform * new Vector3(d.X, d.Y, d.Z);
                var localOut = new Vector3(d.Nx, 0, d.Nz);
                var normal = (transform.Basis * localOut).Normalized();
                float width = d.Width * (transform.Basis * Vector3.Up.Cross(localOut)).Length();
                CheckGrade(kit, sill, normal, width, d.Profile == "sectional", 0.0f, 0f, builder);
                CheckGrade(kit, sill, normal, width, d.Profile == "sectional", 0.82f, 0.065f, builder);
                CheckGrade(kit, sill, normal, width, d.Profile == "sectional", -0.48f, -0.04f, builder);
                CheckGrade(kit, sill, normal, width, d.Profile == "sectional", 0.68f, 0.06f, builder, -1);
                CheckGrade(kit, sill, normal, width, d.Profile == "sectional", 0.52f, -0.03f, builder, 1);
            }
        }

        private static void CheckGrade(string kit, Vector3 sill, Vector3 outward, float width, bool vehicle,
            float baseRise, float slope, EntryAccessGeometry builder, int turn = 0)
        {
            float Ground(float x, float z) => sill.Y - baseRise + (x - sill.X) * slope - (z - sill.Z) * slope * 0.55f;
            var p = BuildingEntryAccess.Fit(sill, outward, width, vehicle, Ground, turn: turn);
            p.SetKitFinish(kit);
            if (p.Width < width || (vehicle && p.Steps != 0) || (p.Steps > 0 && MathF.Abs(p.Rise) / p.Steps > 0.1751f))
                throw new InvalidDataException($"{kit} has invalid entrance proportions.");
            builder.Reset(); builder.Add(p);
            using var mesh = builder.Commit();
            using var arrays = mesh.SurfaceGetArrays(0);
            Vector3[] v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            int[] indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            CheckTop(kit, p, v, indices, p.Landing * 0.52f, 0.13f);
            int levels = Math.Max(1, p.Steps);
            for (int step = 0; step < levels; step++)
                CheckTop(kit, p, v, indices, p.Landing + (step + 0.37f) * p.Run / levels, -0.16f);
            CheckTop(kit, p, v, indices, p.Landing + p.Run + p.Toe * 0.41f, 0.34f);
            CheckTop(kit, p, v, indices, p.Landing + p.Run + p.Toe * 0.66f, -0.39f);
            foreach (float side in new[] { -0.5f, 0f, 0.5f })
            {
                var toe = p.RunStart + p.RunOut * (p.Run + p.Toe) + p.RunRight * (p.Width * side);
                if (!p.TryHeight(toe.X, toe.Z, out float height) || MathF.Abs(height - Ground(toe.X, toe.Z)) > 0.002f)
                    throw new InvalidDataException($"{kit} entrance has a suspended toe.");
            }
        }

        private static void CheckTop(string kit, BuildingEntryAccess p, Vector3[] v, int[] ix, float along, float side)
        {
            var point = along < p.Landing ? p.Threshold + p.Out * along + p.Right * (p.Width * side)
                : p.RunStart + p.RunOut * (along - p.Landing) + p.RunRight * (p.Width * side);
            if (!p.TryHeight(point.X, point.Z, out float y)) throw new InvalidDataException($"{kit} has no walkable entrance.");
            float top = float.NegativeInfinity;
            for (int i = 0; i < ix.Length; i += 3)
            {
                Vector3 a = v[ix[i]], b = v[ix[i+1]], c = v[ix[i+2]];
                float det = (b.Z-c.Z)*(a.X-c.X)+(c.X-b.X)*(a.Z-c.Z);
                if (MathF.Abs(det) < 0.000001f) continue;
                float u = ((b.Z-c.Z)*(point.X-c.X)+(c.X-b.X)*(point.Z-c.Z))/det;
                float w = ((c.Z-a.Z)*(point.X-c.X)+(a.X-c.X)*(point.Z-c.Z))/det;
                if (u < -0.0001f || w < -0.0001f || u+w > 1.0001f) continue;
                top = MathF.Max(top, u*a.Y+w*b.Y+(1f-u-w)*c.Y);
            }
            if (MathF.Abs(top - y) > 0.002f) throw new InvalidDataException($"{kit} stair mesh top differs from gameplay ({top} versus {y}).");
        }
    }
}
