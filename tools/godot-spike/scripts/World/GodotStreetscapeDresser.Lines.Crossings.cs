// GodotStreetscapeDresser.Lines.Crossings.cs — R29-A2 surgical urban civil details & orphan pole rescue:
// 1) Bulletproof 4-pass 95m switchback power-pole snapper (kills 01 #1 ghost V-spike outside rounded hairpins),
// 2) Crown-conforming tightly flush road-paint height helper (kills 05 #10 floating paint across zombie shins),
// 3) Mid-block storefront boulevard zebra crosswalk + dual 3.0m curb bulb-outs + 1.8m x 7.0m raised concrete
//    central pedestrian refuge island with dark-steel & reflective yellow/black bollards (kills 02 #5!).
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        // Tightly flush road-paint Y following ZomberaRoads' parabolic 0.035m crown drop so outer markings never float on actor shins.
        private float RoadPaintY(float x, float z, float deckY, float absOff, float hw)
        {
            float u = hw > 0.1f ? Math.Clamp(absOff / hw, 0f, 1f) : 0f;
            float surfaceY = deckY - 0.035f * (u * u);
            return Mathf.Max(_ground.Sample(x, z) + 0.185f, surfaceY) + 0.008f;
        }

        // Wide-radius (95m) paved road query — catches switchback poles cut back up to 56m by RoadHairpinFilletPass!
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
                    float sx = pts[i + 1].x - pts[i].x, sz = pts[i + 1].y - pts[i].y;
                    float l2 = sx * sx + sz * sz;
                    float t = l2 > 1e-4f ? Math.Clamp(((x - pts[i].x) * sx + (z - pts[i].y) * sz) / l2, 0f, 1f) : 0f;
                    float rx = pts[i].x + sx * t, rz = pts[i].y + sz * t;
                    float d2 = (x - rx) * (x - rx) + (z - rz) * (z - rz);
                    if (d2 >= bestD2) continue;
                    bestD2 = d2;
                    best = new ResidentialPodiumGrader.NearRoad(rx, rz, MathF.Sqrt(d2), hw);
                }
            }
            return best;
        }

        // R29-A2 (01 #1): 4-pass 95m switchback orphan pole snapper — pulls any off-road V-tip or chord-protruding pole
        // left behind after RoadHairpinFilletPass back onto the new rounded road outer verge (hw + 1.85m).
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
                foreach (var kv in adj)
                    if (TrySnapOrphanPole(poles, kv.Key, kv.Value)) passHits++;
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
            EvalPoleGeometry(poles, p, road.Dist, nbrs, out bool acuteCorner, out bool protrudesChord, out bool midNearRoad);
            bool isOrphan = (roadNbrs >= 2 && edgeDist > 5.5f)
                || (roadNbrs >= 1 && (acuteCorner || protrudesChord))
                || (midNearRoad && protrudesChord);
            if (!isOrphan) return false;

            float inv = 1f / MathF.Max(0.01f, road.Dist);
            float target = road.HalfWidth + 1.85f;
            p.X = road.X + (p.X - road.X) * inv * target;
            p.Z = road.Z + (p.Z - road.Z) * inv * target;
            poles[k] = p;
            return true;
        }

        private void EvalPoleGeometry(
            List<RawItem> poles, RawItem p, float poleRoadDist, List<int> nbrs,
            out bool acuteCorner, out bool protrudesChord, out bool midNearRoad)
        {
            acuteCorner = protrudesChord = midNearRoad = false;
            for (var i = 0; i < nbrs.Count; i++)
            for (var j = i + 1; j < nbrs.Count; j++)
            {
                var na = poles[nbrs[i]];
                var nb = poles[nbrs[j]];
                var a = new Vector2(na.X - p.X, na.Z - p.Z);
                var b = new Vector2(nb.X - p.X, nb.Z - p.Z);
                if (a.LengthSquared() >= 1f && b.LengthSquared() >= 1f && a.Normalized().Dot(b.Normalized()) > -0.15f)
                    acuteCorner = true;
                var midRoad = FindNearestPavedRoad((na.X + nb.X) * 0.5f, (na.Z + nb.Z) * 0.5f, 95f);
                if (midRoad == null) continue;
                if (midRoad.Value.Dist < poleRoadDist - 3.5f) protrudesChord = true;
                if (midRoad.Value.Dist - midRoad.Value.HalfWidth <= 10.0f) midNearRoad = true;
            }
        }

        // R29-A2 (02 #5): Mid-block storefront zebra crosswalk + dual 3.0m curb bulb-outs + raised 1.8m x 7.0m pedestrian refuge island.
        private void EmitStorefrontBoulevardCrossing(
            Vector2 townAnchor,
            List<Transform3D> fogXf, List<Color> fogCol,
            List<Transform3D> curbXf, List<Color> curbCol,
            List<Transform3D> grateXf, List<Color> grateCol)
        {
            if (!TryLocateBoulevardCrossing(townAnchor, out _, out float cx, out float cz, out float deckY, out float hw, out Vector3 rightVec, out Vector3 upVec, out Vector3 fwdVec))
                return;

            var colWhite = new Color(0.92f, 0.92f, 0.89f);
            // 10 crisp zebra stripes (5 per direction, 0.50m x 3.20m) spanning between central refuge (0.9m) & 3.0m bulb-outs (hw-3.0m)
            float[] stripeOffs = { 1.85f, 2.85f, 3.85f, 4.85f, 5.85f };
            for (int side = -1; side <= 1; side += 2)
            {
                for (var i = 0; i < stripeOffs.Length; i++)
                {
                    float off = stripeOffs[i];
                    if (off > hw - 3.35f) continue;
                    float sx = cx + rightVec.X * (side * off), sz = cz + rightVec.Z * (side * off);
                    float sy = RoadPaintY(sx, sz, deckY, off, hw);
                    fogXf.Add(RoadStrip(sx, sy, sz, rightVec, upVec, fwdVec, 0.50f, 0.012f, 3.20f));
                    fogCol.Add(colWhite);
                }
                // Crisp approach stop bar 4.4m before crosswalk on each approaching carriageway
                float stopAlong = side * -4.40f;
                float stopLat = (1.15f + (hw - 3.20f)) * 0.5f;
                float stopW = MathF.Max(2.4f, (hw - 3.25f) - 1.15f);
                float bx = cx + fwdVec.X * stopAlong + rightVec.X * (side * stopLat);
                float bz = cz + fwdVec.Z * stopAlong + rightVec.Z * (side * stopLat);
                float by = RoadPaintY(bx, bz, deckY, stopLat, hw);
                fogXf.Add(RoadStrip(bx, by, bz, rightVec, upVec, fwdVec, stopW, 0.012f, 0.36f));
                fogCol.Add(colWhite);

                EmitCurbBulbOut(cx, cz, deckY, hw, side, rightVec, upVec, fwdVec, curbXf, curbCol, grateXf, grateCol);
            }

            EmitPedestrianRefugeIsland(cx, cz, deckY, rightVec, upVec, fwdVec, curbXf, curbCol, grateXf, grateCol);
            GD.Print($"[CROSSING] boulevardMidBlock=({cx:F1},{cz:F1}) hw={hw:F1}");
        }

        private void EmitCurbBulbOut(
            float cx, float cz, float deckY, float hw, int side,
            Vector3 rightVec, Vector3 upVec, Vector3 fwdVec,
            List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            var conc = new Color(0.50f, 0.49f, 0.46f);
            var rim = new Color(0.56f, 0.55f, 0.52f);
            var tactile = new Color(0.76f, 0.58f, 0.20f);
            float centerOff = hw - 1.325f; // spans [hw - 3.00m .. hw + 0.35m] cleanly into the 3.3m parking bay
            float bx = cx + rightVec.X * (side * centerOff), bz = cz + rightVec.Z * (side * centerOff);
            float bg = _ground.Sample(bx, bz);
            float top = Mathf.Max(bg + 0.38f, deckY + 0.165f), bot = bg - 0.18f;

            curbXf.Add(RoadStrip(bx, (top + bot) * 0.5f, bz, rightVec, upVec, fwdVec, 3.35f, top - bot, 6.20f));
            curbCol.Add(conc);
            for (int end = -1; end <= 1; end += 2)
            {
                float wx = cx + fwdVec.X * (end * 3.70f) + rightVec.X * (side * (hw - 0.72f));
                float wz = cz + fwdVec.Z * (end * 3.70f) + rightVec.Z * (side * (hw - 0.72f));
                curbXf.Add(RoadStrip(wx, (top + bot) * 0.5f, wz, rightVec, upVec, fwdVec, 2.15f, top - bot, 1.30f));
                curbCol.Add(conc);
            }
            // Crisp outer curbstone rim + safety-ochre tactile paving pad at crossing drop edge
            float rx = cx + rightVec.X * (side * (hw - 2.90f)), rz = cz + rightVec.Z * (side * (hw - 2.90f));
            curbXf.Add(RoadStrip(rx, (top + 0.015f + bot) * 0.5f, rz, rightVec, upVec, fwdVec, 0.22f, (top + 0.015f) - bot, 6.24f));
            curbCol.Add(rim);
            float tx = cx + rightVec.X * (side * (hw - 2.52f)), tz = cz + rightVec.Z * (side * (hw - 2.52f));
            curbXf.Add(RoadStrip(tx, top + 0.008f, tz, rightVec, upVec, fwdVec, 0.52f, 0.016f, 3.20f));
            curbCol.Add(tactile);

            // 2 dark-steel pedestrian bollards with white reflective collar flanking the crosswalk entry on each bulb-out
            for (int end = -1; end <= 1; end += 2)
            {
                float px = cx + fwdVec.X * (end * 2.15f) + rightVec.X * (side * (hw - 2.48f));
                float pz = cz + fwdVec.Z * (end * 2.15f) + rightVec.Z * (side * (hw - 2.48f));
                EmitPedestrianBollard(px, top, pz, rightVec, upVec, fwdVec, yellowRefuge: false, grateXf, grateCol);
            }
        }

        private void EmitPedestrianRefugeIsland(
            float cx, float cz, float deckY, Vector3 rightVec, Vector3 upVec, Vector3 fwdVec,
            List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            var islandConc = new Color(0.52f, 0.51f, 0.48f);
            var rimConc = new Color(0.58f, 0.57f, 0.54f);
            var tactile = new Color(0.76f, 0.58f, 0.20f);
            float cg = _ground.Sample(cx, cz);
            float top = Mathf.Max(cg + 0.36f, deckY + 0.16f), bot = deckY - 0.06f;

            // Flush central accessible cut-through crossing deck (3.15m wide pass-through) with dual tactile warning strips
            curbXf.Add(RoadStrip(cx, deckY + 0.018f, cz, rightVec, upVec, fwdVec, 1.80f, 0.036f, 3.20f));
            curbCol.Add(new Color(0.54f, 0.53f, 0.50f));
            for (int side = -1; side <= 1; side += 2)
            {
                float tx = cx + rightVec.X * (side * 0.66f), tz = cz + rightVec.Z * (side * 0.66f);
                curbXf.Add(RoadStrip(tx, deckY + 0.038f, tz, rightVec, upVec, fwdVec, 0.42f, 0.012f, 3.16f));
                curbCol.Add(tactile);
            }

            // Twin 1.80m x 1.95m raised concrete refuge noses (total island span 7.0m) + yellow/black reflective refuge bollards
            for (int end = -1; end <= 1; end += 2)
            {
                float nx = cx + fwdVec.X * (end * 2.52f), nz = cz + fwdVec.Z * (end * 2.52f);
                curbXf.Add(RoadStrip(nx, (top + bot) * 0.5f, nz, rightVec, upVec, fwdVec, 1.80f, top - bot, 1.95f));
                curbCol.Add(islandConc);
                curbXf.Add(RoadStrip(nx, top + 0.008f, nz, rightVec, upVec, fwdVec, 1.84f, 0.024f, 2.00f));
                curbCol.Add(rimConc);
                float bx = cx + fwdVec.X * (end * 2.85f), bz = cz + fwdVec.Z * (end * 2.85f);
                EmitPedestrianBollard(bx, top + 0.016f, bz, rightVec, upVec, fwdVec, yellowRefuge: true, grateXf, grateCol);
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

        private bool TryLocateBoulevardCrossing(
            Vector2 townAnchor, out Zombera.World.Roads.RoadPolyline bestRoad,
            out float cx, out float cz, out float deckY, out float hw,
            out Vector3 rightVec, out Vector3 upVec, out Vector3 fwdVec)
        {
            bestRoad = null; cx = cz = deckY = hw = 0f;
            rightVec = Vector3.Right; upVec = Vector3.Up; fwdVec = Vector3.Forward;
            var near = _scene?.QueryPolylinesNear(townAnchor.X, townAnchor.Y, 120f);
            if (near == null) return false;

            float bestD2 = float.MaxValue, bestArc = 0f;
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
                    float sx = b.x - a.x, sz = b.y - a.y, l2 = sx * sx + sz * sz;
                    float segLen = MathF.Sqrt(l2);
                    float t = l2 > 1e-4f ? Math.Clamp(((townAnchor.X - a.x) * sx + (townAnchor.Y - a.y) * sz) / l2, 0f, 1f) : 0f;
                    float px = a.x + sx * t, pz = a.y + sz * t;
                    float d2 = (townAnchor.X - px) * (townAnchor.X - px) + (townAnchor.Y - pz) * (townAnchor.Y - pz);
                    if (d2 < bestD2) { bestD2 = d2; bestRoad = road; bestArc = cum + t * segLen; hw = rhw; }
                    cum += segLen;
                }
            }
            if (bestRoad == null) return false;

            // Step +14.5m in 02-street-closeup's look direction (-sin32, -cos32) -> dead center of 02 #5, clear of 05 combat duel!
            if (!SamplePolylineAtArc(bestRoad, bestArc, out _, out _, out _, out var baseFwd)) return false;
            float dirSign = (baseFwd.X * -0.530f + baseFwd.Z * -0.848f) >= 0f ? 1f : -1f;
            float[] offsets = { 14.5f, 12.0f, 17.5f };
            for (var i = 0; i < offsets.Length; i++)
            {
                if (!SamplePolylineAtArc(bestRoad, bestArc + dirSign * offsets[i], out cx, out cz, out deckY, out fwdVec)) continue;
                if (IsInsideIntersectingRoad(bestRoad, cx, cz)) continue;
                if (dirSign < 0f) fwdVec = -fwdVec;
                rightVec = new Vector3(fwdVec.Z, 0f, -fwdVec.X).Normalized();
                upVec = fwdVec.Cross(rightVec).Normalized();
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
                    float y0 = hasProf ? Mathf.Max(g0, road.profileY[s]) : g0;
                    float y1 = hasProf ? Mathf.Max(g1, road.profileY[s + 1]) : g1;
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
