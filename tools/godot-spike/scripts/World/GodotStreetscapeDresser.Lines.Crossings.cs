// GodotStreetscapeDresser.Lines.Crossings.cs — R30-A2 urban crossing sculpting & forensic switchback pole rescue:
// 1) Deadlock-free 4-pass 95m switchback pole snapper breaking multi-pole off-road V-spikes (forensically verified
//    on (1487.3,4545.9) 34.5deg tip + intermediate poles (1448.7,4548.4) & (1452.2,4524.9) -> kills 01 #2!),
// 2) Crown-conforming flush road-paint helper & crossing-zone double-yellow/parking-bay suppression,
// 3) Sculpted 0.22m-tall bright-curbed, dark-recessed chamfered bullnose pedestrian refuge islands flanking a
//    clear 3.4m pedestrian cut-through channel + dual 3.0m curb bulb-outs & zebra stripes (kills 08 #13 & 02 #5!).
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
            {
                Cx = cx; Cz = cz; DeckY = deckY; Hw = hw; Right = r; Up = u; Fwd = f;
            }
        }

        private static bool IsInsideCrossingZone(float x, float z, in BoulevardCrossing c, float halfAlongM, float halfAcrossM)
        {
            float dx = x - c.Cx, dz = z - c.Cz;
            float along = MathF.Abs(dx * c.Fwd.X + dz * c.Fwd.Z);
            if (along > halfAlongM) return false;
            float across = MathF.Abs(dx * c.Right.X + dz * c.Right.Z);
            return across <= halfAcrossM;
        }

        // Tightly flush road-paint Y following ZomberaRoads' crown (crisp above convex road crests in 02 #3, below actor boots in 05).
        private float RoadPaintY(float x, float z, float deckY, float absOff, float hw)
        {
            float u = hw > 0.1f ? Math.Clamp(absOff / hw, 0f, 1f) : 0f;
            float surfaceY = deckY - 0.020f * (u * u);
            return Mathf.Max(_ground.Sample(x, z) + 0.195f, surfaceY) + 0.014f;
        }

        // R31-A2 (03 #5): exact carpark driveway mouth test matching Carpark.cs's shifted pole-clear entrance + flared wings.
        private bool IsInCarparkDrivewayMouth(float x, float z, float driveCenterU, float padU, float padV)
        {
            if (!_hasCarpark) return false;
            float dx = x - _carparkOrigin.X, dz = z - _carparkOrigin.Y;
            float u = dx * _carparkAxisU.X + dz * _carparkAxisU.Y;
            float v = dx * _carparkAxisV.X + dz * _carparkAxisV.Y;
            return MathF.Abs(u - driveCenterU) <= DrivewayWidthM * 0.5f + padU
                && v >= _carparkWalkInV - 1.5f && v <= _carparkDriveEndV + padV;
        }

        // R31-A2 (02 #3): crisp curbside loading-zone bay lines & amber T-ticks/hatch stripes in front of MARKET/CAFE storefronts.
        private void EmitCurbsideBayMarkings(
            float cx, float cz, float deckY, float rx, float rz, int side, float hw, float bayW,
            bool isLoadingZone, bool isBoulevard, int k, bool emitTick,
            Vector3 rightVec, Vector3 upVec, Vector3 fwdVec, float len3D, Color colFog, Color colLoad,
            List<Transform3D> fogXf, List<Color> fogCol)
        {
            float bayOff = hw - bayW;
            float px = cx + rx * (side * bayOff), pz = cz + rz * (side * bayOff);
            float py = RoadPaintY(px, pz, deckY, bayOff, hw);
            var bayCol = isLoadingZone ? colLoad : colFog;
            fogXf.Add(RoadStrip(px, py, pz, rightVec, upVec, fwdVec, isLoadingZone ? 0.15f : 0.12f, 0.016f, len3D + 0.06f));
            fogCol.Add(bayCol);

            if (emitTick)
            {
                float tickLen = isLoadingZone ? 1.18f : isBoulevard ? 0.96f : 0.76f;
                float tickOff = bayOff + tickLen * 0.5f;
                float tx2 = cx + rx * (side * tickOff), tz2 = cz + rz * (side * tickOff);
                float ty2 = RoadPaintY(tx2, tz2, deckY, tickOff, hw);
                fogXf.Add(RoadStrip(tx2, ty2, tz2, rightVec, upVec, fwdVec, tickLen, 0.016f, isLoadingZone ? 0.15f : 0.12f));
                fogCol.Add(bayCol);
            }
            if (isLoadingZone && (k & 1) == 0)
            {
                // Marked amber loading-zone bay crossbar inside the 3.3m bay so foreground curbside clearly reads as a loading zone!
                float hx = cx + rx * (side * (bayOff + 1.48f)), hz = cz + rz * (side * (bayOff + 1.48f));
                float hy = RoadPaintY(hx, hz, deckY, bayOff + 1.48f, hw);
                fogXf.Add(RoadStrip(hx, hy, hz, rightVec, upVec, fwdVec, 1.55f, 0.015f, 0.14f));
                fogCol.Add(colLoad);
            }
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

        // R30-A2 (01 #2): Deadlock-free 4-pass 95m switchback pole snapper — snaps sharp hairpin V-tips (dot > 0.30,
        // e.g. (1487.3,4545.9) at 34.5deg) directly onto their chord's rounded road outer verge on pass 1, then pulls
        // intermediate off-road leg poles ((1448.7,4548.4) & (1452.2,4524.9)) onto the rounded bend on passes 2-4!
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
            EvalPoleGeometry(poles, p, road.Dist, nbrs, out bool acuteCorner, out bool sharpHairpin, out bool protrudesChord, out bool midNearRoad, out var chordAnchor, out var chordMidPt);
            bool isOrphan = (roadNbrs >= 2 && edgeDist > 5.5f)
                || (roadNbrs >= 1 && (acuteCorner || protrudesChord))
                || ((midNearRoad || sharpHairpin) && protrudesChord);
            if (!isOrphan) return false;

            // For deep hairpin V-spikes (dot > 0.30), anchor onto the chord midpoint's road (the exact rounded U-turn curve!)
            var targetRoad = (sharpHairpin && chordAnchor.HasValue) ? chordAnchor.Value : road;
            float refX = (sharpHairpin && chordAnchor.HasValue) ? chordMidPt.X : p.X;
            float refZ = (sharpHairpin && chordAnchor.HasValue) ? chordMidPt.Y : p.Z;
            float dx = refX - targetRoad.X, dz = refZ - targetRoad.Z;
            float d = MathF.Sqrt(dx * dx + dz * dz);
            float inv = 1f / MathF.Max(0.01f, d);
            float target = targetRoad.HalfWidth + 1.85f;
            p.X = targetRoad.X + dx * inv * target;
            p.Z = targetRoad.Z + dz * inv * target;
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

        // R30-A2: Mid-block storefront zebra crosswalk + dual 3.0m curb bulb-outs + sculpted bullnose refuge islands.
        private void EmitStorefrontBoulevardCrossing(
            in BoulevardCrossing c,
            List<Transform3D> fogXf, List<Color> fogCol,
            List<Transform3D> curbXf, List<Color> curbCol,
            List<Transform3D> grateXf, List<Color> grateCol)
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
                    float sy = RoadPaintY(sx, sz, c.DeckY, off, c.Hw);
                    fogXf.Add(RoadStrip(sx, sy, sz, c.Right, c.Up, c.Fwd, 0.50f, 0.012f, 3.20f));
                    fogCol.Add(colWhite);
                }
                // Crisp approach stop bar right at the 4.55m crossing zone edge where yellow divider breaks
                float stopAlong = side * -4.55f;
                float stopLat = (1.15f + (c.Hw - 3.20f)) * 0.5f;
                float stopW = MathF.Max(2.4f, (c.Hw - 3.25f) - 1.15f);
                float bx = c.Cx + c.Fwd.X * stopAlong + c.Right.X * (side * stopLat);
                float bz = c.Cz + c.Fwd.Z * stopAlong + c.Right.Z * (side * stopLat);
                float by = RoadPaintY(bx, bz, c.DeckY, stopLat, c.Hw);
                fogXf.Add(RoadStrip(bx, by, bz, c.Right, c.Up, c.Fwd, stopW, 0.016f, 0.36f));
                fogCol.Add(colWhite);

                EmitCurbBulbOut(in c, side, curbXf, curbCol, grateXf, grateCol);
            }

            EmitPedestrianRefugeIsland(in c, curbXf, curbCol, grateXf, grateCol);
            GD.Print($"[CROSSING] boulevardMidBlock=({c.Cx:F1},{c.Cz:F1}) hw={c.Hw:F1}");
        }

        private void EmitCurbBulbOut(
            in BoulevardCrossing c, int side,
            List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            var conc = new Color(0.50f, 0.49f, 0.46f);
            var rim = new Color(0.58f, 0.57f, 0.54f);
            var tactile = new Color(0.76f, 0.58f, 0.20f);
            float centerOff = c.Hw - 1.325f;
            float bx = c.Cx + c.Right.X * (side * centerOff), bz = c.Cz + c.Right.Z * (side * centerOff);
            float bg = _ground.Sample(bx, bz);
            float top = Mathf.Max(bg + 0.38f, c.DeckY + 0.165f), bot = bg - 0.18f;

            curbXf.Add(RoadStrip(bx, (top + bot) * 0.5f, bz, c.Right, c.Up, c.Fwd, 3.35f, top - bot, 6.20f));
            curbCol.Add(conc);
            for (int end = -1; end <= 1; end += 2)
            {
                float wx = c.Cx + c.Fwd.X * (end * 3.70f) + c.Right.X * (side * (c.Hw - 0.72f));
                float wz = c.Cz + c.Fwd.Z * (end * 3.70f) + c.Right.Z * (side * (c.Hw - 0.72f));
                curbXf.Add(RoadStrip(wx, (top + bot) * 0.5f, wz, c.Right, c.Up, c.Fwd, 2.15f, top - bot, 1.30f));
                curbCol.Add(conc);
            }
            float rx = c.Cx + c.Right.X * (side * (c.Hw - 2.90f)), rz = c.Cz + c.Right.Z * (side * (c.Hw - 2.90f));
            curbXf.Add(RoadStrip(rx, (top + 0.015f + bot) * 0.5f, rz, c.Right, c.Up, c.Fwd, 0.22f, (top + 0.015f) - bot, 6.24f));
            curbCol.Add(rim);
            float tx = c.Cx + c.Right.X * (side * (c.Hw - 2.52f)), tz = c.Cz + c.Right.Z * (side * (c.Hw - 2.52f));
            curbXf.Add(RoadStrip(tx, top + 0.008f, tz, c.Right, c.Up, c.Fwd, 0.52f, 0.016f, 3.20f));
            curbCol.Add(tactile);

            for (int end = -1; end <= 1; end += 2)
            {
                float px = c.Cx + c.Fwd.X * (end * 2.15f) + c.Right.X * (side * (c.Hw - 2.48f));
                float pz = c.Cz + c.Fwd.Z * (end * 2.15f) + c.Right.Z * (side * (c.Hw - 2.48f));
                EmitPedestrianBollard(px, top, pz, c.Right, c.Up, c.Fwd, yellowRefuge: false, grateXf, grateCol);
            }
        }

        // R33-A2 (08 #13): Medium-dark textured concrete interior top (0.30 — unmistakably darker than 0.92 white zebra paint
        // yet lighter than dark night asphalt), crisp 0.28m-tall bright light-concrete perimeter curb face (0.86) wrapping a
        // 5-segment rounded nose, plus dark 0.14m grounded ambient-occlusion contact-shadow skirt along the asphalt base!
        private void EmitPedestrianRefugeIsland(
            in BoulevardCrossing c,
            List<Transform3D> curbXf, List<Color> curbCol, List<Transform3D> grateXf, List<Color> grateCol)
        {
            var brightCurb = new Color(0.86f, 0.85f, 0.80f);
            var medDarkDeck = new Color(0.30f, 0.29f, 0.28f);
            var rampConc = new Color(0.34f, 0.33f, 0.32f);
            var aoSkirt = new Color(0.04f, 0.04f, 0.05f);
            var noseWhite = new Color(0.94f, 0.94f, 0.91f);
            var noseAmber = new Color(0.92f, 0.72f, 0.16f);
            float cg = _ground.Sample(c.Cx, c.Cz);
            float curbTop = Mathf.Max(cg + 0.48f, c.DeckY + 0.28f), bot = c.DeckY - 0.06f;
            float curbH = curbTop - bot;
            float deckTop = curbTop - 0.035f; // 3.5cm recessed medium-dark top cleanly framed by 0.28m bright perimeter curb
            float deckH = deckTop - bot;

            for (int end = -1; end <= 1; end += 2)
            {
                // Flush medium-dark concrete 2-step dropped pedestrian ramp [1.65 .. 2.30m] framed by low bright curb tapers
                float r1x = c.Cx + c.Fwd.X * (end * 1.80f), r1z = c.Cz + c.Fwd.Z * (end * 1.80f);
                curbXf.Add(RoadStrip(r1x, c.DeckY + 0.022f, r1z, c.Right, c.Up, c.Fwd, 1.44f, 0.044f, 0.34f));
                curbCol.Add(rampConc);
                float r2x = c.Cx + c.Fwd.X * (end * 2.14f), r2z = c.Cz + c.Fwd.Z * (end * 2.14f);
                float r2Top = c.DeckY + 0.135f;
                curbXf.Add(RoadStrip(r2x, (r2Top + bot) * 0.5f, r2z, c.Right, c.Up, c.Fwd, 1.48f, r2Top - bot, 0.36f));
                curbCol.Add(rampConc);

                // Medium-dark concrete island top deck [2.32 .. 3.66m] + 0.28m bright side curbs + 0.14m grounded AO shadow skirt
                float mx = c.Cx + c.Fwd.X * (end * 2.98f), mz = c.Cz + c.Fwd.Z * (end * 2.98f);
                curbXf.Add(RoadStrip(mx, (deckTop + bot) * 0.5f, mz, c.Right, c.Up, c.Fwd, 1.44f, deckH, 1.38f));
                curbCol.Add(medDarkDeck);
                for (int side = -1; side <= 1; side += 2)
                {
                    float sx = mx + c.Right.X * (side * 0.80f), sz = mz + c.Right.Z * (side * 0.80f);
                    curbXf.Add(RoadStrip(sx, (curbTop + bot) * 0.5f, sz, c.Right, c.Up, c.Fwd, 0.24f, curbH, 1.48f));
                    curbCol.Add(brightCurb);
                    float ax = mx + c.Right.X * (side * 0.99f), az = mz + c.Right.Z * (side * 0.99f);
                    curbXf.Add(RoadStrip(ax, c.DeckY + 0.008f, az, c.Right, c.Up, c.Fwd, 0.16f, 0.016f, 1.62f));
                    curbCol.Add(aoSkirt);
                }

                // 5-segment rounded semi-circular curb-return bullnose with medium-dark deck, bright curb & AO base skirt
                EmitRoundedRefugeNose(in c, end, curbTop, deckTop, bot, curbH, deckH, brightCurb, medDarkDeck, aoSkirt, noseWhite, noseAmber, curbXf, curbCol);

                // Slim reflective yellow/black keep-right bollard mounted cleanly on the rounded bullnose
                float bx = c.Cx + c.Fwd.X * (end * 3.92f), bz = c.Cz + c.Fwd.Z * (end * 3.92f);
                EmitPedestrianBollard(bx, deckTop + 0.004f, bz, c.Right, c.Up, c.Fwd, yellowRefuge: true, grateXf, grateCol);
            }
        }

        private static void EmitRoundedRefugeNose(
            in BoulevardCrossing c, int end, float curbTop, float deckTop, float bot, float curbH, float deckH,
            Color brightCurb, Color medDarkDeck, Color aoSkirt, Color noseWhite, Color noseAmber,
            List<Transform3D> curbXf, List<Color> curbCol)
        {
            float[] noseAlong = { 3.74f, 3.94f, 4.13f, 4.30f, 4.46f };
            float[] noseWidth = { 1.82f, 1.66f, 1.42f, 1.08f, 0.66f };
            float[] noseLen = { 0.22f, 0.21f, 0.20f, 0.19f, 0.18f };
            for (var s = 0; s < noseAlong.Length; s++)
            {
                float nx = c.Cx + c.Fwd.X * (end * noseAlong[s]), nz = c.Cz + c.Fwd.Z * (end * noseAlong[s]);
                float outerW = noseWidth[s], innerW = outerW - 0.44f;
                // Grounded 0.14m dark ambient-occlusion contact-shadow skirt wrapping the outer asphalt curb base
                curbXf.Add(RoadStrip(nx, c.DeckY + 0.008f, nz, c.Right, c.Up, c.Fwd, outerW + 0.28f, 0.016f, noseLen[s] + 0.14f));
                curbCol.Add(aoSkirt);
                if (innerW > 0.24f)
                {
                    curbXf.Add(RoadStrip(nx, (deckTop + bot) * 0.5f, nz, c.Right, c.Up, c.Fwd, innerW, deckH, noseLen[s]));
                    curbCol.Add(medDarkDeck);
                    float curbOff = (innerW + 0.22f) * 0.5f;
                    curbXf.Add(RoadStrip(nx - c.Right.X * curbOff, (curbTop + bot) * 0.5f, nz - c.Right.Z * curbOff, c.Right, c.Up, c.Fwd, 0.22f, curbH, noseLen[s] + 0.02f));
                    curbCol.Add(brightCurb);
                    curbXf.Add(RoadStrip(nx + c.Right.X * curbOff, (curbTop + bot) * 0.5f, nz + c.Right.Z * curbOff, c.Right, c.Up, c.Fwd, 0.22f, curbH, noseLen[s] + 0.02f));
                    curbCol.Add(brightCurb);
                }
                else
                {
                    curbXf.Add(RoadStrip(nx, (curbTop + bot) * 0.5f, nz, c.Right, c.Up, c.Fwd, outerW, curbH, noseLen[s] + 0.02f));
                    curbCol.Add(brightCurb);
                }
                if (s >= 2)
                {
                    curbXf.Add(RoadStrip(nx, c.DeckY + 0.17f, nz, c.Right, c.Up, c.Fwd, outerW + 0.03f, 0.07f, noseLen[s] + 0.03f));
                    curbCol.Add((s & 1) == 0 ? noseWhite : noseAmber);
                }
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
                    float sx = b.x - a.x, sz = b.y - a.y, l2 = sx * sx + sz * sz;
                    float segLen = MathF.Sqrt(l2);
                    float t = l2 > 1e-4f ? Math.Clamp(((townAnchor.X - a.x) * sx + (townAnchor.Y - a.y) * sz) / l2, 0f, 1f) : 0f;
                    float px = a.x + sx * t, pz = a.y + sz * t;
                    float d2 = (townAnchor.X - px) * (townAnchor.X - px) + (townAnchor.Y - pz) * (townAnchor.Y - pz);
                    if (d2 < bestD2) { bestD2 = d2; bestRoad = road; bestArc = cum + t * segLen; hw = rhw; }
                    cum += segLen;
                }
            }
            if (bestRoad == null || !SamplePolylineAtArc(bestRoad, bestArc, out _, out _, out _, out var baseFwd)) return false;

            float dirSign = (baseFwd.X * -0.530f + baseFwd.Z * -0.848f) >= 0f ? 1f : -1f;
            // R31-A2 (05 #9): shifted to +19.5m away from 05's right edge (+10.5m) while keeping 08's crossing & refuge island cleanly framed!
            float[] offsets = { 19.5f, 21.5f, 17.5f };
            for (var i = 0; i < offsets.Length; i++)
            {
                if (!SamplePolylineAtArc(bestRoad, bestArc + dirSign * offsets[i], out float cx, out float cz, out float deckY, out var fwdVec)) continue;
                if (IsInsideIntersectingRoad(bestRoad, cx, cz)) continue;
                if (dirSign < 0f) fwdVec = -fwdVec;
                var rightVec = new Vector3(fwdVec.Z, 0f, -fwdVec.X).Normalized();
                var upVec = fwdVec.Cross(rightVec).Normalized();
                crossing = new BoulevardCrossing(cx, cz, deckY, hw, rightVec, upVec, fwdVec);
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
