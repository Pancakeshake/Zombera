// Slice the final seated boulder, before adding its tile's world origin, to preserve shared-edge precision.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotShoreRockScatter
    {
        private static void AddTalusGeometry(Transform3D pose, Aabb meshBounds, Vector3[] faces, Vector3 tileCenter,
            List<Vector3> collision, List<Vector2[]> outlines)
        {
            var bounds = pose*meshBounds;
            bool touchesWater = outlines != null && bounds.Position.Y < 0f && bounds.End.Y > 0f;
            if (collision == null && !touchesWater) return;
            Dictionary<Vector2,Vector2> links = null;
            for (int i=0; i<faces.Length; i+=3)
            {
                var a=pose*faces[i]; var b=pose*faces[i+1]; var c=pose*faces[i+2];
                if (collision != null)
                {
                    collision.Add(a); collision.Add(b); collision.Add(c);
                }
                if (!touchesWater || !GodotSurfIntersection.TryCut(a,b,c,out var cut)) continue;
                links ??= new();
                if (links.TryGetValue(cut.B,out var to) && to==cut.A) links.Remove(cut.B);
                else links[cut.A]=cut.B;
            }
            if (links != null) AddWorldRings(links,new Vector2(tileCenter.X,tileCenter.Z),outlines);
        }

        private static void AddWorldRings(Dictionary<Vector2,Vector2> links, Vector2 origin, List<Vector2[]> outlines)
        {
            var points = new List<Vector2>();
            while (links.Count > 0)
            {
                var keys = links.Keys.GetEnumerator();
                keys.MoveNext();
                var start = keys.Current;
                var node = start;
                points.Clear();
                do
                {
                    var world = origin+node;
                    if (points.Count == 0 || points[^1] != world) points.Add(world);
                    if (!links.Remove(node,out node)) break;
                } while (node != start);
                if (points.Count < 3 || node != start) continue;
                if (points[^1] == points[0]) points.RemoveAt(points.Count-1);
                if (points.Count >= 3) outlines.Add(points.ToArray());
            }
        }
    }
}
