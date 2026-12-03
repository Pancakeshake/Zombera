// Detects mountain bores on the railway profile and sends their shallow roof sections to the terrain cutout shader.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        internal readonly List<GodotRailway.Line> GradedRail = new();
        internal List<GodotRailway.Station> RailStations { get; private set; } = new();
        private readonly List<RoadCrossing> _railMouths = new();
        private readonly Dictionary<Vector2I, List<RoadCrossing>> _railBores = new();
        partial void AppendRailMouths(List<RoadCrossing> bores) => bores.AddRange(_railMouths);

        internal void GradeRail(Func<float,float,float> surface)
        {
            if (RailLines == null) return;
            GradedRail.Clear();
            _railMouths.Clear();
            _railBores.Clear();
            foreach (var points in RailLines) GradedRail.Add(GodotRailway.PrepareLine(points, surface, this));
            GodotRailway.JoinGrades(GradedRail);
            RailStations = new RailStationSiting(Buildings,surface).Place(GradedRail);
            foreach (var line in GradedRail) MarkBores(line, surface);
        }

        private void MarkBores(GodotRailway.Line line, Func<float,float,float> surface)
        {
            var cover = new float[line.Points.Length];
            for (var i = 0; i < cover.Length; i++)
            {
                var p = line.Points[i];
                cover[i] = surface(p.X, p.Z) - p.Y;
            }
            int iStart = line.First;
            while (iStart < line.Last)
            {
                if (cover[iStart] <= 0f && cover[iStart + 1] <= 0f) { iStart++; continue; }
                var end = iStart + 1;
                var deepest = cover[iStart];
                while (end < line.Last && cover[end] > 0f) deepest = Math.Max(deepest, cover[end++]);
                if (Math.Max(deepest, cover[end]) >= 2f) MarkBoreRun(line, cover, iStart, end);
                iStart = end;
            }
        }

        private void MarkBoreRun(GodotRailway.Line line, float[] cover, int first, int last)
        {
            Array.Fill(line.Bore, true, first, last - first);
            for (int i = first; i < last; i++) IndexBore(new RoadCrossing(line.Points[i], line.Points[i+1], 5.4f, -1));
            for (var i = first; i < last;)
            {
                var j = i + 1;
                if (Math.Min(cover[i], cover[j]) > 8f) { i = j; continue; }
                while (j < last && cover[j] < 8f && line.Distance[j + 1] - line.Distance[i] <= 12f) j++;
                var a = line.Points[i]; var b = line.Points[j];
                var overlap = (b - a).Normalized() * 0.12f;
                _railMouths.Add(new RoadCrossing(a - overlap, b + overlap, 5.4f, -1));
                i = j;
            }
        }

        private void IndexBore(RoadCrossing span)
        {
            var bounds = new Rect2(span.Start, span.End-span.Start).Abs().Grow(3f);
            var lo = CrossingCell(bounds.Position); var hi = CrossingCell(bounds.End);
            for (var x = lo.X; x <= hi.X; x++)
            for (var z = lo.Y; z <= hi.Y; z++)
            {
                var cell = new Vector2I(x,z);
                if (!_railBores.TryGetValue(cell, out var list)) _railBores[cell] = list = new();
                list.Add(span);
            }
        }

        internal bool TryRailTunnelFloor(Vector2 point, float previousY, out float floor)
        {
            floor = 0f;
            if (!_railBores.TryGetValue(CrossingCell(point), out var spans)) return false;
            float nearest = 2.8f;
            foreach (var span in spans)
            {
                if (!span.TryFloor(point, out var height)) continue;
                var difference = Math.Abs(height - previousY);
                if (difference >= nearest) continue;
                floor = height; nearest = difference;
            }
            return nearest < 2.8f;
        }

        internal Vector2 ConstrainRailTunnelSide(Vector2 previous, Vector2 next, float previousY)
        {
            return _railBores.TryGetValue(CrossingCell(previous), out var spans)
                ? SlideAlongWalls(spans,previous,next,previousY) : next;
        }
    }
}
