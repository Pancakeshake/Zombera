// Locate a continuous wall patch at a proposed plaque, accounting for openings on either face.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class KitNoticeBacking
    {
        private readonly record struct Face(Vector2 A, Vector2 B, Vector2 C, float Plane);
        private readonly Dictionary<(int Direction, int Plane, int Storey), List<Face>> _faces = new();
        private const float BinM = .10f;

        internal KitNoticeBacking(List<Vector3> vertices, List<Vector3> normals, List<Vector2> keys, List<int> indices, bool fixedGlazing = false)
        {
            for (int i = 0; i + 2 < indices.Count; i += 3)
            {
                int a = indices[i];
                int role = Mathf.RoundToInt(keys[a].Y);
                if (fixedGlazing ? role != 9 : role is not (1 or 2)) continue;
                var normal = normals[a];
                if (Mathf.Max(Mathf.Abs(normal.X), Mathf.Abs(normal.Z)) < .999f) continue;
                Index(vertices[a], vertices[indices[i + 1]], vertices[indices[i + 2]], normal);
            }
        }

        private static int Direction(Vector3 n) => Mathf.Abs(n.X) > .9f ? (n.X > 0 ? 0 : 1) : (n.Z > 0 ? 2 : 3);
        private static Vector2 Project(Vector3 p, bool xPlane) => new(xPlane ? p.Z : p.X, p.Y);

        private void Index(Vector3 a, Vector3 b, Vector3 c, Vector3 n)
        {
            int direction = Direction(n);
            bool xPlane = direction < 2;
            float plane = xPlane ? a.X : a.Z;
            var face = new Face(Project(a,xPlane), Project(b,xPlane), Project(c,xPlane), plane);
            int bottom = Mathf.FloorToInt(Mathf.Min(a.Y,Mathf.Min(b.Y,c.Y)) / 3f);
            int top = Mathf.FloorToInt(Mathf.Max(a.Y,Mathf.Max(b.Y,c.Y)) / 3f);
            for (int i = bottom; i <= top; i++)
            {
                var key = (direction, Mathf.RoundToInt(plane / BinM), i);
                if (!_faces.TryGetValue(key, out var faces)) _faces[key] = faces = new();
                faces.Add(face);
            }
        }

        internal bool Fit(Vector3 anchor, Vector3 normal, Vector2 size, out Vector3 center)
        {
            center = default;
            int direction = Direction(normal);
            bool xPlane = direction < 2;
            float plane = xPlane ? anchor.X : anchor.Z;
            var point = Project(anchor, xPlane);
            int bin = Mathf.RoundToInt(plane / BinM), level = Mathf.FloorToInt(point.Y / 3f);
            float best = float.NegativeInfinity;
            for (int i = bin-3; i <= bin+3; i++)
            {
                if (!_faces.TryGetValue((direction,i,level), out var faces)) continue;
                foreach (var face in faces)
                {
                    float offset = (face.Plane-plane) * (xPlane ? normal.X : normal.Z);
                    if (offset <= best || Mathf.Abs(offset) > .27f || !Inside(face,point)) continue;
                    if (Covers(faces, face.Plane, point, size)) best = offset;
                }
            }
            if (float.IsNegativeInfinity(best)) return false;
            center = anchor + normal * (best + .006f);
            return true;
        }

        private static bool Covers(List<Face> faces, float plane, Vector2 mid, Vector2 size)
        {
            // Nine samples include the centre and edges so an adjacent sill or door gap cannot carry the print.
            for (int y=-1; y<=1; y++)
                for (int x=-1; x<=1; x++)
                    if (!Supported(faces, plane, mid + new Vector2(x*size.X,y*size.Y)*.5f)) return false;
            return true;
        }

        private static bool Supported(List<Face> faces, float plane, Vector2 point)
        {
            foreach (var f in faces) if (Mathf.Abs(f.Plane-plane) < .001f && Inside(f,point)) return true;
            return false;
        }

        private static bool Inside(Face f, Vector2 p)
        {
            float a=(f.B-f.A).Cross(p-f.A), b=(f.C-f.B).Cross(p-f.B), c=(f.A-f.C).Cross(p-f.C);
            return (a >= -.00001f && b >= -.00001f && c >= -.00001f) || (a <= .00001f && b <= .00001f && c <= .00001f);
        }
    }
}
