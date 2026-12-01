// GodotStreetscapeDresser.Lines.Crossings.cs — Urban crossing sculpting, 95m switchback pole rescue, and seamless carpark kerb crossover.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private readonly struct BoulevardCrossing
        {
            public readonly float Cx, Cz, DeckY, Hw;
            public readonly Vector3 Right, Up, Fwd;
            public BoulevardCrossing(float cx, float cz, float deckY, float hw, Vector3 r, Vector3 u, Vector3 f)
            { Cx = cx; Cz = cz; DeckY = deckY; Hw = hw; Right = r; Up = u; Fwd = f; }
        }

        private static bool IsInsideCrossingZone(float x, float z, in BoulevardCrossing c, float halfAlongM, float halfAcrossM)
        {
            float dx = x - c.Cx, dz = z - c.Cz;
            if (MathF.Abs(dx * c.Fwd.X + dz * c.Fwd.Z) > halfAlongM) return false;
            return MathF.Abs(dx * c.Right.X + dz * c.Right.Z) <= halfAcrossM;
        }

        private float RoadPaintY(float x, float z, float deckY, float absOff, float hw)
        {
            float u = hw > 0.1f ? Math.Clamp(absOff / hw, 0f, 1f) : 0f;
            return Mathf.Max(_ground.Sample(x, z) + 0.195f, deckY - 0.020f * (u * u)) + 0.014f;
        }

        private bool IsSegNearCarparkMouth(float ax, float az, float bx, float bz, float driveCenterU)
        {
            var mid = _carparkOrigin + _carparkAxisU * driveCenterU + _carparkAxisV * _carparkKerbV;
            float sx = bx - ax, sz = bz - az, l2 = sx * sx + sz * sz;
            float t = l2 > 1e-4f ? Math.Clamp(((mid.X - ax) * sx + (mid.Y - az) * sz) / l2, 0f, 1f) : 0f;
            float px = ax + sx * t - mid.X, pz = az + sz * t - mid.Y;
            return px * px + pz * pz <= 144f;
        }

        private bool IsInCarparkDrivewayMouth(float x, float z, float driveCenterU, float padU, float padV)
        {
            if (!_hasCarpark) return false;
            float dx = x - _carparkOrigin.X, dz = z - _carparkOrigin.Y;
            float u = dx * _carparkAxisU.X + dz * _carparkAxisU.Y;
            float v = dx * _carparkAxisV.X + dz * _carparkAxisV.Y;
            return MathF.Abs(u - driveCenterU) <= DrivewayWidthM * 0.5f + padU
                && v >= _carparkWalkInV - 1.5f && v <= _carparkDriveEndV + padV;
        }

        // R36-A3 (03 #6): Replaces dark untextured CarparkDriveway with one seamless world-space road_asphalt.gdshader ramp
        // (exact street asphalt tone/grain/+Y normal, CastShadow=Off, feathered cleanly below ZomberaRoads -> ZERO dark strip!),
        // framed by solid 3D flared concrete curb return wings and dashed light-concrete pedestrian continuity strips!
        private void EmitCarparkDroppedKerbApron(
            float driveU, List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> fogXf, List<Color> fogCol)
        {
            if (!_hasCarpark) return;
            var rightVec = new Vector3(_carparkAxisV.Y, 0f, -_carparkAxisV.X).Normalized(); // det(right, +Y, axisV) = +1
            var fwdFlat = new Vector3(_carparkAxisV.X, 0f, _carparkAxisV.Y).Normalized();
            var kerbMid = _carparkOrigin + _carparkAxisU * driveU + _carparkAxisV * _carparkKerbV;
            float kerbRoadY = SampleNearestRoadDeckY(kerbMid.X, kerbMid.Y);
            float rampV0 = _carparkWalkInV - 0.40f, flareV0 = MathF.Max(StallD + 0.45f, _carparkLenV - 1.65f);
            float dV1 = ClampDrivewayToRoadShoulder(driveU, _carparkDriveEndV);
            BuildSeamlessCarparkDrivewayMesh(driveU, rampV0, flareV0, dV1, kerbRoadY);

            // Solid 3D pale-concrete curb return wings hugging the flared footpath-to-kerb sides seamlessly (zero road boxes!)
            float wStart = _carparkWalkInV - 0.10f, wEnd = _carparkKerbV + 0.24f;
            var wingCol = new Color(0.68f, 0.66f, 0.63f);
            for (var i = 0; i < 5; i++)
            {
                float v0 = Mathf.Lerp(wStart, wEnd, i / 5f), v1 = Mathf.Lerp(wStart, wEnd, (i + 1f) / 5f), vm = (v0 + v1) * 0.5f;
                float ft = Math.Clamp((vm - flareV0) / MathF.Max(0.25f, dV1 - flareV0), 0f, 1f);
                float halfW = DrivewayWidthM * 0.5f + 0.55f * (ft * ft);
                var p0 = _carparkOrigin + _carparkAxisU * driveU + _carparkAxisV * v0;
                var p1 = _carparkOrigin + _carparkAxisU * driveU + _carparkAxisV * v1;
                float y0 = CarparkApronTopY(p0.X, p0.Y, v0, rampV0, dV1, kerbRoadY), y1 = CarparkApronTopY(p1.X, p1.Y, v1, rampV0, dV1, kerbRoadY);
                var fwd3D = new Vector3(p1.X - p0.X, y1 - y0, p1.Y - p0.Y);
                float len3D = MathF.Max(0.1f, fwd3D.Length()); fwd3D /= len3D;
                var upVec = fwd3D.Cross(rightVec).Normalized();
                float mx = (p0.X + p1.X) * 0.5f, mz = (p0.Y + p1.Y) * 0.5f, wTop = (y0 + y1) * 0.5f + 0.022f, botY = _ground.Sample(mx, mz) - 0.16f;
                for (int side = -1; side <= 1; side += 2)
                {
                    float wx = mx + _carparkAxisU.X * (side * (halfW + 0.13f)), wz = mz + _carparkAxisU.Y * (side * (halfW + 0.13f));
                    curbXf.Add(RoadStrip(wx, (wTop + botY) * 0.5f, wz, rightVec, upVec, fwd3D, 0.26f, wTop - botY, len3D + 0.04f)); curbCol.Add(wingCol);
                }
            }

            // Two subtle dashed light-concrete pedestrian-route continuity strips along exact sidewalk edges
            var pedCol = new Color(0.68f, 0.67f, 0.64f);
            float[] borderVs = { _carparkWalkInV + 0.16f, _carparkWalkInV + 1.44f };
            for (var b = 0; b < borderVs.Length; b++)
            for (var d = 0; d < 6; d++)
            {
                var dp = _carparkOrigin + _carparkAxisU * (driveU - 2.80f + d * 1.12f) + _carparkAxisV * borderVs[b];
                float dy = CarparkApronTopY(dp.X, dp.Y, borderVs[b], rampV0, dV1, kerbRoadY) + 0.012f;
                fogXf.Add(RoadStrip(dp.X, dy, dp.Y, rightVec, Vector3.Up, fwdFlat, 0.70f, 0.014f, 0.14f)); fogCol.Add(pedCol);
            }
        }

        private void BuildSeamlessCarparkDrivewayMesh(float driveU, float rampV0, float flareV0, float dV1, float kerbRoadY)
        {
            var driveNode = _root?.GetNodeOrNull<MeshInstance3D>("CarparkDriveway");
            if (driveNode == null || dV1 <= rampV0 + 0.4f) return;
            const int segU = 6, segV = 10;
            float dU0 = driveU - DrivewayWidthM * 0.5f, dU1 = driveU + DrivewayWidthM * 0.5f;
            var grid = new Vector3[segU + 1, segV + 1];
            for (var iv = 0; iv <= segV; iv++)
            {
                float v = Mathf.Lerp(rampV0, dV1, iv / (float)segV);
                float ft = Math.Clamp((v - flareV0) / MathF.Max(0.25f, dV1 - flareV0), 0f, 1f); ft *= ft;
                for (var iu = 0; iu <= segU; iu++)
                {
                    var p = _carparkOrigin + _carparkAxisU * Mathf.Lerp(dU0 - 0.55f * ft, dU1 + 0.55f * ft, iu / (float)segU) + _carparkAxisV * v;
                    grid[iu, iv] = new Vector3(p.X, CarparkApronTopY(p.X, p.Y, v, rampV0, dV1, kerbRoadY), p.Y);
                }
            }
            var st = new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles);
            var roadCol = new Color(0.255f, 0.260f, 0.274f);
            for (var iu = 0; iu < segU; iu++)
            for (var iv = 0; iv < segV; iv++)
            {
                EmitAsphaltTri(st, grid[iu, iv], grid[iu + 1, iv], grid[iu + 1, iv + 1], roadCol);
                EmitAsphaltTri(st, grid[iu, iv], grid[iu + 1, iv + 1], grid[iu, iv + 1], roadCol);
            }
            var mesh = st.Commit();
            var shader = GD.Load<Shader>("res://shaders/road_asphalt.gdshader");
            mesh.SurfaceSetMaterial(0, shader != null ? (Material)new ShaderMaterial { Shader = shader } : new StandardMaterial3D { AlbedoColor = roadCol, Roughness = 0.88f });
            driveNode.Mesh = mesh;
            driveNode.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        private static void EmitAsphaltTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            if ((b - a).Cross(c - a).Y > 0f) (b, c) = (c, b);
            st.SetColor(col); st.SetNormal(Vector3.Up); st.AddVertex(a);
            st.SetColor(col); st.SetNormal(Vector3.Up); st.AddVertex(b);
            st.SetColor(col); st.SetNormal(Vector3.Up); st.AddVertex(c);
        }

        private float CarparkApronTopY(float x, float z, float v, float vStart, float vEnd, float kerbRoadY)
        {
            float g = _ground.Sample(x, z), crown = Mathf.Max(g + SidewalkOverpassLiftM + 0.004f, kerbRoadY + 0.174f);
            if (v < _carparkWalkInV) { float t = Math.Clamp((v - vStart) / MathF.Max(0.2f, _carparkWalkInV - vStart), 0f, 1f); return Mathf.Lerp(g + ApronLiftM + 0.008f, crown, t * t * (3f - 2f * t)); }
            if (v <= _carparkKerbV) return crown;
            float tr = Math.Clamp((v - _carparkKerbV) / MathF.Max(0.25f, vEnd - _carparkKerbV), 0f, 1f);
            return Mathf.Lerp(crown, Mathf.Min(g + RoadShoulderLiftM - 0.018f, kerbRoadY - 0.015f), tr);
        }

        private void EmitCurbsideBayMarkings(
            float cx, float cz, float deckY, float rx, float rz, int side, float hw, float bayW,
            bool isLoadingZone, bool isBoulevard, int k, bool emitTick,
            Vector3 rightVec, Vector3 upVec, Vector3 fwdVec, float len3D, Color colFog, Color colLoad,
            List<Transform3D> fogXf, List<Color> fogCol)
        {
            float bayOff = hw - bayW, px = cx + rx * (side * bayOff), pz = cz + rz * (side * bayOff);
            float py = RoadPaintY(px, pz, deckY, bayOff, hw);
            var bayCol = isLoadingZone ? colLoad : colFog;
            fogXf.Add(RoadStrip(px, py, pz, rightVec, upVec, fwdVec, isLoadingZone ? 0.15f : 0.12f, 0.016f, len3D + 0.06f)); fogCol.Add(bayCol);
            if (emitTick)
            {
                float tickLen = isLoadingZone ? 1.18f : isBoulevard ? 0.96f : 0.76f, tickOff = bayOff + tickLen * 0.5f;
                float tx2 = cx + rx * (side * tickOff), tz2 = cz + rz * (side * tickOff), ty2 = RoadPaintY(tx2, tz2, deckY, tickOff, hw);
                fogXf.Add(RoadStrip(tx2, ty2, tz2, rightVec, upVec, fwdVec, tickLen, 0.016f, isLoadingZone ? 0.15f : 0.12f)); fogCol.Add(bayCol);
            }
            if (isLoadingZone && (k & 1) == 0)
            {
                float hx = cx + rx * (side * (bayOff + 1.48f)), hz = cz + rz * (side * (bayOff + 1.48f)), hy = RoadPaintY(hx, hz, deckY, bayOff + 1.48f, hw);
                fogXf.Add(RoadStrip(hx, hy, hz, rightVec, upVec, fwdVec, 1.55f, 0.015f, 0.14f)); fogCol.Add(colLoad);
            }
        }

        private ResidentialPodiumGrader.NearRoad? FindNearestPavedRoad(float x, float z, float radiusM)
        {
            var roads = _scene?.QueryPolylinesNear(x, z, radiusM);
            if (roads == null || roads.Count == 0) return null;
            ResidentialPodiumGrader.NearRoad? best = null;
            float bestD2 = radiusM * radiusM;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road == null || road.isDirtTrack || road.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                var pts = road.pointsXZ;
                float hw = road.widthMeters > 0f ? road.widthMeters * 0.5f : 3.5f;
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    float sx = pts[i + 1].x - pts[i].x, sz = pts[i + 1].y - pts[i].y, l2 = sx * sx + sz * sz;
                    float t = l2 > 1e-4f ? Math.Clamp(((x - pts[i].x) * sx + (z - pts[i].y) * sz) / l2, 0f, 1f) : 0f;
                    float rx = pts[i].x + sx * t, rz = pts[i].y + sz * t, d2 = (x - rx) * (x - rx) + (z - rz) * (z - rz);
                    if (d2 >= bestD2) continue;
                    bestD2 = d2; best = new ResidentialPodiumGrader.NearRoad(rx, rz, MathF.Sqrt(d2), hw);
                }
            }
            return best;
        }

        private void SnapOrphanSwitchbackPoles(List<RawItem> poles, int[] alias, int[] ends)
        {
            var adj = new Dictionary<int, List<int>>();
            for (var w = 0; w + 1 < ends.Length; w += 2)
            {
                if (ends[w] < 0 || ends[w + 1] < 0) continue;
                int ka = alias[ends[w]], kb = alias[ends[w + 1]];
                if (ka == kb) continue;
                if (!adj.TryGetValue(ka, out var la)) adj[ka] = la = new List<int>(3);
                if (!la.Contains(kb)) la.Add(kb);
                if (!adj.TryGetValue(kb, out var lb)) adj[kb] = lb = new List<int>(3);
                if (!lb.Contains(ka)) lb.Add(ka);
            }
            int snapped = 0;
            for (var pass = 0; pass < 4; pass++)
            {
                int passHits = 0;
                foreach (var kv in adj) if (TrySnapOrphanPole(poles, kv.Key, kv.Value)) passHits++;
                snapped += passHits;
                if (passHits == 0) break;
            }
            if (snapped > 0) GD.Print($"[POWER_SNAP] snappedOrphanPoles={snapped}");
        }

        private bool TrySnapOrphanPole(List<RawItem> poles, int k, List<int> nbrs)
        {
            if (nbrs.Count < 2) return false;
            var p = poles[k];
            var near = FindNearestPavedRoad(p.X, p.Z, 95f);
            if (near == null) return false;
            var road = near.Value;
            float edgeDist = road.Dist - road.HalfWidth;
            if (edgeDist <= 4.5f) return false;
            int roadNbrs = 0;
            for (var i = 0; i < nbrs.Count; i++)
            {
                var n = poles[nbrs[i]];
                var nn = FindNearestPavedRoad(n.X, n.Z, 30f);
                if (nn != null && nn.Value.Dist - nn.Value.HalfWidth <= 10.0f) roadNbrs++;
            }
            EvalPoleGeometry(poles, p, road.Dist, nbrs, out bool acuteCorner, out bool sharpHairpin, out bool protrudesChord, out bool midNearRoad, out var chordAnchor, out var chordMidPt);
            if (!((roadNbrs >= 2 && edgeDist > 5.5f) || (roadNbrs >= 1 && (acuteCorner || protrudesChord)) || ((midNearRoad || sharpHairpin) && protrudesChord))) return false;
            var targetRoad = (sharpHairpin && chordAnchor.HasValue) ? chordAnchor.Value : road;
            float refX = (sharpHairpin && chordAnchor.HasValue) ? chordMidPt.X : p.X, refZ = (sharpHairpin && chordAnchor.HasValue) ? chordMidPt.Y : p.Z;
            float dx = refX - targetRoad.X, dz = refZ - targetRoad.Z, inv = 1f / MathF.Max(0.01f, MathF.Sqrt(dx * dx + dz * dz)), target = targetRoad.HalfWidth + 1.85f;
            p.X = targetRoad.X + dx * inv * target; p.Z = targetRoad.Z + dz * inv * target;
            poles[k] = p;
            return true;
        }

        private void EvalPoleGeometry(
            List<RawItem> poles, RawItem p, float poleRoadDist, List<int> nbrs,
            out bool acuteCorner, out bool sharpHairpin, out bool protrudesChord, out bool midNearRoad,
            out ResidentialPodiumGrader.NearRoad? bestMidRoad, out Vector2 bestMidPt)
        {
            acuteCorner = sharpHairpin = protrudesChord = midNearRoad = false;
            bestMidRoad = null; bestMidPt = Vector2.Zero;
            float bestMidDist = float.MaxValue;
            for (var i = 0; i < nbrs.Count; i++)
            for (var j = i + 1; j < nbrs.Count; j++)
            {
                var na = poles[nbrs[i]];
                var nb = poles[nbrs[j]];
                var a = new Vector2(na.X - p.X, na.Z - p.Z);
                var b = new Vector2(nb.X - p.X, nb.Z - p.Z);
                if (a.LengthSquared() >= 1f && b.LengthSquared() >= 1f)
                {
                    float dot = a.Normalized().Dot(b.Normalized());
                    if (dot > -0.15f) acuteCorner = true;
                    if (dot > 0.30f) sharpHairpin = true;
                }
                float mx = (na.X + nb.X) * 0.5f, mz = (na.Z + nb.Z) * 0.5f;
                var midRoad = FindNearestPavedRoad(mx, mz, 95f);
                if (midRoad == null) continue;
                if (midRoad.Value.Dist < bestMidDist) { bestMidDist = midRoad.Value.Dist; bestMidRoad = midRoad; bestMidPt = new Vector2(mx, mz); }
                if (midRoad.Value.Dist < poleRoadDist - 3.5f) protrudesChord = true;
                if (midRoad.Value.Dist - midRoad.Value.HalfWidth <= 10.0f) midNearRoad = true;
            }
        }

        private void EmitStorefrontBoulevardCrossing(
            in BoulevardCrossing c, List<Transform3D> fogXf, List<Color> fogCol,
            List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            var colWhite = new Color(0.92f, 0.92f, 0.89f);
            float[] stripeOffs = { 1.85f, 2.85f, 3.85f, 4.85f, 5.85f };
            for (int side = -1; side <= 1; side += 2)
            {
                for (var i = 0; i < stripeOffs.Length; i++)
                {
                    float off = stripeOffs[i];
                    if (off > c.Hw - 3.35f) continue;
                    float sx = c.Cx + c.Right.X * (side * off), sz = c.Cz + c.Right.Z * (side * off);
                    fogXf.Add(RoadStrip(sx, RoadPaintY(sx, sz, c.DeckY, off, c.Hw), sz, c.Right, c.Up, c.Fwd, 0.50f, 0.014f, 3.20f)); fogCol.Add(colWhite);
                }
                float stopLat = (1.15f + (c.Hw - 3.20f)) * 0.5f, stopW = MathF.Max(2.4f, (c.Hw - 3.25f) - 1.15f);
                float bx = c.Cx + c.Fwd.X * (side * -4.55f) + c.Right.X * (side * stopLat), bz = c.Cz + c.Fwd.Z * (side * -4.55f) + c.Right.Z * (side * stopLat);
                fogXf.Add(RoadStrip(bx, RoadPaintY(bx, bz, c.DeckY, stopLat, c.Hw), bz, c.Right, c.Up, c.Fwd, stopW, 0.016f, 0.36f)); fogCol.Add(colWhite);
                EmitCurbBulbOut(in c, side, curbXf, curbCol, grateXf, grateCol);
            }
            EmitPedestrianRefugeIsland(in c, curbXf, curbCol, grateXf, grateCol);
            GD.Print($"[CROSSING] boulevardMidBlock=({c.Cx:F1},{c.Cz:F1}) hw={c.Hw:F1}");
        }

        private void EmitCurbBulbOut(
            in BoulevardCrossing c, int side, List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            var conc = new Color(0.50f, 0.49f, 0.46f); var rim = new Color(0.58f, 0.57f, 0.54f); var tactile = new Color(0.76f, 0.58f, 0.20f);
            float bx = c.Cx + c.Right.X * (side * (c.Hw - 1.325f)), bz = c.Cz + c.Right.Z * (side * (c.Hw - 1.325f));
            float bg = _ground.Sample(bx, bz), top = Mathf.Max(bg + 0.38f, c.DeckY + 0.165f), bot = bg - 0.18f;
            curbXf.Add(RoadStrip(bx, (top + bot) * 0.5f, bz, c.Right, c.Up, c.Fwd, 3.35f, top - bot, 6.20f)); curbCol.Add(conc);
            for (int end = -1; end <= 1; end += 2)
            {
                float wx = c.Cx + c.Fwd.X * (end * 3.70f) + c.Right.X * (side * (c.Hw - 0.72f)), wz = c.Cz + c.Fwd.Z * (end * 3.70f) + c.Right.Z * (side * (c.Hw - 0.72f));
                curbXf.Add(RoadStrip(wx, (top + bot) * 0.5f, wz, c.Right, c.Up, c.Fwd, 2.15f, top - bot, 1.30f)); curbCol.Add(conc);
                float px = c.Cx + c.Fwd.X * (end * 2.15f) + c.Right.X * (side * (c.Hw - 2.48f)), pz = c.Cz + c.Fwd.Z * (end * 2.15f) + c.Right.Z * (side * (c.Hw - 2.48f));
                EmitPedestrianBollard(px, top, pz, c.Right, c.Up, c.Fwd, yellowRefuge: false, grateXf, grateCol);
            }
            float rx = c.Cx + c.Right.X * (side * (c.Hw - 2.90f)), rz = c.Cz + c.Right.Z * (side * (c.Hw - 2.90f));
            curbXf.Add(RoadStrip(rx, (top + 0.015f + bot) * 0.5f, rz, c.Right, c.Up, c.Fwd, 0.22f, (top + 0.015f) - bot, 6.24f)); curbCol.Add(rim);
            float tx = c.Cx + c.Right.X * (side * (c.Hw - 2.52f)), tz = c.Cz + c.Right.Z * (side * (c.Hw - 2.52f));
            curbXf.Add(RoadStrip(tx, top + 0.008f, tz, c.Right, c.Up, c.Fwd, 0.52f, 0.016f, 3.20f)); curbCol.Add(tactile);
        }

        // R35-A3 (08 #13): Sculpted 0.34m chamfered two-tier stone refuge island (0.28m stone plinth 0.42 stepping inward to
        // 0.20m lighter granite bevel cap 0.76) wrapping a 0.30m pale warm-granite paved deck (0.56) with paver seams,
        // smooth 6-segment tangent semicircular bullnose, grounded AO shadow base, tactile ramp, and square stone bollard collar!
        private void EmitPedestrianRefugeIsland(
            in BoulevardCrossing c,
            List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            var plinthCol = new Color(0.42f, 0.41f, 0.39f);
            var capCol = new Color(0.76f, 0.75f, 0.71f);
            var graniteDeck = new Color(0.56f, 0.55f, 0.52f);
            var seamCol = new Color(0.42f, 0.41f, 0.39f);
            var rampStone = new Color(0.50f, 0.49f, 0.46f);
            var cheekCol = new Color(0.72f, 0.71f, 0.67f);
            var collarCol = new Color(0.74f, 0.73f, 0.70f);
            var tactileCol = new Color(0.76f, 0.64f, 0.22f);
            var aoSkirt = new Color(0.03f, 0.03f, 0.04f);
            float cg = _ground.Sample(c.Cx, c.Cz);
            float baseY = Mathf.Max(cg + 0.20f, c.DeckY), bot = baseY - 0.06f;
            float deckTop = baseY + 0.30f, deckH = deckTop - bot;

            for (int end = -1; end <= 1; end += 2)
            {
                float r1x = c.Cx + c.Fwd.X * (end * 1.80f), r1z = c.Cz + c.Fwd.Z * (end * 1.80f);
                curbXf.Add(RoadStrip(r1x, baseY + 0.025f, r1z, c.Right, c.Up, c.Fwd, 1.44f, 0.05f, 0.36f)); curbCol.Add(rampStone);
                float r2x = c.Cx + c.Fwd.X * (end * 2.14f), r2z = c.Cz + c.Fwd.Z * (end * 2.14f), r2Top = baseY + 0.16f;
                curbXf.Add(RoadStrip(r2x, (r2Top + bot) * 0.5f, r2z, c.Right, c.Up, c.Fwd, 1.48f, r2Top - bot, 0.38f)); curbCol.Add(rampStone);

                float mx = c.Cx + c.Fwd.X * (end * 2.98f), mz = c.Cz + c.Fwd.Z * (end * 2.98f);
                curbXf.Add(RoadStrip(mx, (deckTop + bot) * 0.5f, mz, c.Right, c.Up, c.Fwd, 1.44f, deckH, 1.38f)); curbCol.Add(graniteDeck);
                // Crisp brushed-stone paver joints + tactile pedestrian threshold strip on the pale-granite deck
                curbXf.Add(RoadStrip(mx, deckTop + 0.004f, mz, c.Right, c.Up, c.Fwd, 0.055f, 0.012f, 1.32f)); curbCol.Add(seamCol);
                float tx = c.Cx + c.Fwd.X * (end * 2.42f), tz = c.Cz + c.Fwd.Z * (end * 2.42f);
                curbXf.Add(RoadStrip(tx, deckTop + 0.005f, tz, c.Right, c.Up, c.Fwd, 1.32f, 0.014f, 0.24f)); curbCol.Add(tactileCol);
                float s1x = c.Cx + c.Fwd.X * (end * 2.74f), s1z = c.Cz + c.Fwd.Z * (end * 2.74f);
                curbXf.Add(RoadStrip(s1x, deckTop + 0.004f, s1z, c.Right, c.Up, c.Fwd, 1.36f, 0.012f, 0.055f)); curbCol.Add(seamCol);
                float s2x = c.Cx + c.Fwd.X * (end * 3.28f), s2z = c.Cz + c.Fwd.Z * (end * 3.28f);
                curbXf.Add(RoadStrip(s2x, deckTop + 0.004f, s2z, c.Right, c.Up, c.Fwd, 1.36f, 0.012f, 0.055f)); curbCol.Add(seamCol);

                for (int side = -1; side <= 1; side += 2)
                {
                    float sx = mx + c.Right.X * (side * 0.80f), sz = mz + c.Right.Z * (side * 0.80f);
                    AddBeveledCurb(sx, sz, baseY, bot, 0.24f, 1.42f, c.Right, c.Up, c.Fwd, plinthCol, capCol, curbXf, curbCol);
                    float ax = mx + c.Right.X * (side * 1.02f), az = mz + c.Right.Z * (side * 1.02f);
                    curbXf.Add(RoadStrip(ax, baseY + 0.008f, az, c.Right, c.Up, c.Fwd, 0.26f, 0.016f, 1.66f)); curbCol.Add(aoSkirt);
                    float cx2 = r2x + c.Right.X * (side * 0.80f), cz2 = r2z + c.Right.Z * (side * 0.80f), ckTop = baseY + 0.21f;
                    curbXf.Add(RoadStrip(cx2, (ckTop + bot) * 0.5f, cz2, c.Right, c.Up, c.Fwd, 0.22f, ckTop - bot, 0.40f)); curbCol.Add(cheekCol);
                }

                EmitRoundedRefugeNose(in c, end, baseY, deckTop, bot, deckH, plinthCol, capCol, graniteDeck, aoSkirt, curbXf, curbCol);
                float bx = c.Cx + c.Fwd.X * (end * 3.84f), bz = c.Cz + c.Fwd.Z * (end * 3.84f);
                curbXf.Add(RoadStrip(bx, deckTop + 0.04f, bz, c.Right, c.Up, c.Fwd, 0.34f, 0.08f, 0.34f)); curbCol.Add(collarCol);
                EmitPedestrianBollard(bx, deckTop + 0.08f, bz, c.Right, c.Up, c.Fwd, yellowRefuge: true, grateXf, grateCol);
            }
        }

        private static void AddBeveledCurb(
            float x, float z, float baseY, float bot, float w, float len, Vector3 r, Vector3 u, Vector3 f,
            Color plinthCol, Color capCol, List<Transform3D> xf, List<Color> col)
        {
            float midY = baseY + 0.19f, topY = baseY + 0.34f;
            xf.Add(RoadStrip(x, (midY + bot) * 0.5f, z, r, u, f, w + 0.04f, midY - bot, len)); col.Add(plinthCol);
            xf.Add(RoadStrip(x, (topY + midY) * 0.5f, z, r, u, f, w - 0.04f, topY - midY, len + 0.01f)); col.Add(capCol);
        }

        private static void EmitRoundedRefugeNose(
            in BoulevardCrossing c, int end, float baseY, float deckTop, float bot, float deckH,
            Color plinthCol, Color capCol, Color graniteDeck, Color aoSkirt,
            List<Transform3D> curbXf, List<Color> curbCol)
        {
            var endR = c.Right * end; var endF = c.Fwd * end; // det(endR, c.Up, endF) = +1
            float ncx = c.Cx + endF.X * 3.66f, ncz = c.Cz + endF.Z * 3.66f;
            float[] chordOff = { 0.14f, 0.40f, 0.62f }, chordW = { 1.36f, 1.04f, 0.48f }, chordL = { 0.30f, 0.26f, 0.22f };
            for (var s = 0; s < chordOff.Length; s++)
            {
                float dx = ncx + endF.X * chordOff[s], dz = ncz + endF.Z * chordOff[s];
                curbXf.Add(RoadStrip(dx, (deckTop + bot) * 0.5f, dz, endR, c.Up, endF, chordW[s], deckH, chordL[s])); curbCol.Add(graniteDeck);
            }
            const int arcSegs = 6;
            for (var s = 0; s < arcSegs; s++)
            {
                float a = (s + 0.5f) * (MathF.PI / arcSegs), ca = MathF.Cos(a), sa = MathF.Sin(a);
                var rad = endR * ca + endF * sa; var tan = -endR * sa + endF * ca;
                float px = ncx + rad.X * 0.80f, pz = ncz + rad.Z * 0.80f;
                AddBeveledCurb(px, pz, baseY, bot, 0.24f, 0.48f, rad, c.Up, tan, plinthCol, capCol, curbXf, curbCol);
                float ax = ncx + rad.X * 1.00f, az = ncz + rad.Z * 1.00f;
                curbXf.Add(RoadStrip(ax, baseY + 0.008f, az, rad, c.Up, tan, 0.28f, 0.016f, 0.56f)); curbCol.Add(aoSkirt);
            }
        }

        private static void EmitPedestrianBollard(
            float x, float baseY, float z, Vector3 right, Vector3 up, Vector3 fwd, bool yellowRefuge,
            List<Transform3D> xf, List<Color> col)
        {
            var dark = new Color(0.16f, 0.17f, 0.19f);
            if (!yellowRefuge)
            {
                xf.Add(RoadStrip(x, baseY + 0.46f, z, right, up, fwd, 0.14f, 0.92f, 0.14f)); col.Add(dark);
                xf.Add(RoadStrip(x, baseY + 0.76f, z, right, up, fwd, 0.15f, 0.12f, 0.15f)); col.Add(new Color(0.92f, 0.92f, 0.90f));
                return;
            }
            var yel = new Color(0.92f, 0.72f, 0.14f);
            xf.Add(RoadStrip(x, baseY + 0.52f, z, right, up, fwd, 0.18f, 1.04f, 0.18f)); col.Add(dark);
            xf.Add(RoadStrip(x, baseY + 0.34f, z, right, up, fwd, 0.195f, 0.18f, 0.195f)); col.Add(yel);
            xf.Add(RoadStrip(x, baseY + 0.68f, z, right, up, fwd, 0.195f, 0.18f, 0.195f)); col.Add(yel);
            xf.Add(RoadStrip(x, baseY + 0.96f, z, right, up, fwd, 0.22f, 0.18f, 0.10f)); col.Add(new Color(0.14f, 0.42f, 0.78f));
        }

        private bool TryLocateBoulevardCrossing(Vector2 townAnchor, out BoulevardCrossing crossing)
        {
            crossing = default;
            var near = _scene?.QueryPolylinesNear(townAnchor.X, townAnchor.Y, 120f);
            if (near == null) return false;
            Zombera.World.Roads.RoadPolyline bestRoad = null;
            float bestD2 = float.MaxValue, bestArc = 0f, hw = 0f;
            for (var r = 0; r < near.Count; r++)
            {
                var road = near[r];
                if (road == null || road.isDirtTrack || road.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                float rhw = road.widthMeters * 0.5f;
                if (rhw < 9.0f) continue;
                float cum = 0f;
                for (var s = 0; s + 1 < road.pointsXZ.Count; s++)
                {
                    var a = road.pointsXZ[s]; var b = road.pointsXZ[s + 1];
                    float sx = b.x - a.x, sz = b.y - a.y, l2 = sx * sx + sz * sz, segLen = MathF.Sqrt(l2);
                    float t = l2 > 1e-4f ? Math.Clamp(((townAnchor.X - a.x) * sx + (townAnchor.Y - a.y) * sz) / l2, 0f, 1f) : 0f;
                    float px = a.x + sx * t, pz = a.y + sz * t, d2 = (townAnchor.X - px) * (townAnchor.X - px) + (townAnchor.Y - pz) * (townAnchor.Y - pz);
                    if (d2 < bestD2) { bestD2 = d2; bestRoad = road; bestArc = cum + t * segLen; hw = rhw; }
                    cum += segLen;
                }
            }
            if (bestRoad == null || !SamplePolylineAtArc(bestRoad, bestArc, out _, out _, out _, out var baseFwd)) return false;
            float dirSign = (baseFwd.X * -0.530f + baseFwd.Z * -0.848f) >= 0f ? 1f : -1f;
            float[] offsets = { 19.5f, 21.5f, 17.5f };
            for (var i = 0; i < offsets.Length; i++)
            {
                if (!SamplePolylineAtArc(bestRoad, bestArc + dirSign * offsets[i], out float cx, out float cz, out float deckY, out var fwdVec)) continue;
                if (IsInsideIntersectingRoad(bestRoad, cx, cz)) continue;
                if (dirSign < 0f) fwdVec = -fwdVec;
                var rightVec = new Vector3(fwdVec.Z, 0f, -fwdVec.X).Normalized();
                crossing = new BoulevardCrossing(cx, cz, deckY, hw, rightVec, fwdVec.Cross(rightVec).Normalized(), fwdVec);
                return true;
            }
            return false;
        }

        private bool SamplePolylineAtArc(
            Zombera.World.Roads.RoadPolyline road, float targetArc,
            out float x, out float z, out float deckY, out Vector3 fwd3D)
        {
            x = z = deckY = 0f; fwd3D = Vector3.Forward;
            var pts = road.pointsXZ;
            bool hasProf = road.profileY != null && road.profileY.Count == pts.Count;
            float cum = 0f;
            for (var s = 0; s + 1 < pts.Count; s++)
            {
                var a = pts[s]; var b = pts[s + 1];
                float sx = b.x - a.x, sz = b.y - a.y, segLen = MathF.Sqrt(sx * sx + sz * sz);
                if (segLen < 0.1f) continue;
                if (targetArc <= cum + segLen || s + 2 == pts.Count)
                {
                    float t = Math.Clamp((targetArc - cum) / segLen, 0f, 1f);
                    x = a.x + sx * t; z = a.y + sz * t;
                    float g0 = _ground.Sample(a.x, a.y), g1 = _ground.Sample(b.x, b.y);
                    float y0 = hasProf ? Mathf.Max(g0, road.profileY[s]) : g0, y1 = hasProf ? Mathf.Max(g1, road.profileY[s + 1]) : g1;
                    float pY = hasProf ? Mathf.Lerp(road.profileY[s], road.profileY[s + 1], t) : _ground.Sample(x, z);
                    deckY = Mathf.Max(_ground.Sample(x, z), pY) + 0.215f;
                    fwd3D = new Vector3(sx, y1 - y0, sz).Normalized();
                    return true;
                }
                cum += segLen;
            }
            return false;
        }
    }
}
