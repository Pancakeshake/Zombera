// Keeps the authored rail alignment, reconciles shared junction grades, and streams its track by terrain cell.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotRailway
    {
        private const float CellM = 256f;
        private const float GradeLimit = 0.035f;
        internal const float TieSpacing = 0.62f;
        internal readonly record struct Station(Vector3 Position, Vector3 Forward, Vector3 Side, Vector3 Foot)
        {
            internal float DeckGrade {get;init;}
            internal Basis StructureBasis
            {
                get
                {
                    var along=(Side.Cross(Vector3.Up)+Vector3.Up*DeckGrade).Normalized();
                    return new(Side,along.Cross(Side),along);
                }
            }
        }
        internal sealed class Line
        {
            internal Vector3[] Points;
            internal float[] Distance;
            internal bool[] Bore;
            internal bool[] Water;
            internal int First, Last;
            internal bool BufferFirst, BufferLast;
            internal readonly List<RoadEncounter> Crossings = new();
        }
        private readonly record struct Run(Line Line, int First, int Last);
        private static readonly ConditionalWeakTable<LoadedWorldSimScene, GodotRailway> Live = new();
        private readonly List<Line> _lines;
        private readonly Dictionary<Vector2I, List<Run>> _cells = new();
        private readonly GodotCellStreamer _streamer;
        private readonly Node3D _root = new() { Name = "AuthoredRailway" };
        private readonly Func<float, float, float> _surface;
        private readonly RailwayTrackMeshes _meshes = new();
        private readonly RailStationSiting _stationSiting;
        internal event Action StationsChanged;
        private readonly Vector2 _gridOrigin;
        internal IReadOnlyList<Line> Lines => _lines;
        internal List<Station> Stations { get; }
        internal int SegmentCount { get; private set; }
        internal bool Busy => _streamer.Busy;

        internal static GodotRailway Create(Node3D parent, GodotWorldSceneData data, LoadedWorldSimScene scene,
            Func<float, float, float> surface, Vector2 focus)
        {
            if (data.RailLines == null) return null;
            var railway = new GodotRailway(parent, data, surface);
            Live.AddOrUpdate(scene, railway);
            railway._streamer.Update(focus - railway._gridOrigin, buildAll: true);
            return railway;
        }

        internal static bool TryGet(LoadedWorldSimScene scene, out GodotRailway railway)
        {
            railway = null;
            return scene != null && Live.TryGetValue(scene, out railway);
        }

        private GodotRailway(Node3D parent, GodotWorldSceneData data, Func<float, float, float> surface)
        {
            _surface = surface;
            parent.AddChild(_root);
            var min = new Vector2(data.OriginX, data.OriginZ);
            var max = min + new Vector2(data.GridW, data.GridH) * data.Cell;
            _lines = data.GradedRail;
            Stations = data.RailStations;
            _stationSiting=new RailStationSiting(data.Buildings,surface);
            RefitStations();
            foreach (var line in _lines)
            {
                SegmentCount += line.Last - line.First;
                foreach (var point in line.Points)
                {
                    min = min.Min(Xz(point));
                    max = max.Max(Xz(point) + Vector2.One);
                }
            }
            _gridOrigin = (min / CellM).Floor() * CellM;
            foreach (var line in _lines)
            {
                IndexRuns(line);
            }
            _streamer = new GodotCellStreamer(CellM, 1050f, 2, max - _gridOrigin, BuildCell);
        }

        internal static Line PrepareLine(Vector3[] source, Func<float,float,float> surface, GodotWorldSceneData data)
        {
            var points = (Vector3[])source.Clone();
            var distance = new float[points.Length];
            var cover = new float[points.Length];
            var water = new bool[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                var p = points[i];
                var dir = Xz(source[Math.Min(i+1,source.Length-1)]-source[Math.Max(0,i-1)]).Normalized();
                var side = dir.Orthogonal()*1.45f;
                var ground = Math.Max(surface(p.X,p.Z),Math.Max(surface(p.X+side.X,p.Z+side.Y),surface(p.X-side.X,p.Z-side.Y)));
                cover[i] = ground - p.Y;
                points[i].Y = Math.Max(p.Y, ground + 0.23f);
                water[i] = data.IsWater(p.X,p.Z);
                if (water[i]) points[i].Y = Math.Max(points[i].Y, data.WaterY(p.X,p.Z,ground) + 2.6f);
                if (i > 0) distance[i] = distance[i - 1] + Xz(p).DistanceTo(Xz(source[i - 1]));
            }
            KeepMountainGrades(source, points, cover, distance);
            return new Line { Points = points, Distance = distance, Water = water, Bore = new bool[points.Length - 1], Last=points.Length-1 };
        }

        private static void KeepMountainGrades(Vector3[] source, Vector3[] p, float[] cover, float[] distance)
        {
            // Ride the final town/country grade. Only an extended deep cut warrants an actual bore.
            for (var i = 0; i < p.Length;)
            {
                if (cover[i] <= 2.4f) { i++; continue; }
                var start = i; var deepest = 0f;
                while (i < p.Length && cover[i] > 2.4f) deepest = Math.Max(deepest, cover[i++]);
                if (deepest < 36f || distance[i-1] - distance[start] < 120f) continue;
                for (var k = start; k < i; k++) p[k].Y = source[k].Y + 2.4f;
            }
        }

        private static Vector2 Xz(Vector3 p) => new(p.X, p.Z);

        internal static void JoinGrades(List<Line> lines)
        {
            var heights = new Dictionary<Vector2, float>();
            // Propagate a grade constraint across shared endpoints. Each pass can cross one more line.
            for (var pass = 0; pass <= lines.Count; pass++)
            {
                var changed = false;
                foreach (var line in lines)
                {
                    var p = line.Points;
                    p[0].Y = Math.Max(p[0].Y, heights.GetValueOrDefault(Xz(p[0]), p[0].Y));
                    p[^1].Y = Math.Max(p[^1].Y, heights.GetValueOrDefault(Xz(p[^1]), p[^1].Y));
                    RaiseApproach(line, p.Length - 1, -1);
                    RaiseApproach(line, 0, 1);
                    changed |= Remember(p[0]);
                    changed |= Remember(p[^1]);
                }
                if (!changed) break;
            }
            bool Remember(Vector3 endpoint)
            {
                var key = Xz(endpoint);
                if (heights.TryGetValue(key, out var old) && Math.Abs(old - endpoint.Y) < 0.00001f) return false;
                heights[key] = endpoint.Y;
                return true;
            }
        }

        private static void RaiseApproach(Line line, int start, int step)
        {
            var points = line.Points;
            for (var i = start + step; i >= 0 && i < points.Length; i += step)
            {
                var run = Math.Abs(line.Distance[i] - line.Distance[i - step]);
                points[i].Y = Math.Max(points[i].Y, points[i - step].Y - GradeLimit * run);
            }
        }

        private void IndexRuns(Line line)
        {
            var start = line.First;
            var cell = SegmentCell(line, start);
            for (var i = start+1; i < line.Last; i++)
            {
                var next = SegmentCell(line, i);
                if (next == cell) continue;
                AddRun(cell, new Run(line, start, i));
                start = i;
                cell = next;
            }
            AddRun(cell, new Run(line, start, line.Last));
        }

        private Vector2I SegmentCell(Line line, int i)
        {
            var mid = (line.Points[i] + line.Points[i + 1]) * 0.5f;
            return (Vector2I)((Xz(mid) - _gridOrigin) / CellM).Floor();
        }

        private void AddRun(Vector2I cell, Run run)
        {
            if (!_cells.TryGetValue(cell, out var runs)) _cells.Add(cell, runs = new List<Run>());
            runs.Add(run);
        }

        internal void Update(Vector2 focus) => _streamer.Update(focus - _gridOrigin);

        private void RefitStations()
        {
            var next=_stationSiting.Place(_lines,true);
            if(Stations.Count==next.Count && Stations.TrueForAll(next.Contains))return;
            Stations.Clear();
            Stations.AddRange(next);
            StationsChanged?.Invoke();
        }

        internal void Unmount() => _root.QueueFree();

        private Node3D BuildCell(int x, int z)
        {
            if (!_cells.TryGetValue(new Vector2I(x, z), out var runs)) return null;
            var tile = new Node3D { Name = $"Rail_{x}_{z}", Position = new Vector3(
                _gridOrigin.X + x * CellM, 0f, _gridOrigin.Y + z * CellM) };
            var geometry = new RailwayTrackMeshes.Tile(tile.Position, _surface);
            foreach (var run in runs) geometry.Append(run.Line, run.First, run.Last);
            _meshes.Upload(geometry, tile);
            _root.AddChild(tile);
            return tile;
        }

        internal bool ValidProfile()
        {
            var junctions = new Dictionary<Vector2, float>();
            foreach (var line in _lines)
            {
                if (line.Last <= line.First) return false;
                foreach (var p in new[] { line.Points[line.First], line.Points[line.Last] })
                {
                    if (Math.Abs(junctions.GetValueOrDefault(Xz(p), p.Y) - p.Y) > 0.01f) return false;
                    junctions[Xz(p)] = p.Y;
                }
                for (var i = line.First+1; i <= line.Last; i++)
                    if (Math.Abs(line.Points[i].Y - line.Points[i - 1].Y) >
                        GradeLimit * (line.Distance[i] - line.Distance[i - 1]) + 0.001f) return false;
            }
            foreach (var station in Stations)
                if (station.Position.Y + 0.925f - station.Foot.Y is < 0.15f or > 2.35f) return false;
            return Stations.Count <= junctions.Count;
        }
    }
}
