// Finds intersections of conditioned roads with authored track. Only the rendered carriageway can establish its deck height.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotRailway
    {
        internal sealed class RoadEncounter
        {
            internal Line Line;
            internal Vector2 Point, TrackDir, RoadDir;
            internal float Station, NominalY, RoadHalf, Cosine, Sine;
            internal float RenderedHeadY;
            internal float RoadY = float.NaN, RoadSlope, SideSlope;
            internal bool Overpass;
            internal bool Dirt;
            internal RailwayRoadDeck.WarningFootprint[] Warnings;
            internal float HeadY => Overpass ? Math.Max(RenderedHeadY, RoadY + 6.25f) : RoadY + 0.11f;
            internal float HalfSpan => (RoadHalf + 2.5f) / Math.Abs(Sine);
            internal float Influence => HalfSpan + Math.Max(18f, Math.Abs(HeadY - RenderedHeadY) * 1.5f / 0.035f);
            internal float Weight(float station) => 1f - Mathf.SmoothStep(HalfSpan, Influence, Math.Abs(station - Station));
            internal float Surface(float station) => HeadY + RoadSlope * (station - Station) - 0.315f;
        }

        private readonly List<RoadEncounter> _encounters = new();
        private readonly Dictionary<Vector2I,List<RailEdge>> _railEdges = new();
        private bool _roadsIndexed;
        private readonly record struct RailEdge(Line Line, int Index);
        private const float SearchCellM = 48f;
        private static Vector2I SearchCell(Vector2 p) => (Vector2I)(p / SearchCellM).Floor();

        private void IndexRoadEncounters(LoadedWorldSimScene scene)
        {
            var grid = _railEdges;
            foreach (var line in _lines)
                for (var i = line.First; i < line.Last; i++)
                    IndexRailEdge(grid, line, i);
            foreach (var road in scene.Polylines)
            {
                if (road?.pointsXZ == null) continue;
                var found = new HashSet<(Line, int)>();
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var a = road.pointsXZ[i - 1]; var b = road.pointsXZ[i];
                    ScanRoadEdge(grid, new Vector2(a.x, a.y), new Vector2(b.x, b.y), road.widthMeters, road.isDirtTrack, found);
                }
            }
            _roadsIndexed = true;
        }

        private static void IndexRailEdge(Dictionary<Vector2I, List<RailEdge>> grid, Line line, int i)
        {
            if (line.Bore[i]) return;
            var a = SearchCell(Xz(line.Points[i])); var b = SearchCell(Xz(line.Points[i + 1]));
            for (var x = Math.Min(a.X, b.X); x <= Math.Max(a.X, b.X); x++)
            for (var z = Math.Min(a.Y, b.Y); z <= Math.Max(a.Y, b.Y); z++)
            {
                var key = new Vector2I(x,z);
                if (!grid.TryGetValue(key, out var edges)) grid[key] = edges = new();
                edges.Add(new RailEdge(line, i));
            }
        }

        internal bool BlocksTrack(Vector3 foot,float radius,float height)
        {
            var p=Xz(foot); float reach=2.3f+radius;
            var lo=SearchCell(p-Vector2.One*reach); var hi=SearchCell(p+Vector2.One*reach);
            for (int x=lo.X;x<=hi.X;x++)
            for (int z=lo.Y;z<=hi.Y;z++)
            {
                if (!_railEdges.TryGetValue(new Vector2I(x,z),out var edges)) continue;
                foreach (var edge in edges)
                {
                    int i=edge.Index; var line=edge.Line;
                    var a=line.Points[i]; var b=line.Points[i+1];
                    var delta=Xz(b-a);
                    float t=Math.Clamp((p-Xz(a)).Dot(delta)/Math.Max(0.0001f,delta.LengthSquared()),0f,1f);
                    if (p.DistanceSquaredTo(Xz(a)+delta*t)>reach*reach) continue;
                    float bed=RoadAdjustedBed(line,Mathf.Lerp(line.Distance[i],line.Distance[i+1],t),Mathf.Lerp(a.Y,b.Y,t));
                    if (foot.Y+height>=bed-0.5f && foot.Y<bed+5f) return true;
                }
            }
            return false;
        }

        private void ScanRoadEdge(Dictionary<Vector2I,List<RailEdge>> grid, Vector2 a, Vector2 b,
            float width, bool dirt, HashSet<(Line, int)> found)
        {
            var lo = SearchCell(a.Min(b)); var hi = SearchCell(a.Max(b));
            for (var x = lo.X; x <= hi.X; x++)
            for (var z = lo.Y; z <= hi.Y; z++)
                if (grid.TryGetValue(new Vector2I(x,z), out var edges)) ScanEdges(edges, a, b, width, dirt, found);
        }

        private void ScanEdges(List<RailEdge> edges, Vector2 a, Vector2 b, float width, bool dirt, HashSet<(Line, int)> found)
        {
            var roadDelta = b - a;
            foreach (var edge in edges)
            {
                int i = edge.Index; var line = edge.Line;
                var c = Xz(line.Points[i]); var delta = Xz(line.Points[i + 1]) - c;
                var denom = delta.Cross(roadDelta);
                if (Math.Abs(denom) < 0.001f) continue;
                var t = (a - c).Cross(roadDelta) / denom;
                var u = (a - c).Cross(delta) / denom;
                if (t < 0f || t > 1f || u < 0f || u > 1f) continue;
                var forward = delta.Normalized(); var roadDir = roadDelta.Normalized();
                var sine = forward.Y * roadDir.X - forward.X * roadDir.Y;
                if (Math.Abs(sine) < 0.22f) continue;
                var station = Mathf.Lerp(line.Distance[i], line.Distance[i+1], t);
                if (!found.Add((line, Mathf.RoundToInt(station * 4f)))) continue;
                _encounters.Add(new RoadEncounter { Line = line, Point = c + delta * t, Station = station,
                    NominalY = Mathf.Lerp(line.Points[i].Y, line.Points[i+1].Y,t) + 0.315f, TrackDir = forward,
                    RoadDir = roadDir, RoadHalf = Math.Clamp(width * 0.5f, 1.5f, 18f), Sine = sine, Cosine = forward.Dot(roadDir), Dirt = dirt });
            }
        }

        internal Vector2[] FitRoadCrossings(LoadedWorldSimScene scene, Vector2 focus, float radius, Vector3[] verts, Color[] colors)
        {
            if (!_roadsIndexed) IndexRoadEncounters(scene);
            var probes = RailwayRoadDeck.Build(_encounters, focus, radius, verts, colors);
            var changed = false;
            int levels = 0, elevated = 0;
            RoadEncounter closest = null;
            foreach (var hit in probes)
            {
                if (float.IsNaN(hit.Center.Y)) continue;
                var crossing = hit.Crossing;
                changed |= FitDeck(hit);
                if (float.IsNaN(crossing.RoadY)) continue;
                if (crossing.Overpass) elevated++; else levels++;
                if (closest == null || focus.DistanceSquaredTo(crossing.Point) < focus.DistanceSquaredTo(closest.Point))
                    closest = crossing;
            }
            if (changed)
            {
                _streamer.Clear();
                RefitStations();
            }
            if (changed && closest != null)
                GD.Print($"[RailCrossings] AtGrade={levels} Overpasses={elevated} Nearest={closest.Point} RoadY={closest.RoadY:F2} RailHeadY={closest.HeadY:F2}");
            return RailwayRoadDeck.BuildCutUvs(probes,verts);
        }

        private bool FitDeck(RailwayRoadDeck.Hit hit)
        {
            var crossing = hit.Crossing;
            crossing.RenderedHeadY = Math.Max(crossing.NominalY, _surface(crossing.Point.X, crossing.Point.Y) + 0.515f);
            var delta = crossing.RenderedHeadY - hit.Center.Y;
            if (delta < -2f) return false;
            var overpass = delta > 1.15f;
            if (!overpass) crossing.Warnings = hit.Warnings;
            if (Math.Abs(hit.Center.Y - crossing.RoadY) < 0.025f && overpass == crossing.Overpass) return false;
            if (float.IsNaN(crossing.RoadY)) crossing.Line.Crossings.Add(crossing);
            crossing.Overpass = overpass;
            crossing.RoadY = hit.Center.Y;
            crossing.RoadSlope = hit.LongitudinalSlope();
            crossing.SideSlope = hit.SideSlope();
            return true;
        }

        internal static float RoadAdjustedBed(Line line, float station, float baseY)
        {
            var strongest = 0f;
            float height = baseY;
            foreach (var cross in line.Crossings)
            {
                if (cross.Overpass && cross.HeadY == cross.RenderedHeadY) continue;
                var w = cross.Weight(station);
                if (w <= strongest) continue;
                strongest = w;
                var clamped = Math.Clamp(station, cross.Station-cross.HalfSpan, cross.Station+cross.HalfSpan);
                height = Mathf.Lerp(baseY, cross.Surface(clamped), w);
            }
            return height;
        }
    }
}
