// GodotStreetscapeDresser.Lines.cs — line-like dressing: utility poles deduped at 14 m with wires remapped to the
// kept poles (3 sagging conductors per span), fence runs cut into panels that stop at driveways and road verges,
// and hedge runs laid as stretched SM_Hedge_Box pieces.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private const float PoleSepM = 14f;
        private const float PoleSnapM = 6.5f;
        private const float MinSpanM = 1.5f, MaxSpanM = 70f;
        private const float CrossarmM = 0.95f;
        private const int WireSubdiv = 8;
        private const float FenceRoadPadM = 2.85f, FenceMaxSlope = 0.34f, FenceMaxDy = 1.15f;
        private const float DrivewayHalfM = 3f, DrivewayReachM = 12f, DriveCellM = 16f;

        private readonly Dictionary<long, List<Vector4>> _driveways = new(); // x, z, away-from-road nx, nz

        private static long GridKey(float x, float z, float cell) =>
            ((long)(int)MathF.Floor(x / cell) << 32) | (uint)(int)MathF.Floor(z / cell);

        private void AddDriveway(float x, float z)
        {
            if (_fields == null) return;
            var (nx, nz) = _fields.AwayFromRoad(x, z);
            var key = GridKey(x, z, DriveCellM);
            if (!_driveways.TryGetValue(key, out var list)) _driveways[key] = list = new List<Vector4>(2);
            list.Add(new Vector4(x, z, nx, nz));
        }

        // Inside a 6 m wide corridor running from a kerb ramp / in-lot car straight away from the road.
        private bool InDriveway(float x, float z)
        {
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!_driveways.TryGetValue(GridKey(x + ox * DriveCellM, z + oz * DriveCellM, DriveCellM), out var list)) continue;
                foreach (var d in list)
                    if (InCorridor(d, x - d.X, z - d.Y)) return true;
            }
            return false;
        }

        private static bool InCorridor(Vector4 d, float dx, float dz)
        {
            if (d.Z == 0f && d.W == 0f) return dx * dx + dz * dz < DrivewayHalfM * DrivewayHalfM;
            var across = MathF.Abs(-dx * d.W + dz * d.Z);
            var along = MathF.Abs(dx * d.Z + dz * d.W);
            return across < DrivewayHalfM && along < DrivewayReachM;
        }

        private void AddFences(List<RawLine> runs)
        {
            foreach (var run in runs)
            {
                var style = FenceStyle(run.Prefab);
                if (style < 0) { Skip(run.Prefab); continue; }
                var piece = MathF.Max(0.8f, run.Piece);
                var lastKept = false;
                var lastB = Vector3.Zero;
                for (var i = 1; i < run.Points.Length; i++)
                    LayFenceSegment(style, run.Points[i - 1], run.Points[i], piece, ref lastKept, ref lastB);
                if (lastKept) AddPost(style, lastB);
            }
        }

        private void LayFenceSegment(int style, Vector3 a, Vector3 b, float piece, ref bool lastKept, ref Vector3 lastB)
        {
            var len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            var n = Math.Max(1, (int)MathF.Round(len / piece));
            for (var k = 0; k < n; k++)
            {
                var pa = a.Lerp(b, (float)k / n);
                var pb = a.Lerp(b, (float)(k + 1) / n);
                var keep = KeepPanel(pa, pb, len / n);
                if (!keep && lastKept) AddPost(style, lastB);
                if (keep)
                {
                    AddPost(style, pa);
                    Skip("kept-fence-panel");
                    CellAt((pa.X + pb.X) * 0.5f, (pa.Z + pb.Z) * 0.5f).Panels.Add(new Panel { Style = style, A = pa, B = pb });
                }
                lastKept = keep;
                lastB = pb;
            }
        }

        private bool KeepPanel(Vector3 a, Vector3 b, float len)
        {
            var dy = MathF.Abs(b.Y - a.Y);
            if (dy > FenceMaxDy || dy > FenceMaxSlope * MathF.Max(0.1f, len)) { Skip("fence-slope"); return false; }
            float mx = (a.X + b.X) * 0.5f, mz = (a.Z + b.Z) * 0.5f;
            if (_fields.RoadEdgeDist(mx, mz) < FenceRoadPadM) { Skip("fence-road"); return false; }
            if (InDriveway(mx, mz)) { Skip("fence-driveway"); return false; }
            return true;
        }

        private void AddHedges(List<RawLine> runs)
        {
            foreach (var run in runs)
            {
                var proto = Resolve(run.Prefab);
                if (proto < 0) { Skip(run.Prefab); continue; }
                var pieceLen = MathF.Max(0.1f, _protos[proto].Mesh.GetAabb().Size.Z);
                for (var i = 1; i < run.Points.Length; i++) LayHedge(proto, run.Points[i - 1], run.Points[i], pieceLen);
            }
        }

        private void LayHedge(int proto, Vector3 a, Vector3 b, float pieceLen)
        {
            float dx = b.X - a.X, dz = b.Z - a.Z;
            var len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 0.2f) return;
            var n = Math.Max(1, (int)MathF.Round(len / pieceLen));
            var yaw = MathF.Atan2(dx, dz);
            for (var k = 0; k < n; k++)
            {
                var c = a.Lerp(b, (k + 0.5f) / n);
                AddProp(proto, c.X, c.Y, c.Z, yaw, 1f, 1f, len / n / pieceLen);
            }
        }

        private void AddPowerLines(RawFile f)
        {
            var poles = new List<RawItem>(f.Items.Count);
            foreach (var it in f.Items)
                if (Resolve(it.Prefab) >= 0) poles.Add(it);
                else Skip(it.Prefab);
            var snapGrid = new Dictionary<long, List<int>>();
            for (var i = 0; i < poles.Count; i++) GridAdd(snapGrid, poles[i].X, poles[i].Z, PoleSnapM, i);
            var ends = new int[f.Lines.Count * 2];
            var degree = new int[poles.Count];
            for (var w = 0; w < f.Lines.Count; w++) SnapWire(f.Lines[w], poles, snapGrid, ends, degree, w);
            var alias = DedupePoles(poles, degree);
            for (var i = 0; i < poles.Count; i++)
                if (alias[i] == i) poles[i] = PushPoleOffRoad(poles[i]);
            for (var i = 0; i < poles.Count; i++)
                if (alias[i] == i) AddProp(Resolve(poles[i].Prefab), poles[i].X, _ground.Sample(poles[i].X, poles[i].Z), poles[i].Z, poles[i].Yaw * Deg, poles[i].Sx, poles[i].Sy, poles[i].Sz);
            var spans = new HashSet<long>();
            for (var w = 0; w < f.Lines.Count; w++) AddSpan(f.Lines[w], poles, alias, ends[w * 2], ends[w * 2 + 1], spans);
        }

        // Critic DEFECT #6: shove a pole out of the carriageway (half-width + 1.5 m verge) along the road normal, so it sits on the verge; wires follow the moved X/Z.
        private RawItem PushPoleOffRoad(RawItem p)
        {
            var near = ResidentialPodiumGrader.FindNearestRoad(_scene, p.X, p.Z);
            if (near == null) return p;
            var road = near.Value;
            var setback = road.HalfWidth + 1.5f;
            if (road.Dist >= setback) return p;
            var n = _fields.AwayFromRoad(p.X, p.Z); // unit normal pointing off the road
            p.X += n.nx * (setback - road.Dist);
            p.Z += n.nz * (setback - road.Dist);
            return p;
        }

        private static void GridAdd(Dictionary<long, List<int>> grid, float x, float z, float cell, int i)
        {
            var key = GridKey(x, z, cell);
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(2);
            list.Add(i);
        }

        private static int Nearest(Dictionary<long, List<int>> grid, List<RawItem> poles, float x, float z, float cell, float maxD)
        {
            var best = -1;
            var bestD = maxD * maxD;
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(GridKey(x + ox * cell, z + oz * cell, cell), out var list)) continue;
                foreach (var i in list)
                {
                    float dx = poles[i].X - x, dz = poles[i].Z - z;
                    var d = dx * dx + dz * dz;
                    if (d >= bestD) continue;
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        private static void SnapWire(RawLine line, List<RawItem> poles, Dictionary<long, List<int>> grid, int[] ends, int[] degree, int w)
        {
            ends[w * 2] = ends[w * 2 + 1] = -1;
            if (line.Points.Length < 2) return;
            var a = line.Points[0];
            var b = line.Points[^1];
            ends[w * 2] = Nearest(grid, poles, a.X, a.Z, PoleSnapM, PoleSnapM);
            ends[w * 2 + 1] = Nearest(grid, poles, b.X, b.Z, PoleSnapM, PoleSnapM);
            if (ends[w * 2] >= 0) degree[ends[w * 2]]++;
            if (ends[w * 2 + 1] >= 0) degree[ends[w * 2 + 1]]++;
        }

        // Server DeduplicatePowerPolesAndRemapWires: Transformer > Strain > other, then wire degree, then x, z.
        private static int[] DedupePoles(List<RawItem> poles, int[] degree)
        {
            var order = new int[poles.Count];
            for (var i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                var c = PolePriority(poles[b].Prefab).CompareTo(PolePriority(poles[a].Prefab));
                if (c == 0) c = degree[b].CompareTo(degree[a]);
                if (c == 0) c = poles[a].X.CompareTo(poles[b].X);
                return c != 0 ? c : poles[a].Z.CompareTo(poles[b].Z);
            });
            var alias = new int[poles.Count];
            var kept = new Dictionary<long, List<int>>();
            foreach (var i in order)
            {
                var hit = Nearest(kept, poles, poles[i].X, poles[i].Z, PoleSepM, PoleSepM);
                alias[i] = hit >= 0 ? hit : i;
                if (hit < 0) GridAdd(kept, poles[i].X, poles[i].Z, PoleSepM, i);
            }
            return alias;
        }

        private static int PolePriority(string prefab) =>
            prefab.Contains("Transformer", StringComparison.Ordinal) ? 3 : prefab.Contains("Strain", StringComparison.Ordinal) ? 2 : 1;

        private void AddSpan(RawLine line, List<RawItem> poles, int[] alias, int ia, int ib, HashSet<long> seen)
        {
            if (ia < 0 || ib < 0) { Skip("wire-unsnapped"); return; }
            int ka = alias[ia], kb = alias[ib];
            if (ka == kb || !seen.Add(((long)Math.Min(ka, kb) << 32) | (uint)Math.Max(ka, kb))) return;
            var a = Attach(poles, ka, line.Points[0].Y - poles[ia].Y);
            var b = Attach(poles, kb, line.Points[^1].Y - poles[ib].Y);
            var span = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            if (span < MinSpanM || span > MaxSpanM) { Skip("wire-span"); return; }
            var armA = Crossarm(poles[ka].Yaw);
            var armB = Crossarm(poles[kb].Yaw);
            if (armA.Dot(armB) < 0f) armB = -armB;
            var cell = CellAt((a.X + b.X) * 0.5f, (a.Z + b.Z) * 0.5f);
            for (var c = -1; c <= 1; c++) AddCatenary(cell.WirePoints, a + armA * (c * CrossarmM), b + armB * (c * CrossarmM), span);
        }

        // Wire height is kept relative to the viewer pole; the pole itself is re-seated on the rendered terrain.
        private Vector3 Attach(List<RawItem> poles, int k, float heightAbovePole) =>
            new(poles[k].X, _ground.Sample(poles[k].X, poles[k].Z) + heightAbovePole, poles[k].Z);

        private static Vector3 Crossarm(float yawDeg) => new(MathF.Cos(yawDeg * Deg), 0f, -MathF.Sin(yawDeg * Deg));

        // shortcut: parabola sag max(0.35 m, 1.5% of span) stands in for a true catenary; fine at street distances.
        private static void AddCatenary(List<Vector3> pts, Vector3 a, Vector3 b, float span)
        {
            var sag = MathF.Max(0.35f, span * 0.015f);
            var prev = a;
            for (var k = 1; k <= WireSubdiv; k++)
            {
                var t = (float)k / WireSubdiv;
                var p = a.Lerp(b, t) - new Vector3(0f, sag * 4f * t * (1f - t), 0f);
                pts.Add(prev);
                pts.Add(p);
                prev = p;
            }
        }
    }
}
