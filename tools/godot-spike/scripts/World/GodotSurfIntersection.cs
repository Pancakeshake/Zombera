// Intersect actual terrain and rock triangles with mean sea level in the same XZ frame as the water.
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotSurfIntersection
    {
        internal readonly record struct Cut(Vector2 A, Vector2 B);

        internal static bool TryCut(Vector3 a, Vector3 b, Vector3 c, out Cut cut)
        {
            cut = default;
            bool landA = a.Y > 0f, landB = b.Y > 0f, landC = c.Y > 0f;
            if (landA == landB && landB == landC) return false;
            // Assign both triangles of a shared edge the same low-to-high interpolation.
            if (landA == landB) (a,b,c) = (c,a,b);
            else if (landA == landC) (a,b,c) = (b,c,a);
            var ab = Cross(a,b);
            var ac = Cross(a,c);
            cut = a.Y > 0f ? new Cut(ab,ac) : new Cut(ac,ab);
            return cut.A != cut.B;
        }

        private static Vector2 Cross(Vector3 a, Vector3 b)
        {
            if (a.Y > b.Y) (a,b) = (b,a);
            float t = -a.Y / (b.Y-a.Y);
            return new(Mathf.Lerp(a.X,b.X,t), Mathf.Lerp(a.Z,b.Z,t));
        }
    }
}
