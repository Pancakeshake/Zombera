// GodotStreetscapeDresser.AbandonedCurb.cs — R27-A2 authentic abandoned curbside street life &
// wide-boulevard road markings: stranded delivery vans (headlights/mirrors/hubcaps/ajar rear doors),
// weathered parked sedans, slatted timber shipping crates, folded olive/slate canvas tarps, true
// 3-tier tapered reflective traffic cones, metallic wire-frame shopping carts, plus boulevard
// double-yellow dividers, 2-lane-per-side markings, and continuous urban concrete sidewalk aprons.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private void TryStageAbandonedCurbsideVignette(
            float cx, float cz, float wide, float wallToRoadEdge, float roadHalfW,
            Vector3 wRight, Vector3 wOut, int wordIdx, float townX, float townZ,
            List<Vector2> vehicleAnchors, List<Vector2> cartAnchors, ShopfrontBuffers buf)
        {
            float dtx = cx - townX, dtz = cz - townZ;
            float dTownSq = dtx * dtx + dtz * dtz;
            if (dTownSq < 12f * 12f || dTownSq > 140f * 140f) return;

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
                return;
            }

            if (vehicleAnchors.Count >= 22 || roadHalfW < 3.7f || wallToRoadEdge < 1.1f || wide < 6.0f) return;
            // Keep CAFE/DELI directly behind 05-combat-action's central duel clean of extra parked vehicles
            if ((wordIdx == 3 || wordIdx == 6) && dTownSq < 34f * 34f) return;
            float bayOut = wallToRoadEdge + (roadHalfW >= 7.5f ? 1.72f : 1.32f); // squarely inside 3.3m or 2.45m parking bay
            float bayX = cx + wOut.X * bayOut, bayZ = cz + wOut.Z * bayOut;
            if (HasAnchorWithin(vehicleAnchors, bayX, bayZ, 13.5f) || InDriveway(bayX, bayZ)) return;

            float roadY = SampleNearestRoadDeckY(bayX, bayZ);
            // Guarantee authentic stranded vehicles right along 07 #16 (BAKERY=van, CHEMIST=low sedan) & alternate along strip
            int mode = wordIdx == 2 ? 0 : wordIdx == 5 ? 1 : (vehicleAnchors.Count % 3);
            if (mode == 0)
            {
                EmitDeliveryVan(cx, roadY, cz, bayOut, wRight, wOut, buf);
                EmitSlattedCargoCluster(cx, roadY, cz, bayOut, -3.15f, wRight, wOut, withTarp: true, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 0.78f, -4.15f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 0.92f, -1.65f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 0.74f, 2.75f, wRight, wOut, buf);
            }
            else if (mode == 1)
            {
                Color bodyCol = wordIdx == 5 ? new Color(0.24f, 0.32f, 0.42f) : new Color(0.56f, 0.59f, 0.62f);
                EmitParkedSedan(cx, roadY, cz, bayOut, wRight, wOut, bodyCol, buf);
                EmitSlattedCrate(cx, roadY, cz, bayOut - 0.35f, -2.95f, 0.68f, 0.52f, 0.56f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 0.76f, -3.55f, wRight, wOut, buf);
                EmitTrafficCone(cx, roadY, cz, bayOut + 0.72f, 2.65f, wRight, wOut, buf);
                // On wide 20m boulevard outside CHEMIST, also tuck a silver sedan into the opposite curbside bay (02 foreground scale!)
                if (wordIdx == 5 && roadHalfW >= 7.5f)
                    TryStageOppositeBaySedan(cx, cz, wallToRoadEdge + roadHalfW * 2f - 1.72f, wRight, wOut, townX, townZ, vehicleAnchors, buf);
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

        private void TryStageOppositeBaySedan(
            float cx, float cz, float oppOut, Vector3 wRight, Vector3 wOut, float townX, float townZ,
            List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            float ox = cx + wOut.X * oppOut, oz = cz + wOut.Z * oppOut;
            float dtx = ox - townX, dtz = oz - townZ;
            if (dtx * dtx + dtz * dtz < 18f * 18f) return;
            if (HasAnchorWithin(vehicleAnchors, ox, oz, 13.5f) || InDriveway(ox, oz)) return;
            if (_fields != null && _fields.InsideBuilding(ox, oz, 1.8f)) return;
            float oppY = SampleNearestRoadDeckY(ox, oz);
            EmitParkedSedan(ox, oppY, oz, 0f, -wRight, -wOut, new Color(0.56f, 0.60f, 0.64f), buf);
            vehicleAnchors.Add(new Vector2(ox, oz));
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

        // Weathered boxy delivery van with cab, tinted windshield, headlights, grille, side mirrors, hubcaps & ajar rear door.
        private static void EmitDeliveryVan(float cx, float y, float cz, float bayOut, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var vanBody = new Color(0.84f, 0.83f, 0.79f);
            var trimDark = new Color(0.24f, 0.27f, 0.31f);
            var rustBand = new Color(0.42f, 0.28f, 0.20f);
            var cabGlass = new Color(0.10f, 0.15f, 0.21f);
            var tire = new Color(0.10f, 0.11f, 0.12f);
            var hub = new Color(0.68f, 0.70f, 0.73f);

            AddPropBox(buf, WallBox(cx, y, cz, r, o, 3.45f, 1.76f, 1.98f, 1.24f, bayOut, -0.55f), vanBody);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 3.48f, 0.22f, 2.00f, 0.50f, bayOut, -0.55f), rustBand);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 3.30f, 0.08f, 1.84f, 2.14f, bayOut, -0.55f), vanBody.Darkened(0.08f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.40f, 1.38f, 1.90f, 1.05f, bayOut, 1.78f), vanBody.Darkened(0.05f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.44f, 0.56f, 1.72f, 1.38f, bayOut, 2.26f), cabGlass);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.78f, 0.50f, 1.94f, 1.38f, bayOut, 1.66f), cabGlass);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.12f, 0.30f, 1.08f, 0.74f, bayOut, 2.46f), trimDark);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.20f, 0.22f, 1.96f, 0.44f, bayOut, 2.48f), tire);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.22f, 0.16f, 1.96f, 0.40f, bayOut, -2.30f), trimDark);
            for (int sz = -1; sz <= 1; sz += 2)
            {
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.10f, 0.16f, 0.28f, 0.76f, bayOut + sz * 0.68f, 2.47f), new Color(0.94f, 0.90f, 0.74f));
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, 0.18f, 0.26f, 0.70f, bayOut + sz * 0.72f, -2.30f), new Color(0.76f, 0.20f, 0.14f));
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.10f, 0.22f, 0.18f, 1.32f, bayOut + sz * 1.06f, 2.02f), tire);
                for (int wx = -1; wx <= 1; wx += 2)
                {
                    float wl = wx > 0 ? 1.72f : -1.55f;
                    AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.68f, 0.68f, 0.28f, 0.34f, bayOut + sz * 0.88f, wl), tire);
                    AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.34f, 0.34f, 0.31f, 0.34f, bayOut + sz * 0.88f, wl), hub);
                }
            }
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.86f, 1.58f, 0.09f, 1.18f, bayOut - 0.92f, -2.62f), vanBody.Darkened(0.09f));
        }

        // Low-profile weathered urban sedan parked parallel in curbside bay (keeps shop windows unobstructed in 02!).
        private static void EmitParkedSedan(float cx, float y, float cz, float bayOut, Vector3 r, Vector3 o, Color paint, ShopfrontBuffers buf)
        {
            var glass = new Color(0.10f, 0.14f, 0.19f);
            var tire = new Color(0.10f, 0.11f, 0.12f);
            var hub = new Color(0.68f, 0.70f, 0.72f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 4.36f, 0.64f, 1.84f, 0.58f, bayOut, 0f), paint);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 2.18f, 0.52f, 1.64f, 1.14f, bayOut, -0.14f), paint.Lightened(0.04f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.96f, 0.40f, 1.68f, 1.12f, bayOut, -0.14f), glass);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 2.24f, 0.38f, 1.48f, 1.11f, bayOut, -0.14f), glass);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.18f, 0.22f, 1.86f, 0.40f, bayOut, 2.20f), tire);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.18f, 0.22f, 1.86f, 0.40f, bayOut, -2.20f), tire);
            for (int sz = -1; sz <= 1; sz += 2)
            {
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, 0.14f, 0.30f, 0.64f, bayOut + sz * 0.62f, 2.19f), new Color(0.92f, 0.88f, 0.74f));
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, 0.14f, 0.32f, 0.64f, bayOut + sz * 0.62f, -2.19f), new Color(0.72f, 0.16f, 0.14f));
                for (int wx = -1; wx <= 1; wx += 2)
                {
                    float wl = wx * 1.34f;
                    AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.60f, 0.60f, 0.26f, 0.30f, bayOut + sz * 0.84f, wl), tire);
                    AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.30f, 0.30f, 0.29f, 0.30f, bayOut + sz * 0.84f, wl), hub);
                }
            }
        }

        // Authentic weathered-timber slatted wooden shipping crate (dark core + corner posts + horizontal rails — zero solid blocks!).
        private static void EmitSlattedCrate(float cx, float y, float cz, float outM, float lat, float w, float h, float d, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var darkCore = new Color(0.28f, 0.21f, 0.14f);
            var pineA = new Color(0.55f, 0.43f, 0.29f);
            var pineB = new Color(0.47f, 0.36f, 0.24f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w - 0.06f, h - 0.04f, d - 0.06f, h * 0.5f, outM, lat), darkCore);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w, 0.08f, d, 0.04f, outM, lat), pineB);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w, 0.08f, d, h * 0.50f, outM, lat), pineA);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w, 0.08f, d, h - 0.04f, outM, lat), pineB);
            for (int sx = -1; sx <= 1; sx += 2)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.07f, h, d + 0.01f, h * 0.5f, outM, lat + sx * (w * 0.5f - 0.035f)), pineA);
        }

        private static void EmitSlattedCargoCluster(float cx, float y, float cz, float bayOut, float lat, Vector3 r, Vector3 o, bool withTarp, ShopfrontBuffers buf)
        {
            var palletWood = new Color(0.44f, 0.33f, 0.20f);
            // Wooden pallet with visible fork runners + deck slats
            for (int k = -1; k <= 1; k++)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.24f, 0.07f, 0.14f, 0.035f, bayOut - 0.18f + k * 0.42f, lat), palletWood.Darkened(0.12f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.28f, 0.04f, 1.04f, 0.09f, bayOut - 0.18f, lat), palletWood);
            EmitSlattedCrate(cx, y + 0.11f, cz, bayOut - 0.30f, lat - 0.24f, 0.66f, 0.54f, 0.58f, r, o, buf);
            EmitSlattedCrate(cx, y + 0.11f, cz, bayOut + 0.12f, lat + 0.30f, 0.54f, 0.42f, 0.48f, r, o, buf);
            if (withTarp)
            {
                // Muted weathered olive/slate folded canvas tarp draped naturally over pallet (ZERO neon blue!)
                AddPropBox(buf, WallBox(cx, y + 0.65f, cz, r, o, 0.78f, 0.09f, 0.68f, 0.045f, bayOut - 0.26f, lat - 0.18f), new Color(0.32f, 0.37f, 0.34f));
                AddPropBox(buf, WallBox(cx, y + 0.44f, cz, r, o, 0.68f, 0.38f, 0.06f, 0.0f, bayOut + 0.07f, lat - 0.18f), new Color(0.25f, 0.30f, 0.28f));
            }
        }

        // True 3-tier tapered safety traffic cone on wide dark-rubber base with crisp white reflective collar band.
        private static void EmitTrafficCone(float cx, float y, float cz, float outM, float lat, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var coneCol = new Color(0.84f, 0.36f, 0.10f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.04f, 0.36f, 0.02f, outM, lat), new Color(0.11f, 0.12f, 0.13f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.22f, 0.20f, 0.22f, 0.14f, outM, lat), coneCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.15f, 0.20f, 0.15f, 0.34f, outM, lat), coneCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.165f, 0.09f, 0.165f, 0.36f, outM, lat), new Color(0.92f, 0.92f, 0.90f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, 0.18f, 0.08f, 0.53f, outM, lat), coneCol);
        }

        // Metallic wire-frame shopping cart (thin chrome perimeter rails, dark casters & red push handle — zero solid blocks!).
        private static void EmitShoppingCart(float cx, float y, float cz, float outM, float lat, float yawRad, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var rRot = r * c + o * s;
            var oRot = -r * s + o * c;
            float ax = cx + o.X * outM + r.X * lat, az = cz + o.Z * outM + r.Z * lat;
            var chrome = new Color(0.72f, 0.75f, 0.78f);
            var darkRail = new Color(0.24f, 0.26f, 0.29f);
            var wheel = new Color(0.11f, 0.12f, 0.13f);

            for (int lx = -1; lx <= 1; lx += 2)
                for (int lz = -1; lz <= 1; lz += 2)
                {
                    AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.10f, 0.10f, 0.06f, 0.05f, lz * 0.22f, lx * 0.34f), wheel);
                    AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.035f, 0.74f, 0.035f, 0.48f, lz * 0.24f, lx * 0.36f), chrome);
                }
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.74f, 0.035f, 0.48f, 0.16f, 0f, 0f), darkRail);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.76f, 0.04f, 0.50f, 0.46f, 0f, 0f), chrome);
            for (int lz = -1; lz <= 1; lz += 2)
                AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.76f, 0.04f, 0.035f, 0.84f, lz * 0.24f, 0f), chrome);
            for (int lx = -1; lx <= 1; lx += 2)
                AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.035f, 0.04f, 0.50f, 0.84f, 0f, lx * 0.37f), chrome);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.055f, 0.06f, 0.52f, 0.94f, 0f, -0.40f), new Color(0.76f, 0.18f, 0.15f));
        }

        private static void EmitMarketCartCluster(float cx, float y, float cz, float wide, float cartOut, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float baseLat = MathF.Min(wide * 0.34f, 2.85f);
            EmitShoppingCart(cx, y, cz, cartOut, baseLat, -0.26f, r, o, buf);
            EmitShoppingCart(cx, y, cz, cartOut - 0.14f, baseLat + 0.92f, 0.18f, r, o, buf);
            EmitShoppingCart(cx, y, cz, cartOut + 0.08f, -baseLat, 0.62f, r, o, buf);
            EmitSlattedCrate(cx, y, cz, cartOut - 0.28f, -baseLat - 0.92f, 0.64f, 0.44f, 0.48f, r, o, buf);
            EmitSlattedCrate(cx, y, cz, cartOut - 0.12f, baseLat - 0.92f, 0.54f, 0.38f, 0.44f, r, o, buf);
        }

        private static void EmitCurbDumpster(float cx, float y, float cz, float outM, float lat, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.48f, 1.04f, 1.00f, 0.52f, outM, lat), new Color(0.16f, 0.28f, 0.21f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.54f, 0.10f, 1.06f, 1.08f, outM, lat), new Color(0.11f, 0.12f, 0.13f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.52f, 0.12f, 1.04f, 0.42f, outM, lat), new Color(0.12f, 0.22f, 0.17f));
        }

        // R28-A2 (07 #15): Shop-specific doorway delivery/evacuation props directly on the concrete pavement (out = 0.75..1.85m),
        // keeping doors 100% passable while bringing interrupted commercial trade right onto BAKERY/HARDWARE/CHEMIST doorways!
        private static void EmitEntranceDeliveryProps(
            float cx, float walkY, float cz, float wide, float maxWalkOut,
            Vector3 wRight, Vector3 wOut, int wordIdx, in ShopArchetype arch, ShopfrontBuffers buf)
        {
            if (wide < 5.4f || maxWalkOut < 1.85f) return;
            float doorSide = MathF.Min(wide * 0.25f, arch.DoorWidth * 0.5f + 0.94f);
            float outNear = MathF.Min(1.22f, maxWalkOut - 0.55f);
            float outMid = MathF.Min(1.62f, maxWalkOut - 0.35f);

            // Dark rubber commercial welcome mat right at base of storefront entrance
            AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, MathF.Min(1.45f, arch.DoorWidth), 0.025f, 0.64f, 0.014f, MathF.Min(1.52f, maxWalkOut - 0.42f), 0f), new Color(0.16f, 0.17f, 0.18f));

            if (wordIdx == 2 || wordIdx == 7) // BAKERY & HARDWARE — stacked slatted delivery crates, hand-truck dolly & burlap flour/supply sacks!
            {
                EmitSlattedCrate(cx, walkY, cz, outNear, -doorSide, 0.66f, 0.48f, 0.52f, wRight, wOut, buf);
                EmitSlattedCrate(cx, walkY + 0.48f, cz, outNear - 0.04f, -doorSide + 0.06f, 0.52f, 0.38f, 0.44f, wRight, wOut, buf);
                EmitDeliveryHandTruck(cx, walkY, cz, outMid, -doorSide - 0.54f, wRight, wOut, buf);
                // Plump stacked tan/cream canvas flour & supply sacks leaning beside the opposite side of entrance
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.52f, 0.30f, 0.36f, 0.15f, outNear, doorSide), new Color(0.74f, 0.67f, 0.52f));
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.46f, 0.26f, 0.32f, 0.41f, outNear - 0.03f, doorSide + 0.04f), new Color(0.68f, 0.61f, 0.46f));
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.40f, 0.44f, 0.30f, 0.22f, outNear + 0.06f, doorSide + 0.48f), new Color(0.70f, 0.63f, 0.48f));
            }
            else if (wordIdx == 5 || wordIdx == 1) // CHEMIST & CLINIC — displaced angled pharmacy display stand, spilled med cartons & upright trash bin!
            {
                EmitDisplacedPharmacyStand(cx, walkY, cz, outMid, -doorSide - 0.10f, 0.36f, wRight, wOut, arch.AwningA, buf);
                // Spilled white-and-teal medical supply cartons beside the displaced stand
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.48f, 0.34f, 0.40f, 0.17f, outNear, -doorSide + 0.58f), new Color(0.84f, 0.86f, 0.88f));
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.49f, 0.08f, 0.41f, 0.24f, outNear, -doorSide + 0.58f), new Color(0.18f, 0.46f, 0.72f));
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.38f, 0.24f, 0.32f, 0.12f, outMid + 0.12f, -doorSide + 0.46f), new Color(0.74f, 0.76f, 0.78f));
                // Upright dark commercial trash bin flanking the opposite side of entrance
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.48f, 0.82f, 0.48f, 0.41f, outMid, doorSide), new Color(0.20f, 0.22f, 0.25f));
                AddPropBox(buf, WallBox(cx, walkY, cz, wRight, wOut, 0.52f, 0.10f, 0.52f, 0.86f, outMid, doorSide), new Color(0.32f, 0.34f, 0.37f));
            }
        }

        private static void EmitDeliveryHandTruck(float cx, float y, float cz, float outM, float lat, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var redSteel = new Color(0.68f, 0.18f, 0.15f);
            var wheel = new Color(0.11f, 0.12f, 0.13f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.42f, 0.04f, 0.32f, 0.04f, outM + 0.12f, lat), new Color(0.24f, 0.26f, 0.28f));
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.04f, 1.16f, 0.04f, 0.62f, outM - 0.04f, lat + sx * 0.18f), redSteel);
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, 0.22f, 0.22f, 0.11f, outM - 0.12f, lat + sx * 0.22f), wheel);
            }
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.40f, 0.05f, 0.05f, 1.18f, outM - 0.06f, lat), redSteel);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.38f, 0.05f, 0.04f, 0.54f, outM - 0.03f, lat), redSteel);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.42f, 0.28f, 0.27f, outM + 0.12f, lat), new Color(0.64f, 0.50f, 0.32f));
        }

        private static void EmitDisplacedPharmacyStand(
            float cx, float y, float cz, float outM, float lat, float yawRad, Vector3 r, Vector3 o, Color accentCol, ShopfrontBuffers buf)
        {
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var rRot = r * c + o * s;
            var oRot = -r * s + o * c;
            float ax = cx + o.X * outM + r.X * lat, az = cz + o.Z * outM + r.Z * lat;
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.68f, 1.06f, 0.14f, 0.54f, 0f, 0f), new Color(0.20f, 0.24f, 0.30f));
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.58f, 0.88f, 0.17f, 0.56f, 0f, 0f), new Color(0.88f, 0.90f, 0.92f));
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.58f, 0.18f, 0.18f, 0.88f, 0f, 0f), accentCol);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.28f, 0.09f, 0.19f, 0.54f, 0f, 0f), new Color(0.78f, 0.14f, 0.14f));
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.09f, 0.28f, 0.19f, 0.54f, 0f, 0f), new Color(0.78f, 0.14f, 0.14f));
        }

        // Boulevard 20m painted markings: double-yellow center refuge median + dashed white lane dividers (zero plank wear quads!).
        private void EmitBoulevardMedianAndLaneLines(
            float cx, float cz, float deckY, float rx, float rz, Vector3 rightVec, Vector3 upVec, Vector3 fwdVec,
            float len3D, float travelHalf, int k, List<Transform3D> fogXf, List<Color> fogCol)
        {
            var colYellow = new Color(0.88f, 0.66f, 0.14f);
            var colMask = new Color(0.25f, 0.26f, 0.28f);
            var colDash = new Color(0.90f, 0.90f, 0.87f);
            float cy = Mathf.Max(_ground.Sample(cx, cz) + 0.20f, deckY);
            fogXf.Add(RoadStrip(cx, cy + 0.018f, cz, rightVec, upVec, fwdVec, 0.90f, 0.018f, len3D + 0.06f));
            fogCol.Add(colMask);
            float laneMid = (0.50f + travelHalf) * 0.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                float yx = cx + rx * (side * 0.44f), yz = cz + rz * (side * 0.44f);
                fogXf.Add(RoadStrip(yx, cy + 0.026f, yz, rightVec, upVec, fwdVec, 0.13f, 0.022f, len3D + 0.06f));
                fogCol.Add(colYellow);
                if ((k & 1) == 0)
                {
                    float lx = cx + rx * (side * laneMid), lz = cz + rz * (side * laneMid);
                    float ly = Mathf.Max(_ground.Sample(lx, lz) + 0.20f, deckY) + 0.024f;
                    fogXf.Add(RoadStrip(lx, ly, lz, rightVec, upVec, fwdVec, 0.12f, 0.022f, MathF.Min(2.15f, len3D * 0.75f)));
                    fogCol.Add(colDash);
                }
            }
            if ((k & 1) == 0)
            {
                fogXf.Add(RoadStrip(cx, cy + 0.025f, cz, rightVec, upVec, fwdVec, 0.72f, 0.020f, 0.22f));
                fogCol.Add(colYellow);
            }
        }

        // Continuous weathered warm-grey concrete urban sidewalk behind curbstone (so white crosswalks pop brighter than every sidewalk!).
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
            float top = Mathf.Max(curbTop - 0.015f, ag + 0.385f), bot = ag - 0.18f;
            curbXf.Add(RoadStrip(ax, (top + bot) * 0.5f, az, rightVec, upVec, fwdVec, apronW, top - bot, len3D + 0.06f));
            curbCol.Add(((k + (side > 0 ? 1 : 0)) & 1) == 0 ? new Color(0.50f, 0.49f, 0.46f) : new Color(0.46f, 0.45f, 0.43f));
        }

        // Periodic urban curbside street furniture (red fire hydrant, blue mailbox, green street bin) behind the raised curb.
        private void EmitCurbStreetFixture(
            float x, float z, float deckY, int slot, Vector3 r, Vector3 u, Vector3 f, List<Transform3D> xf, List<Color> col)
        {
            if (InDriveway(x, z) || (_fields != null && _fields.InsideBuilding(x, z, 0.25f))) return;
            float baseY = Mathf.Max(_ground.Sample(x, z) + 0.38f, deckY + 0.17f);
            int kind = Math.Abs(slot) % 3;
            if (kind == 0)
            {
                xf.Add(RoadStrip(x, baseY + 0.36f, z, r, u, f, 0.24f, 0.72f, 0.24f)); col.Add(new Color(0.72f, 0.17f, 0.15f));
                xf.Add(RoadStrip(x, baseY + 0.52f, z, r, u, f, 0.38f, 0.12f, 0.14f)); col.Add(new Color(0.82f, 0.82f, 0.80f));
            }
            else if (kind == 1)
            {
                xf.Add(RoadStrip(x, baseY + 0.56f, z, r, u, f, 0.46f, 1.12f, 0.44f)); col.Add(new Color(0.18f, 0.31f, 0.56f));
                xf.Add(RoadStrip(x, baseY + 1.02f, z, r, u, f, 0.50f, 0.16f, 0.48f)); col.Add(new Color(0.13f, 0.23f, 0.44f));
            }
            else
            {
                xf.Add(RoadStrip(x, baseY + 0.44f, z, r, u, f, 0.50f, 0.88f, 0.50f)); col.Add(new Color(0.19f, 0.30f, 0.22f));
                xf.Add(RoadStrip(x, baseY + 0.90f, z, r, u, f, 0.54f, 0.10f, 0.54f)); col.Add(new Color(0.24f, 0.26f, 0.28f));
            }
        }

        private static bool IsPolylineWithinUrbanRange(
            Zombera.World.Roads.RoadPolyline road, Vector2 focus, Vector2 cpCenter, bool hasCarpark, Vector2 townAnchor, float maxDist2)
        {
            var pts = road.pointsXZ;
            int n = pts.Count;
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
                var r = near[i];
                var pts = r?.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                bool hasProf = r.profileY != null && r.profileY.Count == pts.Count;
                for (var s = 0; s + 1 < pts.Count; s++)
                {
                    float sx = pts[s + 1].x - pts[s].x, sz = pts[s + 1].y - pts[s].y;
                    float l2 = sx * sx + sz * sz;
                    float t = l2 > 1e-6f ? Math.Clamp(((x - pts[s].x) * sx + (z - pts[s].y) * sz) / l2, 0f, 1f) : 0f;
                    float dx = x - (pts[s].x + sx * t), dz = z - (pts[s].y + sz * t);
                    float d2 = dx * dx + dz * dz;
                    if (d2 >= bestD2) continue;
                    bestD2 = d2;
                    bestProfY = hasProf ? Mathf.Lerp(r.profileY[s], r.profileY[s + 1], t) : rawG;
                }
            }
            return Mathf.Max(rawG, bestProfY) + 0.22f;
        }

        private static void EmitStormDrainGrate(
            float x, float y, float z, Vector3 right, Vector3 up, Vector3 fwd, List<Transform3D> xf, List<Color> col)
        {
            xf.Add(RoadStrip(x, y, z, right, up, fwd, 0.42f, 0.022f, 0.82f));
            col.Add(new Color(0.11f, 0.12f, 0.14f));
            var barCol = new Color(0.30f, 0.32f, 0.35f);
            for (var b = -2; b <= 2; b++)
            {
                float off = b * 0.15f;
                xf.Add(RoadStrip(x + fwd.X * off, y + fwd.Y * off + 0.010f, z + fwd.Z * off, right, up, fwd, 0.36f, 0.014f, 0.055f));
                col.Add(barCol);
            }
        }

        private bool IsInsideIntersectingRoad(Zombera.World.Roads.RoadPolyline selfRoad, float x, float z)
        {
            var near = _scene.QueryPolylinesNear(x, z, 14f);
            if (near == null) return false;
            for (var i = 0; i < near.Count; i++)
            {
                var other = near[i];
                if (ReferenceEquals(other, selfRoad) || other?.pointsXZ == null) continue;
                float ohw = (other.widthMeters > 0f ? other.widthMeters * 0.5f : 3.5f) + 0.65f;
                float ohw2 = ohw * ohw;
                var opts = other.pointsXZ;
                for (var s = 0; s + 1 < opts.Count; s++)
                {
                    if (DistSqToSeg2D(x, z, opts[s].x, opts[s].y, opts[s + 1].x, opts[s + 1].y) < ohw2)
                        return true;
                }
            }
            return false;
        }

        private static float DistSqToSeg2D(float px, float pz, float ax, float az, float bx, float bz)
        {
            float sx = bx - ax, sz = bz - az;
            float l2 = sx * sx + sz * sz;
            float t = l2 > 1e-6f ? Math.Clamp(((px - ax) * sx + (pz - az) * sz) / l2, 0f, 1f) : 0f;
            float dx = px - (ax + sx * t), dz = pz - (az + sz * t);
            return dx * dx + dz * dz;
        }

        private static Transform3D RoadStrip(float x, float y, float z, Vector3 right, Vector3 up, Vector3 fwd, float w, float h, float len) =>
            new(new Basis(right * w, up * MathF.Max(0.01f, h), fwd * len), new Vector3(x, y, z));
    }
}
