// GodotStreetscapeDresser.Lines.cs — Utility poles/wires, fences, hedges, continuous road edges & cul-de-sac turning heads.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private const float PoleSepM = 14f, PoleSnapM = 6.5f, MinSpanM = 1.5f, MaxSpanM = 70f, CrossarmM = 0.95f;
        private const int WireSubdiv = 8;
        private const float FenceRoadPadM = 2.85f, FenceMaxSlope = 0.34f, FenceMaxDy = 1.15f;
        private const float DrivewayHalfM = 3f, DrivewayReachM = 12f, DriveCellM = 16f;
        private readonly Dictionary<long, List<Vector4>> _driveways = new();

        private static long GridKey(float x, float z, float cell) =>
            ((long)(int)MathF.Floor(x / cell) << 32) | (uint)(int)MathF.Floor(z / cell);

        private void AddDriveway(float x, float z)
        {
            if (_fields == null) return;
            var (nx, nz) = _fields.AwayFromRoad(x, z); var key = GridKey(x, z, DriveCellM);
            if (!_driveways.TryGetValue(key, out var list)) _driveways[key] = list = new List<Vector4>(2);
            list.Add(new Vector4(x, z, nx, nz));
        }

        private bool InDriveway(float x, float z)
        {
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (_driveways.TryGetValue(GridKey(x + ox * DriveCellM, z + oz * DriveCellM, DriveCellM), out var list))
                    foreach (var d in list) if (InCorridor(d, x - d.X, z - d.Y)) return true;
            return false;
        }

        private static bool InCorridor(Vector4 d, float dx, float dz) =>
            d.Z == 0f && d.W == 0f ? dx * dx + dz * dz < DrivewayHalfM * DrivewayHalfM
                : MathF.Abs(-dx * d.W + dz * d.Z) < DrivewayHalfM && MathF.Abs(dx * d.Z + dz * d.W) < DrivewayReachM;

        private void AddFences(List<RawLine> runs)
        {
            var cornerGrid = new Dictionary<long, List<Vector3>>(2048);
            foreach (var run in runs)
            {
                var style = FenceStyle(run.Prefab);
                if (style < 0) { Skip(run.Prefab); continue; }
                var piece = MathF.Max(0.8f, run.Piece);
                if (run.Points.Length == 2 && new Vector2(run.Points[1].X - run.Points[0].X, run.Points[1].Z - run.Points[0].Z).Length() < MathF.Max(2.35f, piece * 0.62f))
                { Skip("fence-stub"); continue; }
                var lastKept = false; var lastB = Vector3.Zero; float lastLevelY = float.MinValue;
                for (var i = 1; i < run.Points.Length; i++)
                    LayFenceSegment(style, SnapFenceCorner(run.Points[i - 1], cornerGrid), SnapFenceCorner(run.Points[i], cornerGrid), piece, cornerGrid, i > 1, ref lastKept, ref lastB, ref lastLevelY);
                if (lastKept) AddCappedFencePost(style, lastB, lastLevelY, lastLevelY, cornerGrid, isCornerPier: true);
            }
        }

        private static Vector3 SnapFenceCorner(Vector3 pt, Dictionary<long, List<Vector3>> grid)
        {
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(GridKey(pt.X + ox * 2f, pt.Z + oz * 2f, 2f), out var list)) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    float dx = pt.X - list[i].X, dz = pt.Z - list[i].Z;
                    if (dx * dx + dz * dz <= 0.36f) return new Vector3(list[i].X, pt.Y, list[i].Z);
                }
            }
            return pt;
        }

        private void AddCappedFencePost(int style, Vector3 groundPt, float prevLevelY, float curLevelY, Dictionary<long, List<Vector3>> grid, bool isCornerPier)
        {
            float maxLevel = MathF.Max(prevLevelY, curLevelY), topBaseY = maxLevel > -1e8f ? MathF.Max(groundPt.Y, maxLevel) : groundPt.Y;
            float botY = groundPt.Y - 0.45f, topY = topBaseY + _fenceStyles[style].H + 0.10f;
            float pw = isCornerPier ? 0.30f : 0.22f, cw = isCornerPier ? 0.34f : 0.26f;
            AddProp(_fenceStyles[style].Post, groundPt.X, (botY + topY) * 0.5f, groundPt.Z, 0f, pw, topY - botY, pw);
            AddProp(FencePostCapProto(), groundPt.X, topY + 0.035f, groundPt.Z, 0f, cw, 0.07f, cw);
            var key = GridKey(groundPt.X, groundPt.Z, 2f);
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<Vector3>(2);
            if (list.Count < 4) list.Add(groundPt);
        }

        private void LayFenceSegment(int style, Vector3 a, Vector3 b, float piece, Dictionary<long, List<Vector3>> grid, bool isSegCorner, ref bool lastKept, ref Vector3 lastB, ref float lastLevelY)
        {
            var len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            if (len < 1.0f) { if (lastKept) { AddCappedFencePost(style, lastB, lastLevelY, lastLevelY, grid, true); lastKept = false; lastLevelY = float.MinValue; } return; }
            var n = Math.Max(1, (int)MathF.Round(len / MathF.Max(1.0f, piece)));
            if (len / n < 1.0f) n = Math.Max(1, (int)MathF.Floor(len / 1.0f));
            float panelLen = len / n, dx = (b.X - a.X) / len, dz = (b.Z - a.Z) / len, inset = MathF.Min(0.13f, panelLen * 0.18f);
            for (var k = 0; k < n; k++)
            {
                var pa = a.Lerp(b, (float)k / n); var pb = a.Lerp(b, (float)(k + 1) / n);
                float ga = _ground.Sample(pa.X, pa.Z), gb = _ground.Sample(pb.X, pb.Z);
                var gaPt = new Vector3(pa.X, ga, pa.Z); var gbPt = new Vector3(pb.X, gb, pb.Z);
                var keep = KeepPanel(gaPt, gbPt, panelLen);
                if (!keep && lastKept) { AddCappedFencePost(style, lastB, lastLevelY, lastLevelY, grid, true); lastLevelY = float.MinValue; }
                if (keep)
                {
                    float levelY = MathF.Min(ga, gb);
                    AddCappedFencePost(style, gaPt, lastKept ? lastLevelY : levelY, levelY, grid, !lastKept || (k == 0 && isSegCorner));
                    Skip("kept-fence-panel");
                    CellAt((pa.X + pb.X) * 0.5f, (pa.Z + pb.Z) * 0.5f).Panels.Add(new Panel { Style = style, A = new Vector3(pa.X + dx * inset, ga, pa.Z + dz * inset), B = new Vector3(pb.X - dx * inset, gb, pb.Z - dz * inset) });
                    lastLevelY = levelY;
                }
                lastKept = keep; lastB = gbPt;
            }
        }

        private bool KeepPanel(Vector3 a, Vector3 b, float len)
        {
            if (len < 0.85f) { Skip("fence-sliver"); return false; }
            var dy = MathF.Abs(b.Y - a.Y);
            if (dy > FenceMaxDy || dy > FenceMaxSlope * len) { Skip("fence-slope"); return false; }
            float mx = (a.X + b.X) * 0.5f, mz = (a.Z + b.Z) * 0.5f;
            if (_fields.RoadEdgeDist(mx, mz) < FenceRoadPadM) { Skip("fence-road"); return false; }
            if (InDriveway(mx, mz)) { Skip("fence-driveway"); return false; }
            if (_fields.InsideBuilding(mx, mz, 0.25f)) { Skip("fence-building"); return false; }
            return true;
        }

        private void AddHedges(List<RawLine> runs)
        {
            foreach (var run in runs)
            {
                var proto = Resolve(run.Prefab);
                if (proto < 0) { Skip(run.Prefab); continue; }
                var sz = _protos[proto].Mesh.GetAabb().Size;
                float pieceLen = MathF.Max(0.1f, sz.Z), roadPad = 1.90f + MathF.Min(0.95f, sz.X * 0.5f);
                for (var i = 1; i < run.Points.Length; i++) LayHedge(proto, run.Points[i - 1], run.Points[i], pieceLen, roadPad);
            }
        }
        private void LayHedge(int proto, Vector3 a, Vector3 b, float pieceLen, float roadPad)
        {
            float dx = b.X - a.X, dz = b.Z - a.Z, len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 0.2f) return;
            int n = Math.Max(1, (int)MathF.Round(len / pieceLen)); float yaw = MathF.Atan2(dx, dz);
            for (var k = 0; k < n; k++)
            {
                Vector3 p0 = a.Lerp(b, (float)k / n), p1 = a.Lerp(b, (k + 1f) / n), c = a.Lerp(b, (k + 0.5f) / n);
                if (!IsSegmentClearOfRoads(p0.X, p0.Z, p1.X, p1.Z, roadPad)) { Skip("hedge-road"); continue; }
                if (InDriveway(c.X, c.Z) || _carparkRect.HasPoint(new Vector2(c.X, c.Z)) || (_fields != null && (_fields.InsideScaledBuilding(c.X, c.Z, ShrubBuildingClearM) || _fields.InsideScaledBuilding(p0.X, p0.Z, 0.85f) || _fields.InsideScaledBuilding(p1.X, p1.Z, 0.85f)))) { Skip("hedge-blocked"); continue; }
                AddProp(proto, c.X, _ground.Sample(c.X, c.Z), c.Z, yaw, 1f, 1f, len / n / pieceLen);
            }
        }
        private void AddPowerLines(RawFile f)
        {
            var poles = new List<RawItem>(f.Items.Count);
            foreach (var it in f.Items)
                if (IsInCarparkOverheadClearance(it.X, it.Z)) Skip("carpark-underground-pole");
                else if (Resolve(it.Prefab) >= 0) poles.Add(it);
                else Skip(it.Prefab);
            var snapGrid = new Dictionary<long, List<int>>();
            for (var i = 0; i < poles.Count; i++) GridAdd(snapGrid, poles[i].X, poles[i].Z, PoleSnapM, i);
            int[] ends = new int[f.Lines.Count * 2], degree = new int[poles.Count];
            for (var w = 0; w < f.Lines.Count; w++) SnapWire(f.Lines[w], poles, snapGrid, ends, degree, w);
            var alias = DedupePoles(poles, degree);
            for (var i = 0; i < poles.Count; i++) if (alias[i] == i) poles[i] = PushPoleOffRoad(poles[i]);
            SnapOrphanSwitchbackPoles(poles, alias, ends);
            for (var i = 0; i < poles.Count; i++) if (alias[i] == i) AddProp(Resolve(poles[i].Prefab), poles[i].X, _ground.Sample(poles[i].X, poles[i].Z), poles[i].Z, poles[i].Yaw * Deg, poles[i].Sx, poles[i].Sy, poles[i].Sz);
            var spans = new HashSet<long>();
            for (var w = 0; w < f.Lines.Count; w++) AddSpan(f.Lines[w], poles, alias, ends[w * 2], ends[w * 2 + 1], spans);
        }
        private RawItem PushPoleOffRoad(RawItem p)
        {
            if (ResidentialPodiumGrader.FindNearestRoad(_scene, p.X, p.Z) is not { } road) return p;
            float setback = road.HalfWidth + 1.5f;
            if (road.Dist >= setback) return p;
            var (nx, nz) = _fields.AwayFromRoad(p.X, p.Z);
            p.X += nx * (setback - road.Dist); p.Z += nz * (setback - road.Dist);
            return p;
        }
        private static void GridAdd(Dictionary<long, List<int>> grid, float x, float z, float cell, int i)
        { var key = GridKey(x, z, cell); if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(2); list.Add(i); }
        private static int Nearest(Dictionary<long, List<int>> grid, List<RawItem> poles, float x, float z, float cell, float maxD)
        {
            int best = -1; float bestD = maxD * maxD;
            for (var ox = -1; ox <= 1; ox++) for (var oz = -1; oz <= 1; oz++)
                if (grid.TryGetValue(GridKey(x + ox * cell, z + oz * cell, cell), out var list))
                    foreach (var i in list) { float dx = poles[i].X - x, dz = poles[i].Z - z, d = dx * dx + dz * dz; if (d < bestD) { bestD = d; best = i; } }
            return best;
        }
        private static void SnapWire(RawLine line, List<RawItem> poles, Dictionary<long, List<int>> grid, int[] ends, int[] degree, int w)
        {
            ends[w * 2] = ends[w * 2 + 1] = -1;
            if (line.Points.Length < 2) return;
            Vector3 a = line.Points[0], b = line.Points[^1];
            ends[w * 2] = Nearest(grid, poles, a.X, a.Z, PoleSnapM, PoleSnapM); ends[w * 2 + 1] = Nearest(grid, poles, b.X, b.Z, PoleSnapM, PoleSnapM);
            if (ends[w * 2] >= 0) degree[ends[w * 2]]++; if (ends[w * 2 + 1] >= 0) degree[ends[w * 2 + 1]]++;
        }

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
            var alias = new int[poles.Count]; var kept = new Dictionary<long, List<int>>();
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
            if (IsInCarparkOverheadClearance((a.X + b.X) * 0.5f, (a.Z + b.Z) * 0.5f)) { Skip("carpark-underground-wire"); return; }
            var armA = Crossarm(poles[ka].Yaw); var armB = Crossarm(poles[kb].Yaw);
            if (armA.Dot(armB) < 0f) armB = -armB;
            var cell = CellAt((a.X + b.X) * 0.5f, (a.Z + b.Z) * 0.5f);
            for (var c = -1; c <= 1; c++) AddCatenary(cell.WirePoints, a + armA * (c * CrossarmM), b + armB * (c * CrossarmM), span);
        }

        private Vector3 Attach(List<RawItem> poles, int k, float heightAbovePole) =>
            new(poles[k].X, _ground.Sample(poles[k].X, poles[k].Z) + heightAbovePole, poles[k].Z);

        private static Vector3 Crossarm(float yawDeg) => new(MathF.Cos(yawDeg * Deg), 0f, -MathF.Sin(yawDeg * Deg));

        private static void AddCatenary(List<Vector3> pts, Vector3 a, Vector3 b, float span)
        {
            float sag = MathF.Max(0.35f, span * 0.015f); var prev = a;
            for (var k = 1; k <= WireSubdiv; k++)
            {
                float t = (float)k / WireSubdiv;
                var p = a.Lerp(b, t) - new Vector3(0f, sag * 4f * t * (1f - t), 0f);
                pts.Add(prev); pts.Add(p); prev = p;
            }
        }

        private void RenderUrbanRoadEdgeDetails(Vector2 townAnchor)
        {
            if (_scene?.Polylines == null || _ground == null) return;
            const float maxDist2 = 1400f * 1400f;
            bool hasCarpark = _carparkRect.Size.X > 0.1f;
            Vector2 cpCenter = hasCarpark ? _carparkRect.GetCenter() : _focus;
            var fogXf = new List<Transform3D>(4096); var fogCol = new List<Color>(4096);
            var curbXf = new List<Transform3D>(8192); var curbCol = new List<Color>(8192);
            var grateXf = new List<Transform3D>(2048); var grateCol = new List<Color>(2048);
            bool hasCrossing = TryLocateBoulevardCrossing(townAnchor, out var crossing);
            float carparkDriveU = _hasCarpark ? ChooseClearDrivewayCenterU() : 0f;
            int culDeSacs = 0;
            for (var rIdx = 0; rIdx < _scene.Polylines.Count; rIdx++)
            {
                var road = _scene.Polylines[rIdx];
                if (road == null || road.isDirtTrack || road.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                float hw = road.widthMeters > 0f ? road.widthMeters * 0.5f : 3.5f;
                if (hw < 2.6f || !IsPolylineWithinUrbanRange(road, _focus, cpCenter, hasCarpark, townAnchor, maxDist2)) continue;
                var pts = road.pointsXZ;
                bool hasProf = road.profileY != null && road.profileY.Count == pts.Count;
                float accumDist = 0f;
                for (var s = 0; s + 1 < pts.Count; s++)
                {
                    var a = pts[s]; var b = pts[s + 1];
                    float pY0 = hasProf ? road.profileY[s] : float.MinValue, pY1 = hasProf ? road.profileY[s + 1] : float.MinValue;
                    EmitRoadEdgeSegment(road, a.x, a.y, b.x, b.y, pY0, pY1, SmoothRoadRight(road, s), SmoothRoadRight(road, s + 1), hw, townAnchor, hasCrossing, in crossing, carparkDriveU, ref accumDist, fogXf, fogCol, curbXf, curbCol, grateXf, grateCol);
                }
                if (TryEmitCulDeSacEnd(road, 0, 1, hw, hasProf ? road.profileY[0] : float.MinValue, townAnchor, fogXf, fogCol, curbXf, curbCol)) culDeSacs++;
                if (TryEmitCulDeSacEnd(road, pts.Count - 1, pts.Count - 2, hw, hasProf ? road.profileY[^1] : float.MinValue, townAnchor, fogXf, fogCol, curbXf, curbCol)) culDeSacs++;
            }
            if (hasCrossing) EmitStorefrontBoulevardCrossing(in crossing, fogXf, fogCol, curbXf, curbCol, grateXf, grateCol);
            if (_hasCarpark) EmitCarparkDroppedKerbApron(carparkDriveU, curbXf, curbCol, fogXf, fogCol);
            EmitResidentialPathsAndDriveways(townAnchor, curbXf, curbCol);
            if (fogXf.Count > 0) AddColoredPool("RoadEdgeFogLines", fogXf, fogCol, rough: 0.78f);
            if (curbXf.Count > 0) AddColoredPool("RoadCurbsAndGutters", curbXf, curbCol, rough: 0.90f);
            if (grateXf.Count > 0) AddColoredPool("RoadStormDrainGrates", grateXf, grateCol, rough: 0.42f, metal: 0.62f);
            GD.Print($"[ROAD_DETAIL] fogLines={fogXf.Count} curbsGutters={curbXf.Count} grates={grateXf.Count} culDeSacs={culDeSacs}");
        }

        // R43-A2 (01 #1 MAJOR): Detects dead-end paved road stubs within 1200m of town and finishes them with a rounded
        // CAD-tangent cul-de-sac asphalt turning bulb, continuous curved concrete curb/sidewalk return, and soft verge skirt!
        private bool TryEmitCulDeSacEnd(
            Zombera.World.Roads.RoadPolyline selfRoad, int endIdx, int prevIdx, float hw, float profY, Vector2 townAnchor,
            List<Transform3D> fogXf, List<Color> fogCol, List<Transform3D> curbXf, List<Color> curbCol)
        {
            var e = selfRoad.pointsXZ[endIdx]; var p = selfRoad.pointsXZ[prevIdx];
            float d2 = (e.x - townAnchor.X) * (e.x - townAnchor.X) + (e.y - townAnchor.Y) * (e.y - townAnchor.Y);
            if (d2 > 1200f * 1200f || !IsDeadEndRoadPoint(selfRoad, e.x, e.y, hw)) return false;
            float ox = e.x - p.x, oz = e.y - p.y, ol = MathF.Sqrt(ox * ox + oz * oz);
            if (ol < 0.2f) return false;
            ox /= ol; oz /= ol;
            var outV = new Vector3(ox, 0f, oz); var rV = new Vector3(oz, 0f, -ox);
            float bulbR = MathF.Max(hw + 2.4f, 5.8f), halfSpan = MathF.PI - MathF.Asin(Math.Clamp(hw / bulbR, 0.25f, 0.92f));
            float cx = e.x + ox * (bulbR * 0.45f), cz = e.y + oz * (bulbR * 0.45f);
            float baseG = _ground.Sample(e.x, e.y), deckY = (profY > -1e8f ? Mathf.Max(baseG, profY) : baseG) + 0.215f;
            bool isTownCore = hw >= 3.2f && d2 <= 420f * 420f;
            var colAsph = new Color(0.22f, 0.225f, 0.24f); var colCurb = new Color(0.53f, 0.52f, 0.49f);
            var colWalk = new Color(0.55f, 0.54f, 0.51f); var colVerge = new Color(0.35f, 0.37f, 0.25f);
            const int segs = 14; float stepRad = (2f * halfSpan) / segs, chordK = stepRad * 1.15f;
            for (var i = 0; i < segs; i++)
            {
                float a = -halfSpan + (i + 0.5f) * stepRad, sa = MathF.Sin(a), ca = MathF.Cos(a);
                var rad = rV * sa + outV * ca; var tan = -rV * ca + outV * sa; // det(rad, Up, tan) = +1
                float ax = cx + rad.X * (bulbR * 0.50f), az = cz + rad.Z * (bulbR * 0.50f), ag = _ground.Sample(ax, az), aTop = Mathf.Max(ag + 0.215f, deckY) + 0.008f;
                curbXf.Add(RoadStrip(ax, (aTop + ag - 0.14f) * 0.5f, az, rad, Vector3.Up, tan, bulbR * 1.04f, aTop - (ag - 0.14f), bulbR * chordK)); curbCol.Add(colAsph);
                float fx = cx + rad.X * (bulbR - 0.34f), fz = cz + rad.Z * (bulbR - 0.34f);
                fogXf.Add(RoadStrip(fx, Mathf.Max(_ground.Sample(fx, fz) + 0.215f, deckY) + 0.014f, fz, rad, Vector3.Up, tan, 0.14f, 0.012f, (bulbR - 0.34f) * chordK)); fogCol.Add(new Color(0.90f, 0.90f, 0.87f));
                float kx = cx + rad.X * (bulbR + 0.18f), kz = cz + rad.Z * (bulbR + 0.18f);
                if (_fields != null && _fields.InsideBuilding(kx, kz, 0.25f)) continue;
                float kg = _ground.Sample(kx, kz), cTop = Mathf.Max(kg + 0.40f, deckY + 0.18f);
                curbXf.Add(RoadStrip(kx, (cTop + kg - 0.18f) * 0.5f, kz, rad, Vector3.Up, tan, 0.40f, cTop - (kg - 0.18f), (bulbR + 0.18f) * chordK)); curbCol.Add(colCurb);
                if (isTownCore)
                {
                    float wx = cx + rad.X * (bulbR + 0.98f), wz = cz + rad.Z * (bulbR + 0.98f), wg = _ground.Sample(wx, wz), wTop = Mathf.Max(wg + 0.36f, cTop - 0.02f);
                    if (_fields == null || !_fields.InsideBuilding(wx, wz, 0.25f)) { curbXf.Add(RoadStrip(wx, (wTop + wg - 0.18f) * 0.5f, wz, rad, Vector3.Up, tan, 1.32f, wTop - (wg - 0.18f), (bulbR + 0.98f) * chordK)); curbCol.Add(colWalk); }
                }
                float vr = isTownCore ? bulbR + 2.08f : bulbR + 0.82f, vx = cx + rad.X * vr, vz = cz + rad.Z * vr, vg = _ground.Sample(vx, vz), vTop = Mathf.Max(vg + 0.12f, deckY - 0.04f);
                if (_fields == null || !_fields.InsideBuilding(vx, vz, 0.25f)) { curbXf.Add(RoadStrip(vx, (vTop + vg - 0.14f) * 0.5f, vz, rad, Vector3.Up, tan, 0.96f, vTop - (vg - 0.14f), vr * chordK)); curbCol.Add(colVerge); }
            }
            return true;
        }

        private bool IsDeadEndRoadPoint(Zombera.World.Roads.RoadPolyline selfRoad, float x, float z, float hw)
        {
            var near = _scene.QueryPolylinesNear(x, z, hw + 12f);
            if (near == null) return true;
            for (var r = 0; r < near.Count; r++)
            {
                var other = near[r];
                if (other == null || other == selfRoad || other.isDirtTrack || other.pointsXZ == null || other.pointsXZ.Count < 2) continue;
                float pad = hw + (other.widthMeters > 0f ? other.widthMeters * 0.5f : 3.5f) + 4.5f, pad2 = pad * pad;
                var pts = other.pointsXZ;
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    float sx = pts[i + 1].x - pts[i].x, sz = pts[i + 1].y - pts[i].y, l2 = sx * sx + sz * sz;
                    float t = l2 > 1e-4f ? Math.Clamp(((x - pts[i].x) * sx + (z - pts[i].y) * sz) / l2, 0f, 1f) : 0f;
                    float dx = x - (pts[i].x + sx * t), dz = z - (pts[i].y + sz * t);
                    if (dx * dx + dz * dz <= pad2) return false;
                }
            }
            return true;
        }

        private static Vector2 SmoothRoadRight(Zombera.World.Roads.RoadPolyline road, int idx)
        {
            var pts = road.pointsXZ; Vector2 n0 = Vector2.Zero, n1 = Vector2.Zero;
            if (idx > 0) { var d = new Vector2(pts[idx].x - pts[idx - 1].x, pts[idx].y - pts[idx - 1].y); if (d.LengthSquared() > 0.01f) { d = d.Normalized(); n0 = new Vector2(d.Y, -d.X); } }
            if (idx + 1 < pts.Count) { var d = new Vector2(pts[idx + 1].x - pts[idx].x, pts[idx + 1].y - pts[idx].y); if (d.LengthSquared() > 0.01f) { d = d.Normalized(); n1 = new Vector2(d.Y, -d.X); } }
            if (n0 == Vector2.Zero) return n1; if (n1 == Vector2.Zero) return n0;
            var avg = n0 + n1; return avg.LengthSquared() < 1e-4f ? n1 : avg.Normalized() / Math.Clamp(avg.Normalized().Dot(n1), 0.85f, 1.0f);
        }

        private void EmitRoadEdgeSegment(
            Zombera.World.Roads.RoadPolyline selfRoad, float ax, float az, float bx, float bz, float profY0, float profY1, Vector2 rA, Vector2 rB, float hw,
            Vector2 townAnchor, bool hasCrossing, in BoulevardCrossing crossing, float carparkDriveU, ref float accumDist,
            List<Transform3D> fogXf, List<Color> fogCol, List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            float dx = bx - ax, dz = bz - az, segLen = MathF.Sqrt(dx * dx + dz * dz);
            if (segLen < 0.8f) return;
            float rx = dz / segLen, rz = -dx / segLen, stepTarget = _hasCarpark && IsSegNearCarparkMouth(ax, az, bx, bz, carparkDriveU) ? 0.85f : 3.4f;
            int steps = Math.Max(1, (int)MathF.Ceiling(segLen / stepTarget)); float stepLen = segLen / steps; bool hasProf = profY0 > -1e8f && profY1 > -1e8f;
            for (var k = 0; k < steps; k++)
            {
                float tA = (float)k / steps, tB = (k + 1f) / steps, x0 = ax + dx * tA, z0 = az + dz * tA, x1 = ax + dx * tB, z1 = az + dz * tB, cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
                if (IsInsideIntersectingRoad(selfRoad, cx, cz)) { accumDist += stepLen; continue; }
                float g0 = _ground.Sample(x0, z0), g1 = _ground.Sample(x1, z1), y0 = hasProf ? Mathf.Max(g0, Mathf.Lerp(profY0, profY1, tA)) : g0, y1 = hasProf ? Mathf.Max(g1, Mathf.Lerp(profY0, profY1, tB)) : g1;
                var fwd3D = new Vector3(x1 - x0, y1 - y0, z1 - z0); float len3D = MathF.Max(0.1f, fwd3D.Length()); fwd3D /= len3D;
                var rightVec = new Vector3(rx, 0f, rz); var upVec = fwd3D.Cross(rightVec).Normalized();
                EmitRoadStepDetails(selfRoad, x0, z0, y0, x1, z1, y1, cx, cz, (y0 + y1) * 0.5f + 0.215f, rx, rz, rA.Lerp(rB, tA), rA.Lerp(rB, tB), rightVec, upVec, fwd3D, len3D, hw, townAnchor, hasCrossing, in crossing, carparkDriveU, k, accumDist, stepLen, fogXf, fogCol, curbXf, curbCol, grateXf, grateCol);
                accumDist += stepLen;
            }
        }

        private void EmitRoadStepDetails(
            Zombera.World.Roads.RoadPolyline selfRoad, float x0, float z0, float y0, float x1, float z1, float y1,
            float cx, float cz, float deckY, float rx, float rz, Vector2 r0, Vector2 r1,
            Vector3 rightVec, Vector3 upVec, Vector3 fwdVec, float len3D, float hw, Vector2 townAnchor,
            bool hasCrossing, in BoulevardCrossing crossing, float carparkDriveU, int k, float accumDist, float stepLen,
            List<Transform3D> fogXf, List<Color> fogCol, List<Transform3D> curbXf, List<Color> curbCol,
            List<Transform3D> grateXf, List<Color> grateCol)
        {
            var colFog = new Color(0.90f, 0.90f, 0.87f); var colLoad = new Color(0.90f, 0.70f, 0.16f);
            var colGutter = new Color(0.28f, 0.29f, 0.31f); var colCurbA = new Color(0.53f, 0.52f, 0.49f); var colCurbB = new Color(0.49f, 0.48f, 0.46f);
            bool isBoulevard = hw >= 7.5f, hasParkingBay = hw >= 4.0f;
            float bayW = isBoulevard ? 3.30f : 2.45f, travelHalf = hasParkingBay ? hw - bayW : hw;
            float dTown2 = (cx - townAnchor.X) * (cx - townAnchor.X) + (cz - townAnchor.Y) * (cz - townAnchor.Y);
            bool isTownCore = hw >= 3.2f && dTown2 <= 420f * 420f, isLoadingZone = isBoulevard && dTown2 <= 75f * 75f;
            bool isRuralOuterRoad = hw < 6.5f && dTown2 > 140f * 140f && (_fields == null || _fields.NearestLowBuildingH(cx, cz, 36f, 40f) < 0f);
            bool inCrossMedian = hasCrossing && IsInsideCrossingZone(cx, cz, in crossing, 4.4f, 4.0f);
            bool inCrossBulb = hasCrossing && IsInsideCrossingZone(cx, cz, in crossing, 4.2f, 12.0f);
            if (isBoulevard && !inCrossMedian) EmitBoulevardMedianAndLaneLines(cx, cz, deckY, rx, rz, rightVec, upVec, fwdVec, len3D, travelHalf, k, fogXf, fogCol);
            int drainSlot = (int)MathF.Floor(accumDist / 18f), prevDrain = (int)MathF.Floor((accumDist - stepLen) / 18f);
            float tickStep = isLoadingZone ? 5.4f : isBoulevard ? 6.4f : 6.2f;
            int bayTickSlot = (int)MathF.Floor(accumDist / tickStep), prevBayTick = (int)MathF.Floor((accumDist - stepLen) / tickStep);
            for (int side = -1; side <= 1; side += 2)
            {
                float edgeX = cx + rx * (side * hw), edgeZ = cz + rz * (side * hw);
                if (_hasCarpark && IsInCarparkDrivewayMouth(edgeX, edgeZ, carparkDriveU, stepLen * 0.52f + 0.08f, 3.5f)) continue;
                float fogOff = hw - 0.36f, fx = cx + rx * (side * fogOff), fz = cz + rz * (side * fogOff);
                if (IsInsideIntersectingRoad(selfRoad, fx, fz)) continue;
                if (isRuralOuterRoad)
                {
                    float sx = cx + rx * (side * (hw + 0.85f)), sz = cz + rz * (side * (hw + 0.85f)), sg = _ground.Sample(sx, sz), sTop = Mathf.Max(sg + 0.32f, deckY + 0.03f);
                    curbXf.Add(RoadStrip(sx, (sTop + sg - 0.14f) * 0.5f, sz, rightVec, upVec, fwdVec, 1.92f, sTop - (sg - 0.14f), len3D + 0.08f)); curbCol.Add(new Color(0.32f, 0.34f, 0.23f));
                    continue;
                }
                fogXf.Add(RoadStrip(fx, RoadPaintY(fx, fz, deckY, fogOff, hw), fz, rightVec, upVec, fwdVec, 0.14f, 0.012f, len3D + 0.06f)); fogCol.Add(colFog);
                if (hasParkingBay && !inCrossBulb)
                {
                    if (isBoulevard) EmitContinuousBoulevardBay(x0, z0, y0, x1, z1, y1, r0, r1, side, hw, bayW, isLoadingZone, k, bayTickSlot != prevBayTick, colFog, colLoad, fogXf, fogCol);
                    else EmitCurbsideBayMarkings(cx, cz, deckY, rx, rz, side, hw, bayW, false, false, k, bayTickSlot != prevBayTick, rightVec, upVec, fwdVec, len3D, colFog, colLoad, fogXf, fogCol);
                }
                float gx = cx + rx * (side * (hw - 0.14f)), gz = cz + rz * (side * (hw - 0.14f)), gRaw = _ground.Sample(gx, gz);
                float gTop = Mathf.Max(gRaw + 0.22f, deckY + 0.032f), gBot = gRaw - 0.08f;
                curbXf.Add(RoadStrip(gx, (gTop + gBot) * 0.5f, gz, rightVec, upVec, fwdVec, 0.42f, gTop - gBot, len3D + 0.06f)); curbCol.Add(colGutter);
                float kx = cx + rx * (side * (hw + 0.16f)), kz = cz + rz * (side * (hw + 0.16f));
                if (!InDriveway(kx, kz) && (_fields == null || !_fields.InsideBuilding(kx, kz, 0.15f)))
                {
                    float kg = _ground.Sample(kx, kz), curbTop = Mathf.Max(kg + 0.40f, deckY + 0.18f), curbBot = kg - 0.18f;
                    curbXf.Add(RoadStrip(kx, (curbTop + curbBot) * 0.5f, kz, rightVec, upVec, fwdVec, 0.38f, curbTop - curbBot, len3D + 0.06f));
                    curbCol.Add(((k + (side > 0 ? 1 : 0)) & 1) == 0 ? colCurbA : colCurbB);
                    if (isTownCore) EmitUrbanSidewalkApron(cx, cz, rx, rz, side, hw, curbTop, k, rightVec, upVec, fwdVec, len3D, curbXf, curbCol);
                }
                if (drainSlot != prevDrain && (drainSlot & 1) == (side > 0 ? 1 : 0))
                {
                    EmitStormDrainGrate(gx, gTop + 0.012f, gz, rightVec, upVec, fwdVec, grateXf, grateCol);
                    EmitCurbStreetFixture(cx + rx * (side * (hw + 0.58f)), cz + rz * (side * (hw + 0.58f)), deckY, drainSlot, rightVec, upVec, fwdVec, grateXf, grateCol);
                }
            }
            int mhSlot = (int)MathF.Floor(accumDist / 34f), prevMh = (int)MathF.Floor((accumDist - stepLen) / 34f);
            if (mhSlot != prevMh && hw >= 3.2f)
            {
                float mx2 = cx + rx * (travelHalf * 0.42f), mz2 = cz + rz * (travelHalf * 0.42f), my2 = Mathf.Max(_ground.Sample(mx2, mz2) + 0.20f, deckY) + 0.024f;
                grateXf.Add(RoadStrip(mx2, my2, mz2, rightVec, upVec, fwdVec, 0.76f, 0.024f, 0.76f)); grateCol.Add(new Color(0.16f, 0.17f, 0.19f));
                grateXf.Add(RoadStrip(mx2, my2 + 0.010f, mz2, rightVec, upVec, fwdVec, 0.58f, 0.018f, 0.58f)); grateCol.Add(new Color(0.28f, 0.30f, 0.33f));
            }
        }

        // R42-A2 (02 #5 MINOR): Ultra-thin 10mm flush mitered boulevard bay stripe + non-overlapping cross-slope-matched ticks
        // terminating cleanly at the inner edge of the longitudinal stripe (zero stacked lip or thick plank side wall!).
        private void EmitContinuousBoulevardBay(
            float x0, float z0, float y0, float x1, float z1, float y1, Vector2 r0, Vector2 r1, int side, float hw, float bayW,
            bool isLoadingZone, int k, bool emitTick, Color colFog, Color colLoad, List<Transform3D> fogXf, List<Color> fogCol)
        {
            float bayOff = hw - bayW, stripeW = isLoadingZone ? 0.15f : 0.12f, midDeckY = (y0 + y1) * 0.5f + 0.215f;
            var bayCol = isLoadingZone ? colLoad : colFog;
            Vector3 prev = default, midPt = default, midR = Vector3.Right, midF = Vector3.Forward;
            for (var j = 0; j <= 3; j++)
            {
                float u = j / 3f, sx = Mathf.Lerp(x0, x1, u), sz = Mathf.Lerp(z0, z1, u), dY = Mathf.Lerp(y0, y1, u) + 0.215f;
                var sr = r0.Lerp(r1, u);
                float bx = sx + sr.X * (side * bayOff), bz = sz + sr.Y * (side * bayOff);
                var cur = new Vector3(bx, Mathf.Max(_ground.Sample(bx, bz) + 0.215f, dY) + 0.014f, bz);
                if (j > 0)
                {
                    var seg = cur - prev; float segL = MathF.Max(0.05f, seg.Length()); var fVec = seg / segL;
                    var rVec = new Vector3(fVec.Z, 0f, -fVec.X).Normalized(); var uVec = fVec.Cross(rVec).Normalized();
                    var m = (prev + cur) * 0.5f - uVec * 0.005f;
                    fogXf.Add(RoadStrip(m.X, m.Y, m.Z, rVec, uVec, fVec, stripeW, 0.010f, segL + 0.03f)); fogCol.Add(bayCol);
                    if (j == 2) { midPt = (prev + cur) * 0.5f; midR = rVec; midF = fVec; }
                }
                prev = cur;
            }
            if (emitTick)
            {
                float tickLen = isLoadingZone ? 1.18f : 0.96f;
                var p0 = midPt + midR * (side * (stripeW * 0.48f)); p0.Y = midPt.Y;
                var p1 = midPt + midR * (side * (stripeW * 0.50f + tickLen)); p1.Y = Mathf.Max(_ground.Sample(p1.X, p1.Z) + 0.215f, midDeckY) + 0.014f;
                EmitFlushCrossStripe(p0, p1, side, midF, stripeW, bayCol, fogXf, fogCol);
            }
            else if (isLoadingZone && (k & 1) == 0)
            {
                var p0 = midPt + midR * (side * 0.80f); p0.Y = Mathf.Max(_ground.Sample(p0.X, p0.Z) + 0.215f, midDeckY) + 0.014f;
                var p1 = midPt + midR * (side * 2.25f); p1.Y = Mathf.Max(_ground.Sample(p1.X, p1.Z) + 0.215f, midDeckY) + 0.014f;
                EmitFlushCrossStripe(p0, p1, side, midF, 0.14f, colLoad, fogXf, fogCol);
            }
        }

        private static void EmitFlushCrossStripe(Vector3 p0, Vector3 p1, int side, Vector3 roadF, float barW, Color col, List<Transform3D> xf, List<Color> cols)
        {
            var span = p1 - p0; float len = MathF.Max(0.05f, span.Length());
            var rAxis = (span * side) / len; var uAxis = roadF.Cross(rAxis).Normalized(); var fAxis = rAxis.Cross(uAxis).Normalized();
            var m = (p0 + p1) * 0.5f - uAxis * 0.005f;
            xf.Add(RoadStrip(m.X, m.Y, m.Z, rAxis, uAxis, fAxis, len, 0.010f, barW)); cols.Add(col);
        }
    }
}
