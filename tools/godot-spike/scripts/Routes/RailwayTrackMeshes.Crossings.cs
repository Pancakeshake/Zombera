// Precast crossing panels follow the track and road skew, with wheel flangeways and tapered approach lips.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class RailwayTrackMeshes
    {
        internal static bool CheckLevelCrossing()
        {
            var line = new GodotRailway.Line { Points = new[] { new Vector3(0,0,-12), new Vector3(0,0,12) },
                Distance = new[] { 0f,24f } };
            var crossing = new GodotRailway.RoadEncounter { Line = line, Station = 12f, NominalY = 0.315f,
                RoadHalf = 4f, Sine = 1f, TrackDir = Vector2.Down, RoadDir = Vector2.Right, RoadY = 0.3f };
            line.Crossings.Add(crossing);
            var surface = new Surface();
            AddPanels(surface, crossing, Vector3.Zero, (_,_) => 0f);
            var innerEdge = MathF.Abs(surface.Positions[0].X);
            var flangeway = HalfRailCenters - 0.035f - innerEdge;
            if (flangeway < 0.068f || flangeway > 0.072f || surface.Indices.Count == 0) return false;
            var height = GodotRailway.RoadAdjustedBed(line,12f,0f) + 0.315f;
            if (Math.Abs(height - crossing.HeadY) > 0.01f) return false;
            crossing.Overpass = true;
            height = GodotRailway.RoadAdjustedBed(line,12f,0f);
            return height - 1.0f - crossing.RoadY > 4.9f;
        }

        private static void AddPanels(Surface mesh, GodotRailway.RoadEncounter crossing, Vector3 origin,
            Func<float,float,float> ground)
        {
            const float innerEdge = 0.6475f, outerEdge = 0.814f;
            AddPanel(-innerEdge, innerEdge);
            AddPanel(-2.1f, -outerEdge);
            AddPanel(outerEdge, 2.1f);
            AddPanel(-4.1f, -2.1f);
            AddPanel(2.1f, 4.1f);

            void AddPanel(float left, float right)
            {
                var span = (crossing.RoadHalf + 2.5f) / Math.Abs(crossing.Sine);
                var count = Math.Max(1, (int)Math.Ceiling(2f * span / 1.8f));
                for (var i = 0; i < count; i++)
                {
                    var a = Mathf.Lerp(-span, span, (float)i / count) + 0.007f;
                    var b = Mathf.Lerp(-span, span, (i + 1f) / count) - 0.007f;
                    var p = PanelPoint(left, a); var q = PanelPoint(right, a);
                    var r = PanelPoint(right, b); var s = PanelPoint(left, b);
                    var first = mesh.Positions.Count;
                    var normal = (s - p).Cross(q - p).Normalized();
                    var tangent = (q - p).Normalized();
                    Vertex(p,left,a); Vertex(q,right,a); Vertex(r,right,b); Vertex(s,left,b);
                    mesh.Indices.Add(first); mesh.Indices.Add(first+1); mesh.Indices.Add(first+3);
                    mesh.Indices.Add(first+3); mesh.Indices.Add(first+1); mesh.Indices.Add(first+2);
                    void Vertex(Vector3 v, float x, float station)
                    {
                        mesh.Positions.Add(v); mesh.Normals.Add(normal); mesh.Uvs.Add(new Vector2(x,station)*0.5f);
                        mesh.Tangents.Add(tangent.X); mesh.Tangents.Add(tangent.Y); mesh.Tangents.Add(tangent.Z); mesh.Tangents.Add(-1f);
                    }
                }
            }

            Vector3 PanelPoint(float x, float offset)
            {
                float station = crossing.Station + offset + x * crossing.Cosine / crossing.Sine;
                var line = crossing.Line;
                station = Math.Clamp(station, 0f, line.Distance[^1]);
                int i = Array.BinarySearch(line.Distance, station);
                i = Math.Clamp(i >= 0 ? i : ~i - 1, 0, line.Points.Length - 2);
                var a = line.Points[i]; var b = line.Points[i+1];
                var t = (station - line.Distance[i]) / (line.Distance[i+1] - line.Distance[i]);
                var bedA = GodotRailway.RoadAdjustedBed(line, line.Distance[i], Math.Max(a.Y,ground(a.X,a.Z)+0.2f));
                var bedB = GodotRailway.RoadAdjustedBed(line, line.Distance[i+1], Math.Max(b.Y,ground(b.X,b.Z)+0.2f));
                var pos = a.Lerp(b,t);
                var dir = (b - a).Normalized();
                pos += new Vector3(dir.Z,0,-dir.X).Normalized() * x;
                var head = Mathf.Lerp(bedA, bedB, t) + 0.310f;
                var road = crossing.RoadY + crossing.RoadSlope * (station-crossing.Station) + crossing.SideSlope*x;
                pos.Y = Mathf.Lerp(head, road+0.012f, Math.Clamp((Math.Abs(x)-2.1f)/2f,0f,1f));
                return pos - origin;
            }
        }
    }
}
