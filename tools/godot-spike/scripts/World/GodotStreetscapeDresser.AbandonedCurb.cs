// GodotStreetscapeDresser.AbandonedCurb.cs — R29-C4 authentic abandoned curbside street life,
// bold lit-sidewalk doorway prop storytelling (HARDWARE/TOOLS/BAKERY/CHEMIST/CLINIC), wide-boulevard
// road markings, architectural concrete sidewalk retaining walls + beveled coping caps + galvanized
// guardrails on >0.35m drop-offs, and GLB-backed curbside delivery vans/sedans (.AbandonedCurb.Vehicles.cs).
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private const float AbandonedCurbRadius = 185f;

        private void TryStageAbandonedCurbsideVignette(
            float cx, float cz, float wide, float wallToRoadEdge, float roadHalfW,
            Vector3 wRight, Vector3 wOut, int wordIdx, float townX, float townZ,
            List<Vector2> vehicleAnchors, List<Vector2> cartAnchors, ShopfrontBuffers buf)
        {
            if (!_avenueOverviewStaged) StageMainAvenueOverviewClusters(townX, townZ, vehicleAnchors, buf); // 01 #3: seed avenues before the cap drains
            float dtx = cx - townX, dtz = cz - townZ;
            float dTownSq = dtx * dtx + dtz * dtz;
            if (dTownSq < 12f * 12f || dTownSq > AbandonedCurbRadius * AbandonedCurbRadius) return;

            // Guaranteed foreground market life (07 #16 & 02): 3 angled wire shopping carts + spilled slatted crates on sidewalk
            if (wordIdx == 0 && wide >= 5.5f && wallToRoadEdge >= 1.5f && cartAnchors.Count < 6)
            {
                float cartOut = MathF.Max(1.45f, wallToRoadEdge - 0.72f);
                float cartX = cx + wOut.X * cartOut, cartZ = cz + wOut.Z * cartOut;
                if (!HasAnchorWithin(cartAnchors, cartX, cartZ, 12f) && !InDriveway(cartX, cartZ))
                {
                    float deckY = SampleNearestRoadDeckY(cartX, cartZ);
                    float walkY = Mathf.Max(_ground.Sample(cartX, cartZ) + 0.39f, deckY + 0.17f);
                    EmitMarketCartCluster(cx, walkY, cz, wide, cartOut, wRight, wOut, buf);
                    cartAnchors.Add(new Vector2(cartX, cartZ));
                }
            }

            if (vehicleAnchors.Count >= 84 || roadHalfW < 3.7f || wallToRoadEdge < 1.1f || wide < 6.0f) return;
            // R32-C4 02 #3: CAFE (wordIdx 3) gets its own near-side curb-bay van — fills 02's empty near field.
            if (wordIdx == 3) { StageCafeCurbBay(cx, cz, wallToRoadEdge, roadHalfW, wRight, wOut, townX, townZ, vehicleAnchors, buf); return; }
            // R37-C2 02 #4: MARKET stages its foreground loading-bay van BEFORE the bay-spacing gate so its own
            // sidewalk cart cluster never blocks it; StageMarketLoadingBay self-spaces against vehicleAnchors.
            if (wordIdx == 0) { StageMarketLoadingBay(cx, cz, wallToRoadEdge, roadHalfW, wRight, wOut, townX, townZ, vehicleAnchors, buf); return; }
            // Keep DELI directly behind 05-combat-action's central duel clean of extra parked vehicles
            if ((wordIdx == 3 || wordIdx == 6) && dTownSq < 34f * 34f) return;
            float bayOut = wallToRoadEdge + (roadHalfW >= 7.5f ? 1.72f : 1.32f);
            float bayX = cx + wOut.X * bayOut, bayZ = cz + wOut.Z * bayOut;
            if (HasAnchorWithin(vehicleAnchors, bayX, bayZ, 8.5f) || InDriveway(bayX, bayZ)) return;

            float roadY = SampleNearestRoadDeckY(bayX, bayZ);
            // Real GLB vehicles: svp_microbus1..5 delivery vans & svp_sedan1..5 curb sedans (eliminates 08 #16 blockout van!)
            int mode = wordIdx == 2 ? 0 : wordIdx == 5 ? 1 : (vehicleAnchors.Count % 3);
            if (mode == 0)
            {
                PlaceCurbDeliveryVan(bayX, roadY, bayZ, FirstVanAngledAxis(wRight, wOut));
                EmitSlattedCargoCluster(cx, roadY, cz, bayOut, -3.35f, wRight, wOut, withTarp: true, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 1.24f, -4.25f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 1.24f, -1.65f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 1.22f, 2.95f, wRight, wOut, buf);
            }
            else if (mode == 1)
            {
                PlaceCurbParkedSedan(bayX, roadY, bayZ, wRight);
                EmitSlattedCrate(cx, roadY, cz, bayOut - 0.35f, -3.05f, 0.68f, 0.52f, 0.56f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 1.16f, -3.65f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 1.14f, 2.75f, wRight, wOut, buf);
                if (wordIdx == 5 && roadHalfW >= 7.5f)
                    TryStageOppositeBaySedan(cx, cz, wallToRoadEdge + roadHalfW * 2f - 1.72f, wRight, wOut, townX, townZ, vehicleAnchors);
            }
            else
            {
                EmitCurbDumpster(cx, roadY, cz, bayOut - 0.32f, -1.60f, wRight, wOut, buf);
                EmitSlattedCargoCluster(cx, roadY, cz, bayOut - 0.12f, 1.05f, wRight, wOut, withTarp: false, buf);
                EmitShoppingCart(cx, roadY, cz, bayOut - 0.46f, -0.15f, 0.42f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 0.72f, -2.55f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 0.74f, 2.15f, wRight, wOut, buf);
            }
            vehicleAnchors.Add(new Vector2(bayX, bayZ));
        }

        private static bool HasAnchorWithin(List<Vector2> anchors, float x, float z, float minSep)
        {
            float r2 = minSep * minSep;
            for (var i = 0; i < anchors.Count; i++)
            {
                float dx = x - anchors[i].X, dz = z - anchors[i].Y;
                if (dx * dx + dz * dz < r2) return true;
            }
            return false;
        }

        // R30-C4 (07 #11): High-contrast per-business sidewalk prop clusters pushed out onto lit wet concrete
        // (1.6..2.3m from wall, clear of doorways) so MARKET, CHEMIST, BAKERY & HARDWARE read unmistakably from 45m.
        private static void EmitEntranceDeliveryProps(
            float cx, float walkY, float cz, float wide, float maxWalkOut,
            Vector3 wRight, Vector3 wOut, int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            if (wide < 5.0f || maxWalkOut < 1.75f) return;
            float doorSide = MathF.Min(wide * 0.28f, arch.DoorWidth * 0.5f + 1.04f);
            float outOuter = Math.Clamp(maxWalkOut - 0.34f, 1.85f, 2.30f);
            if (outOuter > maxWalkOut - 0.24f) outOuter = MathF.Max(1.55f, maxWalkOut - 0.24f);
            float outInner = Math.Clamp(outOuter - 0.38f, 1.60f, 1.92f);

            AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, MathF.Min(1.50f, arch.DoorWidth), 0.025f, 0.68f, 0.014f, MathF.Min(1.56f, maxWalkOut - 0.40f), 0f), new Color(0.16f, 0.17f, 0.18f));

            if (wordIdx == 0)
                EmitMarketEntranceProps(cx, walkY, cz, doorSide, outInner, outOuter, wRight, wOut, buf);
            else if (wordIdx == 7 || wordIdx == 4)
                EmitHardwareEntranceProps(cx, walkY, cz, doorSide, outInner, outOuter, wRight, wOut, buf);
            else if (wordIdx == 2)
                EmitBakeryEntranceProps(cx, walkY, cz, doorSide, outInner, outOuter, wRight, wOut, buf);
            else if (wordIdx == 5 || wordIdx == 1)
                EmitPharmacyEntranceProps(cx, walkY, cz, doorSide, outInner, outOuter, maxWalkOut, wRight, wOut, buf);
        }

        // MARKET: Warm-cedar pallet + 2 tilted/tipped produce crates overflowing with crimson apples, orange citrus &
        // leafy greens + dark-steel grocery hand cart right on wet concrete (1.6-2.3m out from wall).
        private static void EmitMarketEntranceProps(
            float cx, float y, float cz, float doorSide, float outInner, float outOuter, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var cedar = new Color(0.55f, 0.36f, 0.20f);
            var apple = new Color(0.78f, 0.16f, 0.14f);
            var citrus = new Color(0.92f, 0.48f, 0.10f);
            var greens = new Color(0.22f, 0.56f, 0.18f);
            for (int k = -1; k <= 1; k++)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.10f, 0.08f, 0.14f, 0.04f, outOuter + k * 0.36f, -doorSide), cedar.Darkened(0.18f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.12f, 0.04f, 0.90f, 0.10f, outOuter, -doorSide), cedar);

            // Crate #1 upright/angled on pallet overflowing with crimson apples & bright orange citrus
            EmitProduceMarketCrate(cx, y + 0.12f, cz, outOuter, -doorSide, 0.18f, 0.12f, cedar, apple, citrus, r, o, buf);
            // Crate #2 tipped onto the wet concrete spilling leafy greens, citrus & crimson apples
            EmitProduceMarketCrate(cx, y, cz, outInner + 0.10f, -doorSide - 0.88f, -0.46f, 0.52f, cedar, greens, citrus, r, o, buf);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.42f, 0.18f, 0.38f, 0.09f, outOuter + 0.12f, -doorSide - 0.96f), apple);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.38f, 0.16f, 0.34f, 0.08f, outOuter + 0.18f, -doorSide - 0.54f), citrus);

            // Opposite flank: dark-steel grocery hand cart loaded with leafy-green & orange produce
            var steel = new Color(0.18f, 0.20f, 0.23f);
            float cartLat = doorSide + 0.10f;
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.84f, 0.06f, 0.54f, 0.18f, outOuter, cartLat), steel);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.86f, 0.42f, 0.56f, 0.62f, outOuter, cartLat), steel.Lightened(0.06f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, 0.10f, 0.58f, 0.96f, outOuter, cartLat - 0.44f), apple);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.28f, 0.44f, 0.78f, outOuter, cartLat - 0.16f), greens);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.26f, 0.44f, 0.77f, outOuter, cartLat + 0.20f), citrus);
            for (int sx = -1; sx <= 1; sx += 2)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.12f, 0.16f, 0.56f, 0.08f, outOuter, cartLat + sx * 0.32f), new Color(0.10f, 0.11f, 0.12f));
        }

        private static void EmitProduceMarketCrate(
            float cx, float y, float cz, float outM, float lat, float yawRad, float tiltRad,
            Color cedar, Color produceA, Color produceB, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float cy = MathF.Cos(yawRad), sy = MathF.Sin(yawRad);
            var rRot = r * cy + o * sy;
            var oRot = -r * sy + o * cy;
            float ct = MathF.Cos(tiltRad), st = MathF.Sin(tiltRad);
            var upT = (Vector3.Up * ct + oRot * st).Normalized();
            var outT = (oRot * ct - Vector3.Up * st).Normalized();
            var center = new Vector3(cx + o.X * outM + r.X * lat, y + 0.24f, cz + o.Z * outM + r.Z * lat);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.86f, upT * 0.40f, outT * 0.68f), center), cedar);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.76f, upT * 0.16f, outT * 0.58f), center + upT * 0.18f), cedar.Darkened(0.30f));
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.40f, upT * 0.24f, outT * 0.48f), center + upT * 0.24f - rRot * 0.18f), produceA);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.40f, upT * 0.26f, outT * 0.48f), center + upT * 0.25f + rRot * 0.18f), produceB);
        }

        // HARDWARE / TOOLS: 0.95x0.85x0.85m pine pallet/crates + bright red-steel hand-truck dolly + leaning conduit pipes & sawhorse.
        private static void EmitHardwareEntranceProps(
            float cx, float y, float cz, float doorSide, float outInner, float outOuter, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var palletWood = new Color(0.56f, 0.44f, 0.27f);
            for (int k = -1; k <= 1; k++)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.98f, 0.08f, 0.14f, 0.04f, outOuter + k * 0.34f, -doorSide), palletWood.Darkened(0.12f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.00f, 0.04f, 0.88f, 0.10f, outOuter, -doorSide), palletWood);
            EmitSlattedCrate(cx, y + 0.12f, cz, outOuter, -doorSide, 0.95f, 0.46f, 0.85f, r, o, buf);
            EmitSlattedCrate(cx, y + 0.58f, cz, outOuter - 0.05f, -doorSide + 0.08f, 0.66f, 0.36f, 0.62f, r, o, buf);
            EmitDeliveryHandTruck(cx, y, cz, outOuter + 0.06f, -doorSide - 0.80f, r, o, buf);

            // Opposite flank: pale-pine carpenter's sawhorse + orange toolbox + leaning galvanized conduit pipes
            var pine = new Color(0.74f, 0.61f, 0.41f);
            var steel = new Color(0.73f, 0.76f, 0.80f);
            float shLat = doorSide + 0.14f;
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.08f, 0.10f, 0.12f, 0.78f, outOuter, shLat), pine);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.07f, 0.80f, 0.07f, 0.39f, outOuter + sz * 0.20f, shLat + sx * 0.44f), pine.Darkened(0.10f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.48f, 0.22f, 0.24f, 0.94f, outOuter, shLat - 0.16f), new Color(0.84f, 0.34f, 0.10f));

            // 4 leaning galvanized steel conduit pipes resting against the sawhorse
            var leanUp = (Vector3.Up * 0.88f - o * 0.47f).Normalized();
            var leanOut = (o * 0.88f + Vector3.Up * 0.47f).Normalized();
            for (int p = 0; p < 4; p++)
            {
                float latP = shLat + 0.58f + p * 0.085f;
                var origin = new Vector3(cx + o.X * outInner + r.X * latP, y + 0.68f, cz + o.Z * outInner + r.Z * latP);
                AddPropBox(buf, new Transform3D(new Basis(r * 0.055f, leanUp * 1.48f, leanOut * 0.055f), origin), steel);
            }
        }

        // BAKERY: 0.85m cream/tan bread tray stack + bold cream-framed angled chalkboard A-frame + 2 bistro chairs (1 tipped!).
        private static void EmitBakeryEntranceProps(
            float cx, float y, float cz, float doorSide, float outInner, float outOuter, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var trayCream = new Color(0.88f, 0.82f, 0.68f);
            var trayTan = new Color(0.76f, 0.67f, 0.50f);
            var trayGap = new Color(0.32f, 0.24f, 0.16f);
            for (int t = 0; t < 4; t++)
            {
                float ty = t * 0.21f;
                float latJ = -doorSide + (t == 3 ? 0.05f : 0f);
                AddPropBox(buf, WallBox(cx, y + ty, cz, r, o, 0.72f, 0.15f, 0.54f, 0.09f, outOuter, latJ), trayGap);
                AddPropBox(buf, WallBox(cx, y + ty, cz, r, o, 0.78f, 0.06f, 0.60f, 0.03f, outOuter, latJ), (t & 1) == 0 ? trayCream : trayTan);
                AddPropBox(buf, WallBox(cx, y + ty, cz, r, o, 0.78f, 0.06f, 0.60f, 0.17f, outOuter, latJ), (t & 1) == 0 ? trayTan : trayCream);
            }
            AddPropBox(buf, WallBox(cx, y + 0.84f, cz, r, o, 0.56f, 0.08f, 0.42f, 0.04f, outOuter, -doorSide + 0.05f), new Color(0.76f, 0.50f, 0.22f));

            // Bold cream-framed angled sidewalk A-frame chalkboard menu sign
            EmitBakeryChalkboardSign(cx, y, cz, outOuter, doorSide - 0.12f, -0.36f, r, o, buf);

            // Two dark-framed bistro chairs: one upright beside chalkboard, one tipped over on its side!
            var iron = new Color(0.18f, 0.19f, 0.22f);
            var oak = new Color(0.66f, 0.46f, 0.26f);
            EmitCafeChair(cx, y, cz, r, o, outInner, doorSide + 0.76f, iron, oak, buf);
            EmitTippedBistroChair(cx, y, cz, outInner + 0.16f, -doorSide - 0.84f, 0.48f, r, o, iron, oak, buf);
        }

        private static void EmitBakeryChalkboardSign(
            float cx, float y, float cz, float outM, float lat, float yawRad, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var rRot = r * c + o * s;
            var oRot = -r * s + o * c;
            float ax = cx + o.X * outM + r.X * lat, az = cz + o.Z * outM + r.Z * lat;
            var cream = new Color(0.90f, 0.86f, 0.76f);
            var slate = new Color(0.14f, 0.15f, 0.18f);
            var chalk = new Color(0.92f, 0.90f, 0.84f);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.76f, 1.12f, 0.16f, 0.56f, 0f, 0f), cream);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.62f, 0.88f, 0.19f, 0.58f, 0f, 0f), slate);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.50f, 0.11f, 0.21f, 0.88f, 0f, 0f), new Color(0.84f, 0.58f, 0.18f));
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.44f, 0.055f, 0.21f, 0.68f, 0f, 0f), chalk);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.36f, 0.05f, 0.21f, 0.54f, 0f, -0.04f), chalk);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.40f, 0.05f, 0.21f, 0.40f, 0f, 0.02f), chalk);
        }

        private static void EmitTippedBistroChair(
            float cx, float y, float cz, float outM, float lat, float yawRad, Vector3 r, Vector3 o, Color frame, Color seat, ShopfrontBuffers buf)
        {
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var rRot = r * c + o * s;
            var oRot = -r * s + o * c;
            // Rotated ~85 deg onto its side on the wet concrete: chair's old +Y lies along rRot!
            var sideUp = oRot;
            var sideRight = Vector3.Up;
            var sideOut = rRot;
            float ax = cx + o.X * outM + r.X * lat, az = cz + o.Z * outM + r.Z * lat;
            AddPropBox(buf, new Transform3D(new Basis(sideRight * 0.44f, sideUp * 0.44f, sideOut * 0.07f), new Vector3(ax, y + 0.22f, az)), seat);
            AddPropBox(buf, new Transform3D(new Basis(sideRight * 0.38f, sideUp * 0.38f, sideOut * 0.42f), new Vector3(ax - rRot.X * 0.22f, y + 0.20f, az - rRot.Z * 0.22f)), frame);
            AddPropBox(buf, new Transform3D(new Basis(sideRight * 0.44f, sideUp * 0.07f, sideOut * 0.46f), new Vector3(ax + rRot.X * 0.24f, y + 0.24f, az + rRot.Z * 0.24f)), frame);
        }

        // CHEMIST / CLINIC: 1.30m displaced/angled royal-blue & crisp-white A-frame sign with bold bright-red cross
        // at ~1.9m out + dark-teal medical bio-bin + tipped white-and-crimson supply carton (distinct from MARKET!).
        private static void EmitPharmacyEntranceProps(
            float cx, float y, float cz, float doorSide, float outInner, float outOuter, float maxWalkOut, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float outSign = Math.Clamp(1.90f, 1.65f, MathF.Max(1.65f, maxWalkOut - 0.28f));
            EmitPharmacyAFrameSign(cx, y, cz, outSign, -doorSide - 0.08f, 0.42f, r, o, buf);

            // Dark-teal medical bio-bin with crimson biohazard band on opposite flank
            var bioTeal = new Color(0.08f, 0.34f, 0.38f);
            var crimson = new Color(0.86f, 0.12f, 0.14f);
            var crispWhite = new Color(0.95f, 0.96f, 0.98f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.58f, 0.88f, 0.56f, 0.44f, outOuter, doorSide + 0.16f), bioTeal);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.60f, 0.12f, 0.58f, 0.62f, outOuter, doorSide + 0.16f), crimson);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.62f, 0.10f, 0.60f, 0.92f, outOuter, doorSide + 0.16f), new Color(0.14f, 0.22f, 0.24f));

            // Tipped white-and-crimson supply carton + spilled companion carton on the wet concrete
            float c = MathF.Cos(-0.38f), s = MathF.Sin(-0.38f);
            var rRot = r * c + o * s; var oRot = -r * s + o * c;
            var upT = (Vector3.Up * 0.72f + oRot * 0.69f).Normalized();
            var outT = (oRot * 0.72f - Vector3.Up * 0.69f).Normalized();
            var tipC = new Vector3(cx + o.X * outInner + r.X * (-doorSide + 0.72f), y + 0.24f, cz + o.Z * outInner + r.Z * (-doorSide + 0.72f));
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.64f, upT * 0.42f, outT * 0.50f), tipC), crispWhite);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.66f, upT * 0.12f, outT * 0.52f), tipC + upT * 0.08f), crimson);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.44f, 0.28f, 0.38f, 0.14f, outOuter - 0.04f, doorSide - 0.52f), crispWhite);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.45f, 0.08f, 0.39f, 0.20f, outOuter - 0.04f, doorSide - 0.52f), crimson);
        }

        private static void EmitPharmacyAFrameSign(
            float cx, float y, float cz, float outM, float lat, float yawRad, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var rRot = r * c + o * s; var oRot = -r * s + o * c;
            var royalBlue = new Color(0.10f, 0.26f, 0.72f);
            var brightRed = new Color(0.90f, 0.10f, 0.12f);
            // Standing displaced/angled A-frame (1.30m tall, ~16 deg lean) so royal-blue frame, crisp white face & red cross pop at 45m!
            var upA = (Vector3.Up * 0.96f - oRot * 0.28f).Normalized();
            var outA = (oRot * 0.96f + Vector3.Up * 0.28f).Normalized();
            var backUp = (Vector3.Up * 0.94f + oRot * 0.34f).Normalized();
            var backOut = (oRot * 0.94f - Vector3.Up * 0.34f).Normalized();
            float ax = cx + o.X * outM + r.X * lat, az = cz + o.Z * outM + r.Z * lat;
            var frontC = new Vector3(ax + oRot.X * 0.16f, y + 0.62f, az + oRot.Z * 0.16f);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.90f, upA * 1.30f, outA * 0.10f), frontC), royalBlue);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.86f, backUp * 1.24f, backOut * 0.08f), new Vector3(ax - oRot.X * 0.20f, y + 0.60f, az - oRot.Z * 0.20f)), royalBlue.Darkened(0.18f));
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.76f, upA * 1.04f, outA * 0.13f), frontC + upA * 0.02f), new Color(0.96f, 0.97f, 0.99f));
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.76f, upA * 0.20f, outA * 0.15f), frontC + upA * 0.44f), royalBlue);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.54f, upA * 0.16f, outA * 0.16f), frontC - upA * 0.06f), brightRed);
            AddPropBox(buf, new Transform3D(new Basis(rRot * 0.16f, upA * 0.54f, outA * 0.16f), frontC - upA * 0.06f), brightRed);
        }

        private static void EmitDeliveryHandTruck(float cx, float y, float cz, float outM, float lat, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var redSteel = new Color(0.80f, 0.18f, 0.14f); var wheel = new Color(0.11f, 0.12f, 0.13f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.50f, 0.05f, 0.38f, 0.045f, outM + 0.14f, lat), new Color(0.24f, 0.26f, 0.28f));
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.05f, 1.24f, 0.05f, 0.64f, outM - 0.05f, lat + sx * 0.21f), redSteel);
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.10f, 0.26f, 0.26f, 0.13f, outM - 0.14f, lat + sx * 0.25f), wheel);
            }
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.48f, 0.06f, 0.06f, 1.25f, outM - 0.07f, lat), redSteel);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.44f, 0.06f, 0.05f, 0.60f, outM - 0.04f, lat), redSteel);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.44f, 0.52f, 0.36f, 0.33f, outM + 0.14f, lat), new Color(0.70f, 0.56f, 0.36f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.46f, 0.06f, 0.39f, 0.34f, outM + 0.14f, lat), new Color(0.16f, 0.18f, 0.20f));
        }

        // Boulevard 20m painted markings: double-yellow center refuge median + dashed white lane dividers.
        private void EmitBoulevardMedianAndLaneLines(
            float cx, float cz, float deckY, float rx, float rz, Vector3 rightVec, Vector3 upVec, Vector3 fwdVec,
            float len3D, float travelHalf, int k, List<Transform3D> fogXf, List<Color> fogCol)
        {
            var colYellow = new Color(0.88f, 0.66f, 0.14f); var colDash = new Color(0.90f, 0.90f, 0.87f);
            float cy = Mathf.Max(_ground.Sample(cx, cz) + 0.20f, deckY), laneMid = (0.50f + travelHalf) * 0.5f;
            fogXf.Add(RoadStrip(cx, cy + 0.018f, cz, rightVec, upVec, fwdVec, 0.90f, 0.018f, len3D + 0.06f)); fogCol.Add(new Color(0.25f, 0.26f, 0.28f));
            for (int side = -1; side <= 1; side += 2)
            {
                float yx = cx + rx * (side * 0.44f), yz = cz + rz * (side * 0.44f);
                fogXf.Add(RoadStrip(yx, cy + 0.026f, yz, rightVec, upVec, fwdVec, 0.13f, 0.022f, len3D + 0.06f)); fogCol.Add(colYellow);
                if ((k & 1) != 0) continue;
                float lx = cx + rx * (side * laneMid), lz = cz + rz * (side * laneMid);
                float ly = Mathf.Max(_ground.Sample(lx, lz) + 0.20f, deckY) + 0.024f;
                fogXf.Add(RoadStrip(lx, ly, lz, rightVec, upVec, fwdVec, 0.12f, 0.022f, MathF.Min(2.15f, len3D * 0.75f))); fogCol.Add(colDash);
            }
            if ((k & 1) == 0) { fogXf.Add(RoadStrip(cx, cy + 0.025f, cz, rightVec, upVec, fwdVec, 0.72f, 0.020f, 0.22f)); fogCol.Add(colYellow); }
        }

        // R29-C4 (02 #4): Continuous concrete urban sidewalk + weathered light-grey architectural concrete retaining wall,
        // projecting pale beveled concrete coping cap (+0.06m overhang, 0.10m tall), and galvanized-steel pedestrian
        // guardrail (0.98m top rail + 0.50m mid rail + posts every 2.0m) whenever drop > 0.35m!
        private void EmitUrbanSidewalkApron(
            float cx, float cz, float rx, float rz, int side, float hw, float curbTop, int k,
            Vector3 rightVec, Vector3 upVec, Vector3 fwdVec, float len3D, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float outerTestX = cx + rx * (side * (hw + 2.55f)), outerTestZ = cz + rz * (side * (hw + 2.55f));
            bool wideOk = !InDriveway(outerTestX, outerTestZ) && (_fields == null || !_fields.InsideBuilding(outerTestX, outerTestZ, 0.20f));
            float apronW = wideOk ? 2.30f : 1.06f;
            float apronOff = hw + (wideOk ? 1.50f : 0.88f);
            float ax = cx + rx * (side * apronOff), az = cz + rz * (side * apronOff);
            if (InDriveway(ax, az) || (_fields != null && _fields.InsideBuilding(ax, az, 0.15f))) return;

            float ag = _ground.Sample(ax, az);
            float top = Mathf.Max(curbTop - 0.015f, ag + 0.385f);
            float outerOff = apronOff + apronW * 0.5f;
            float ox = cx + rx * (side * outerOff), oz = cz + rz * (side * outerOff);
            float ox2 = cx + rx * (side * (outerOff + 0.45f)), oz2 = cz + rz * (side * (outerOff + 0.45f));
            float outerG = Mathf.Min(_ground.Sample(ox, oz), _ground.Sample(ox2, oz2));
            float drop = top - outerG;
            float bot = Mathf.Min(ag, outerG) - 0.35f;

            // Top concrete paving slab (0.20m thick)
            float slabBot = Mathf.Max(bot, top - 0.20f);
            curbXf.Add(RoadStrip(ax, (top + slabBot) * 0.5f, az, rightVec, upVec, fwdVec, apronW, top - slabBot, len3D + 0.06f));
            curbCol.Add(((k + (side > 0 ? 1 : 0)) & 1) == 0 ? new Color(0.50f, 0.49f, 0.46f) : new Color(0.46f, 0.45f, 0.43f));

            // Weathered light-grey architectural concrete retaining wall beneath paving down into ground (zero pitch-black drop!)
            float wallTop = top - 0.14f;
            if (wallTop > bot + 0.04f)
            {
                curbXf.Add(RoadStrip(ax, (wallTop + bot) * 0.5f, az, rightVec, upVec, fwdVec, apronW, wallTop - bot, len3D + 0.06f));
                curbCol.Add(new Color(0.56f, 0.55f, 0.52f));
            }

            // Projecting pale beveled concrete coping cap along outer pedestrian edge (+0.06m overhang, 0.10m tall)
            bool edgeFree = !InDriveway(ox, oz) && (_fields == null || !_fields.InsideBuilding(ox, oz, 0.06f));
            if (!edgeFree) return;

            float capOff = outerOff - 0.06f; // width 0.24m -> outer face overhangs +0.06m beyond outerOff
            float capX = cx + rx * (side * capOff), capZ = cz + rz * (side * capOff);
            var copingCol = new Color(0.66f, 0.65f, 0.62f);
            curbXf.Add(RoadStrip(capX, top - 0.03f, capZ, rightVec, upVec, fwdVec, 0.24f, 0.10f, len3D + 0.06f));
            curbCol.Add(copingCol);
            curbXf.Add(RoadStrip(cx + rx * (side * (outerOff - 0.07f)), top - 0.10f, cz + rz * (side * (outerOff - 0.07f)), rightVec, upVec, fwdVec, 0.18f, 0.04f, len3D + 0.06f));
            curbCol.Add(copingCol.Darkened(0.06f));

            if (drop > 0.35f)
                EmitSidewalkGuardrail(cx + rx * (side * (outerOff - 0.08f)), top, cz + rz * (side * (outerOff - 0.08f)), rightVec, upVec, fwdVec, len3D, curbXf, curbCol);
        }

        private static void EmitSidewalkGuardrail(
            float rx0, float topY, float rz0, Vector3 rightVec, Vector3 upVec, Vector3 fwdVec,
            float len3D, List<Transform3D> xf, List<Color> col)
        {
            var steelDark = new Color(0.24f, 0.26f, 0.29f);
            var steelCap = new Color(0.32f, 0.35f, 0.38f);
            xf.Add(RoadStrip(rx0, topY + 0.98f, rz0, rightVec, upVec, fwdVec, 0.06f, 0.055f, len3D + 0.06f));
            col.Add(steelCap);
            xf.Add(RoadStrip(rx0, topY + 0.50f, rz0, rightVec, upVec, fwdVec, 0.045f, 0.045f, len3D + 0.06f));
            col.Add(steelDark);
            int posts = Math.Max(1, (int)MathF.Round(len3D / 2.0f));
            for (int p = 0; p < posts; p++)
            {
                float along = posts == 1 ? 0f : -len3D * 0.5f + ((p + 0.5f) / posts) * len3D;
                float px = rx0 + fwdVec.X * along, py = topY + fwdVec.Y * along, pz = rz0 + fwdVec.Z * along;
                xf.Add(RoadStrip(px, py + 0.51f, pz, rightVec, upVec, fwdVec, 0.055f, 1.02f, 0.055f));
                col.Add(steelDark);
            }
        }

        // Periodic urban curbside street furniture (red fire hydrant, blue mailbox, green street bin) behind the raised curb.
        private void EmitCurbStreetFixture(float x, float z, float deckY, int slot, Vector3 r, Vector3 u, Vector3 f, List<Transform3D> xf, List<Color> col)
        {
            if (InDriveway(x, z) || (_fields != null && _fields.InsideBuilding(x, z, 0.25f))) return;
            float baseY = Mathf.Max(_ground.Sample(x, z) + 0.38f, deckY + 0.17f);
            int kind = Math.Abs(slot) % 3;
            if (kind == 0) { xf.Add(RoadStrip(x, baseY + 0.36f, z, r, u, f, 0.24f, 0.72f, 0.24f)); col.Add(new Color(0.72f, 0.17f, 0.15f)); xf.Add(RoadStrip(x, baseY + 0.52f, z, r, u, f, 0.38f, 0.12f, 0.14f)); col.Add(new Color(0.82f, 0.82f, 0.80f)); }
            else if (kind == 1) { xf.Add(RoadStrip(x, baseY + 0.56f, z, r, u, f, 0.46f, 1.12f, 0.44f)); col.Add(new Color(0.18f, 0.31f, 0.56f)); xf.Add(RoadStrip(x, baseY + 1.02f, z, r, u, f, 0.50f, 0.16f, 0.48f)); col.Add(new Color(0.13f, 0.23f, 0.44f)); }
            else { xf.Add(RoadStrip(x, baseY + 0.44f, z, r, u, f, 0.50f, 0.88f, 0.50f)); col.Add(new Color(0.19f, 0.30f, 0.22f)); xf.Add(RoadStrip(x, baseY + 0.90f, z, r, u, f, 0.54f, 0.10f, 0.54f)); col.Add(new Color(0.24f, 0.26f, 0.28f)); }
        }

        private static bool IsPolylineWithinUrbanRange(Zombera.World.Roads.RoadPolyline road, Vector2 focus, Vector2 cpCenter, bool hasCarpark, Vector2 townAnchor, float maxDist2)
        {
            var pts = road.pointsXZ; int n = pts.Count;
            int[] probe = { 0, n / 4, n / 2, (3 * n) / 4, n - 1 };
            for (var i = 0; i < probe.Length; i++)
            {
                var p = pts[probe[i]];
                if ((p.x - focus.X) * (p.x - focus.X) + (p.y - focus.Y) * (p.y - focus.Y) <= maxDist2) return true;
                if ((p.x - townAnchor.X) * (p.x - townAnchor.X) + (p.y - townAnchor.Y) * (p.y - townAnchor.Y) <= maxDist2) return true;
                if (hasCarpark && (p.x - cpCenter.X) * (p.x - cpCenter.X) + (p.y - cpCenter.Y) * (p.y - cpCenter.Y) <= maxDist2) return true;
            }
            return false;
        }

        // Samples the true rendered ZomberaRoads deck height (max(terrain, road.profileY) + 0.22m) at (x, z).
        private float SampleNearestRoadDeckY(float x, float z)
        {
            float rawG = _ground.Sample(x, z);
            var near = _scene?.QueryPolylinesNear(x, z, 18f);
            if (near == null || near.Count == 0) return rawG + 0.22f;
            float bestD2 = float.MaxValue, bestProfY = rawG;
            for (var i = 0; i < near.Count; i++)
            {
                var r = near[i]; var pts = r?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                bool hasProf = r.profileY != null && r.profileY.Count == pts.Count;
                for (var s = 0; s + 1 < pts.Count; s++)
                {
                    float sx = pts[s + 1].x - pts[s].x, sz = pts[s + 1].y - pts[s].y, l2 = sx * sx + sz * sz;
                    float t = l2 > 1e-6f ? Math.Clamp(((x - pts[s].x) * sx + (z - pts[s].y) * sz) / l2, 0f, 1f) : 0f;
                    float dx = x - (pts[s].x + sx * t), dz = z - (pts[s].y + sz * t), d2 = dx * dx + dz * dz;
                    if (d2 >= bestD2) continue;
                    bestD2 = d2; bestProfY = hasProf ? Mathf.Lerp(r.profileY[s], r.profileY[s + 1], t) : rawG;
                }
            }
            return Mathf.Max(rawG, bestProfY) + 0.22f;
        }

        private static void EmitStormDrainGrate(float x, float y, float z, Vector3 right, Vector3 up, Vector3 fwd, List<Transform3D> xf, List<Color> col)
        {
            xf.Add(RoadStrip(x, y, z, right, up, fwd, 0.42f, 0.022f, 0.82f)); col.Add(new Color(0.11f, 0.12f, 0.14f));
            var barCol = new Color(0.30f, 0.32f, 0.35f);
            for (var b = -2; b <= 2; b++) { float off = b * 0.15f; xf.Add(RoadStrip(x + fwd.X * off, y + fwd.Y * off + 0.010f, z + fwd.Z * off, right, up, fwd, 0.36f, 0.014f, 0.055f)); col.Add(barCol); }
        }

        private bool IsInsideIntersectingRoad(Zombera.World.Roads.RoadPolyline selfRoad, float x, float z)
        {
            var near = _scene.QueryPolylinesNear(x, z, 14f);
            if (near == null) return false;
            for (var i = 0; i < near.Count; i++)
            {
                var other = near[i];
                if (ReferenceEquals(other, selfRoad) || other?.pointsXZ == null) continue;
                float ohw = (other.widthMeters > 0f ? other.widthMeters * 0.5f : 3.5f) + 0.65f, ohw2 = ohw * ohw;
                var opts = other.pointsXZ;
                for (var s = 0; s + 1 < opts.Count; s++)
                    if (DistSqToSeg2D(x, z, opts[s].x, opts[s].y, opts[s + 1].x, opts[s + 1].y) < ohw2) return true;
            }
            return false;
        }

        private static float DistSqToSeg2D(float px, float pz, float ax, float az, float bx, float bz)
        {
            float sx = bx - ax, sz = bz - az, l2 = sx * sx + sz * sz;
            float t = l2 > 1e-6f ? Math.Clamp(((px - ax) * sx + (pz - az) * sz) / l2, 0f, 1f) : 0f;
            float dx = px - (ax + sx * t), dz = pz - (az + sz * t);
            return dx * dx + dz * dz;
        }

        private static Transform3D RoadStrip(float x, float y, float z, Vector3 right, Vector3 up, Vector3 fwd, float w, float h, float len) =>
            new(new Basis(right * w, up * MathF.Max(0.01f, h), fwd * len), new Vector3(x, y, z));
    }
}
