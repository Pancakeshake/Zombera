// Samples rendered pavement triangles at the rail crossing, including the road crown/grade on either approach.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class RailwayRoadDeck
    {
        internal sealed class Probe
        {
            internal Vector2 Position;
            internal float Y = float.NaN;
        }
        internal sealed class Hit
        {
            internal WarningFootprint[] Warnings;
            internal GodotRailway.RoadEncounter Crossing;
            internal Probe Center, Back, Front, Left, Right;
            internal float LongitudinalSlope() => float.IsFinite(Back.Y) && float.IsFinite(Front.Y)
                ? Math.Clamp((Front.Y - Back.Y) / 3f, -0.045f, 0.045f) : 0f;
            internal float SideSlope() => float.IsFinite(Left.Y) && float.IsFinite(Right.Y)
                ? Math.Clamp((Right.Y - Left.Y) / 3f, -0.2f, 0.2f) : 0f;
        }
        internal sealed record WarningFootprint(Vector2 Travel, Probe Inner, Probe Outer, Probe Post);

        private const float CellM = 24f;
        private static Vector2I Cell(Vector2 p) => (Vector2I)(p / CellM).Floor();
        private static Vector2 Xz(Vector3 p) => new(p.X, p.Z);

        internal static List<Hit> Build(List<GodotRailway.RoadEncounter> crossings, Vector2 focus,
            float radius, Vector3[] vertices, Color[] colors)
        {
            var grid = new Dictionary<Vector2I,List<Probe>>();
            var result = new List<Hit>();
            foreach (var cross in crossings)
            {
                if (focus.DistanceSquaredTo(cross.Point) > radius * radius) continue;
                var right = new Vector2(cross.TrackDir.Y, -cross.TrackDir.X);
                result.Add(new Hit { Crossing = cross, Center = Add(cross.Point),
                    Back = Add(cross.Point-cross.TrackDir*1.5f), Front = Add(cross.Point+cross.TrackDir*1.5f),
                    Left = Add(cross.Point-right*1.5f), Right = Add(cross.Point+right*1.5f),
                    Warnings = new[] { Approach(cross, cross.RoadDir, Add), Approach(cross, -cross.RoadDir, Add) } });
            }
            if (result.Count > 0)
                for (var i = 0; i < vertices.Length; i += 3)
                    if (IsCarriageway(colors[i])) SampleTriangle(grid,vertices[i],vertices[i+1],vertices[i+2]);
            return result;

            Probe Add(Vector2 p)
            {
                var key = Cell(p);
                if (!grid.TryGetValue(key,out var probes)) grid[key] = probes = new();
                var probe = new Probe { Position = p }; probes.Add(probe);
                return probe;
            }
        }

        internal static WarningFootprint Approach(GodotRailway.RoadEncounter crossing, Vector2 travel, Func<Vector2,Probe> sample)
        {
            // Keep both the verge post and the whole incoming lane outside the skewed track bed.
            var left = new Vector2(-travel.Y, travel.X);
            float verge = crossing.RoadHalf + 3.4f;
            float retreat = (6.5f + Mathf.Abs(crossing.Cosine) * verge) / Mathf.Abs(crossing.Sine);
            var center = crossing.Point - travel * retreat;
            return new(travel, sample(center + left * 0.20f), sample(center + left * (crossing.RoadHalf - 0.35f)),
                sample(center + left * verge));
        }

        private static bool IsCarriageway(Color c) =>
            (Math.Max(c.R,Math.Max(c.G,c.B)) < 0.31f && Math.Max(c.R,c.G)-c.B < 0.012f)
            || (Math.Abs(c.R - 0.48f) < 0.004f && Math.Abs(c.B - 0.23f) < 0.004f);

        internal static Vector2[] BuildCutUvs(List<Hit> hits, Vector3[] vertices)
        {
            var grid = new Dictionary<Vector2I,List<GodotRailway.RoadEncounter>>();
            foreach (var hit in hits)
            {
                var crossing = hit.Crossing;
                if (!float.IsFinite(hit.Center.Y) || !float.IsFinite(crossing.RoadY) || crossing.Overpass) continue;
                var radius = Vector2.One*(crossing.HalfSpan+4.1f/Math.Abs(crossing.Sine));
                var lo=Cell(crossing.Point-radius); var hi=Cell(crossing.Point+radius);
                for (int x=lo.X;x<=hi.X;x++)
                for (int z=lo.Y;z<=hi.Y;z++)
                {
                    var key=new Vector2I(x,z);
                    if (!grid.TryGetValue(key,out var bucket)) grid[key]=bucket=new();
                    bucket.Add(crossing);
                }
            }
            if (grid.Count==0) return null;
            var uv = new Vector2[vertices.Length];
            for (int i=0;i<vertices.Length;i+=3) TagTriangle(grid,vertices,i,uv);
            return uv;
        }

        private static void TagTriangle(Dictionary<Vector2I,List<GodotRailway.RoadEncounter>> grid,Vector3[] v,int i,Vector2[] uv)
        {
            var a=Xz(v[i]); var b=Xz(v[i+1]); var c=Xz(v[i+2]);
            var lo=Cell(a.Min(b).Min(c)); var hi=Cell(a.Max(b).Max(c));
            for (int x=lo.X;x<=hi.X;x++)
            for (int z=lo.Y;z<=hi.Y;z++)
            {
                if (!grid.TryGetValue(new Vector2I(x,z),out var bucket)) continue;
                foreach (var crossing in bucket)
                {
                    if (Math.Abs((v[i].Y+v[i+1].Y+v[i+2].Y)/3f-crossing.RoadY)>2f) continue;
                    var u=Cut(a,crossing); var w=Cut(b,crossing); var t=Cut(c,crossing);
                    var min=u.Min(w).Min(t); var max=u.Max(w).Max(t);
                    if (min.X>3f || min.Y>3f || max.X<1f || max.Y<1f) continue;
                    uv[i]=u; uv[i+1]=w; uv[i+2]=t;
                    return;
                }
            }
        }

        private static Vector2 Cut(Vector2 point,GodotRailway.RoadEncounter crossing)
        {
            var delta=point-crossing.Point;
            float x=delta.Dot(new Vector2(crossing.TrackDir.Y,-crossing.TrackDir.X));
            float station=delta.Dot(crossing.TrackDir) - x*crossing.Cosine/crossing.Sine;
            return new Vector2(2f+x/2.09f,2f+station/crossing.HalfSpan);
        }

        private static void SampleTriangle(Dictionary<Vector2I,List<Probe>> grid, Vector3 a, Vector3 b, Vector3 c)
        {
            var origin = Xz(a); var ab = Xz(b) - origin; var ac = Xz(c) - origin;
            var denom = ab.Cross(ac);
            if (Math.Abs(denom) < 0.0001f) return;
            var lo = Cell(origin.Min(Xz(b)).Min(Xz(c))); var hi = Cell(origin.Max(Xz(b)).Max(Xz(c)));
            for (var x = lo.X; x <= hi.X; x++)
            for (var z = lo.Y; z <= hi.Y; z++)
                if (grid.TryGetValue(new Vector2I(x,z), out var probes))
                    Sample(probes,origin,ab,ac,denom,a.Y,b.Y,c.Y);
        }

        private static void Sample(List<Probe> probes, Vector2 origin, Vector2 ab, Vector2 ac,
            float denom, float h0, float h1, float h2)
        {
            foreach (var probe in probes)
            {
                var offset = probe.Position - origin;
                var u = offset.Cross(ac) / denom; var v = ab.Cross(offset) / denom;
                if (u < -0.001f || v < -0.001f || u + v > 1.001f) continue;
                var h = h0 + (h1-h0)*u + (h2-h0)*v;
                if (float.IsNaN(probe.Y) || h > probe.Y) probe.Y = h;
            }
        }
    }
}
