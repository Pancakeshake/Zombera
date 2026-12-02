// GodotStreetscapeDresser.ResidentialPaths.cs — R35-A1 varied suburban yard landscaping (varied concrete,
// gravel, twin-track & courtyard driveways, clipped dark-green perimeter hedges, cedar decks, flagstone
// patios, raised garden beds) plus paved commercial recessed rear loading courts — ALL batched into
// RoadCurbsAndGutters (ZERO extra draw calls!).
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private static readonly Color HedgeDark = new(0.11f, 0.23f, 0.10f);
        private static readonly Color HedgeMid = new(0.15f, 0.28f, 0.13f);
        private static readonly Color WallCedar = new(0.44f, 0.33f, 0.23f);
        private static readonly Color WallOliveStone = new(0.44f, 0.39f, 0.32f); // harmonizes with R38-C1 olive-cedar fences!
        private static readonly Color PathConcrete = new(0.73f, 0.72f, 0.68f);
        private static readonly Color DriveConcreteA = new(0.75f, 0.74f, 0.70f);
        private static readonly Color DriveConcreteB = new(0.69f, 0.68f, 0.64f);
        private static readonly Color GravelA = new(0.68f, 0.61f, 0.49f);
        private static readonly Color GravelB = new(0.62f, 0.56f, 0.44f);
        private static readonly Color CedarDeck = new(0.58f, 0.33f, 0.18f);
        private static readonly Color TerracottaPatio = new(0.75f, 0.56f, 0.42f);
        private static readonly Color Flagstone = new(0.74f, 0.67f, 0.55f);
        private static readonly Color GardenSoil = new(0.14f, 0.09f, 0.06f);
        private static readonly Color GardenCrop = new(0.16f, 0.49f, 0.14f);
        private static readonly Color GardenBorder = new(0.45f, 0.31f, 0.19f);

        private void EmitResidentialPathsAndDriveways(
            Vector2 townAnchor, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (_scene?.Buildings == null || _ground == null) return;
            const float resMaxDist2 = 880f * 880f; // covers EVERY SE & lower-right residential block in 01-day-overview!
            const float commMaxDist2 = 780f * 780f; // covers top-left secondary coastal commercial strip (01 #1)!
            int lots = 0, courts = 0;

            for (var bi = 0; bi < _scene.Buildings.Count; bi++)
            {
                var b = _scene.Buildings[bi];
                if (TryEmitCommercialLoadingCourt(b, townAnchor, commMaxDist2, curbXf, curbCol)) { courts++; continue; }
                if (!IsDetachedResidentialHouse(b, townAnchor, resMaxDist2)) continue;
                var near = FindNearestPavedRoad(b.X, b.Z, 45f);
                if (near == null) continue;
                var road = near.Value;

                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                var walls = BuildWalls(b);
                var w = walls[FindRoadFacingWall(walls, rdx, rdz)];
                float wallToRoadEdge = (rdx * w.nx + rdz * w.nz) - road.HalfWidth - w.half;
                if (wallToRoadEdge < 1.2f || wallToRoadEdge > 36f) continue;

                float cx = b.X + w.nx * w.half, cz = b.Z + w.nz * w.half;
                var wOut = new Vector3(w.nx, 0f, w.nz);
                var wRight = new Vector3(w.nz, 0f, -w.nx);
                uint h = BuildingKitMatcher.SpatialHash(b.X, b.Z);
                int lotKind = (int)(h % 3u); // synced with R37-C4 shade trees (0=trees, 1=kitchen garden, 2=detached garage+deck)
                float sideSign = ((h >> 8) & 1u) == 0u ? 1f : -1f;

                EmitVariedFrontDrivewayAndPath(lotKind, cx, cz, wRight, wOut, w.wide, wallToRoadEdge, sideSign, curbXf, curbCol);
                EmitPerimeterYardHedges(lotKind, b, cx, cz, wRight, wOut, w.wide, w.half, wallToRoadEdge, sideSign, curbXf, curbCol);
                EmitBackyardDeckOrPatio(lotKind, b, wRight, wOut, w.wide, w.half, sideSign, curbXf, curbCol);
                lots++;
            }

            if (lots > 0 || courts > 0) GD.Print($"[RES_YARDS] lots={lots} commercialCourts={courts}");
        }

        // Three unmistakably distinct 320m-legible residential driveway/entry layouts matching lotKind 0/1/2.
        private void EmitVariedFrontDrivewayAndPath(
            int lotKind, float cx, float cz, Vector3 wRight, Vector3 wOut, float wide,
            float wallToRoad, float sideSign, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float pathEnd = MathF.Max(1.2f, wallToRoad - 1.30f);
            float driveEnd = MathF.Max(1.5f, wallToRoad - 0.16f);
            float driveLat = sideSign * MathF.Min(wide * 0.5f + 0.55f, 7.25f);
            float pathLat = -sideSign * MathF.Min(1.65f, wide * 0.20f);

            if (lotKind == 2)
            {
                // Bold 4.5m wide bright concrete driveway running curb-to-detached-garage + rear turnaround apron!
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat, -8.20f, driveEnd, 4.50f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat - sideSign * 0.85f, -7.80f, -3.60f, 6.20f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.45f, 1.65f, 2.75f, Flagstone, Flagstone, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, 1.55f, pathEnd, 1.50f, PathConcrete, PathConcrete.Darkened(0.03f), curbXf, curbCol);
            }
            else if (lotKind == 1)
            {
                // Planted garden & patio parcel: bright terracotta/flagstone front apron + side garden walk!
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, 0f, -0.45f, MathF.Min(3.40f, pathEnd), MathF.Min(wide * 0.52f, 5.60f), TerracottaPatio, Flagstone, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, MathF.Min(2.9f, pathEnd - 0.4f), pathEnd, 1.60f, Flagstone, Flagstone.Darkened(0.03f), curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat, -0.55f, driveEnd, 3.25f, GravelA, GravelB, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, -sideSign * MathF.Min(wide * 0.5f + 1.15f, 8.2f), -6.2f, 2.5f, 1.65f, TerracottaPatio, Flagstone, curbXf, curbCol);
            }
            else
            {
                // Wooded yard (paired with R38-C3 huge shade trees): neat driveway + curved warm-sandstone entry walk!
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat - sideSign * 0.55f, -0.55f, driveEnd, 3.25f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                float midOut = MathF.Min(pathEnd * 0.50f, 3.2f);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.45f, midOut + 0.45f, 1.55f, Flagstone, Flagstone, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat * 0.20f, midOut, pathEnd, 1.55f, Flagstone, Flagstone.Darkened(0.03f), curbXf, curbCol);
            }
        }

        // Bold 320m-legible clipped dark-green hedges & muted olive-cedar boundary enclosures synced with lotKind 0/1/2.
        private void EmitPerimeterYardHedges(
            int lotKind, WorldSimBuildingMeta b, float cx, float cz, Vector3 wRight, Vector3 wOut,
            float wide, float halfD, float wallToRoad, float sideSign, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float lotHalfW = MathF.Min(wide * 0.5f + 2.5f, 9.45f);
            float frontHedgeOut = MathF.Min(wallToRoad - 1.95f, 6.2f);
            float rearOut = -halfD * 2f - 2.65f;
            float sA = sideSign * lotHalfW, sB = -sideSign * lotHalfW;

            if (lotKind == 0)
            {
                if (frontHedgeOut >= 1.8f)
                    EmitClippedHedgeRun(cx, cz, wRight, wOut, MathF.Min(-sideSign * 0.6f, sB), MathF.Max(-sideSign * 0.6f, sB), frontHedgeOut, frontHedgeOut, 1.20f, 1.34f, HedgeDark, HedgeMid, curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, MathF.Max(0.8f, frontHedgeOut - 0.4f), 1.15f, 1.38f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else if (lotKind == 1)
            {
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sA, sA, rearOut, -0.4f, 0.44f, 1.36f, WallCedar, WallCedar.Darkened(0.06f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, 0.6f, 0.44f, 1.36f, WallCedar, WallCedar.Darkened(0.06f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, -lotHalfW * 0.92f, lotHalfW * 0.92f, rearOut, rearOut, 1.18f, 1.36f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else
            {
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, MathF.Max(0.6f, frontHedgeOut - 0.5f), 1.15f, 1.36f, HedgeDark, HedgeMid, curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, -lotHalfW * 0.92f, lotHalfW * 0.92f, rearOut, rearOut, 0.46f, 1.36f, WallOliveStone, WallOliveStone.Darkened(0.05f), curbXf, curbCol);
            }
            _ = b;
        }

        // Bold 320m-legible deep-yard layouts reaching 3..13 m into fenced residential lots (ALL det=+1, dual-axis tilted):
        // lotKind 0 = broad pale flagstone patio + dark-roofed garden shed + worn stone/gravel path (~35% open grass for trees)
        // lotKind 1 = tilled dark-loam kitchen garden (6.2x4.8m, 3 lush raised beds) + timber shed + gravel access path
        // lotKind 2 = warm cedar deck + concrete courtyard patio + backyard workshop shed + worn access path!
        private void EmitBackyardDeckOrPatio(
            int lotKind, WorldSimBuildingMeta b, Vector3 wRight, Vector3 wOut,
            float wide, float halfD, float sideSign, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float bx = b.X - wOut.X * halfD, bz = b.Z - wOut.Z * halfD;
            var backOut = -wOut;
            bool rearOpen = IsYardSpotClear(bx, bz, wRight, backOut, 0f, 1.9f, 1.4f, 1.2f);
            float sideLat = -sideSign * MathF.Min(wide * 0.5f + 2.45f, 7.65f);
            bool sideOpen = IsYardSpotClear(b.X, b.Z, wRight, backOut, sideLat, 0f, 1.5f, 1.5f);

            if (lotKind == 1)
                EmitKitchenGardenYard(b, bx, bz, wRight, backOut, wide, sideSign, sideLat, rearOpen, sideOpen, curbXf, curbCol);
            else if (lotKind == 2)
                EmitDeckAndWorkshopYard(b, bx, bz, wRight, backOut, wide, sideSign, sideLat, rearOpen, sideOpen, curbXf, curbCol);
            else
                EmitFlagstoneAndShedYard(bx, bz, wRight, backOut, wide, sideSign, rearOpen, curbXf, curbCol);
        }

        private void EmitFlagstoneAndShedYard(
            float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float sideSign, bool rearOpen,
            List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (!rearOpen) return;
            // Broad pale flagstone rear patio + meandering stone/gravel path -> detached dark-roofed garden shed (~35% open lawn kept!)
            float patioW = MathF.Min(wide * 0.66f, 5.60f), patioLat = sideSign * MathF.Min(wide * 0.12f, 1.2f);
            EmitSlopedConcreteStrip(bx, bz, wRight, backOut, patioLat, -0.35f, 3.45f, patioW, Flagstone, PathConcrete, curbXf, curbCol);
            float shedLat = -sideSign * MathF.Min(wide * 0.24f, 2.60f);
            float shedOut = PickClearDepth(bx, bz, wRight, backOut, shedLat, 2.0f, 1.5f, 9.8f, 6.4f);
            if (shedOut > 0f)
            {
                EmitMeanderingYardPath(bx, bz, wRight, backOut, patioLat, shedLat, 3.25f, shedOut - 1.35f, 1.45f, Flagstone, GravelA, curbXf, curbCol);
                EmitBackyardShed(bx, bz, wRight, backOut, shedLat, shedOut, 3.80f, 2.80f, new Color(0.56f, 0.50f, 0.42f), new Color(0.22f, 0.25f, 0.29f), curbXf, curbCol);
            }
            else
            {
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, -patioLat, 3.10f, 6.20f, 1.65f, GravelA, Flagstone, curbXf, curbCol);
            }
        }

        private void EmitKitchenGardenYard(
            WorldSimBuildingMeta b, float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float sideSign,
            float sideLat, bool rearOpen, bool sideOpen, List<Transform3D> curbXf, List<Color> curbCol)
        {
            bool bedPlaced = false;
            if (rearOpen)
            {
                float patioW = MathF.Min(wide * 0.60f, 5.20f), patioLat = sideSign * MathF.Min(wide * 0.14f, 1.4f);
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, patioLat, -0.35f, 2.95f, patioW, TerracottaPatio, Flagstone, curbXf, curbCol);
                float gardenLat = -sideSign * 0.45f;
                float gardenOut = PickClearDepth(bx, bz, wRight, backOut, gardenLat, 3.2f, 2.5f, 6.4f, 0f);
                if (gardenOut > 0f)
                {
                    EmitSlopedConcreteStrip(bx, bz, wRight, backOut, patioLat, 2.80f, gardenOut - 2.25f, 1.55f, GravelA, GravelB, curbXf, curbCol);
                    bedPlaced = EmitTripleBedKitchenGarden(bx, bz, wRight, backOut, gardenLat, gardenOut, MathF.Min(wide * 0.80f, 6.20f), 4.80f, curbXf, curbCol);
                    float shedLat = sideSign * MathF.Min(wide * 0.28f, 3.10f);
                    float shedOut = PickClearDepth(bx, bz, wRight, backOut, shedLat, 2.0f, 1.5f, 11.2f, 9.6f);
                    if (shedOut > 0f)
                    {
                        EmitSlopedConcreteStrip(bx, bz, wRight, backOut, shedLat, gardenOut + 1.4f, shedOut - 1.2f, 1.45f, GravelA, GravelB, curbXf, curbCol);
                        EmitBackyardShed(bx, bz, wRight, backOut, shedLat, shedOut, 3.80f, 2.80f, new Color(0.50f, 0.35f, 0.22f), new Color(0.62f, 0.27f, 0.18f), curbXf, curbCol);
                    }
                }
                else
                {
                    bedPlaced = EmitRaisedGardenBed(bx, bz, wRight, backOut, gardenLat, 3.05f, MathF.Min(wide * 0.72f, 4.40f), 3.00f, curbXf, curbCol);
                }
            }
            if (sideOpen)
            {
                if (!bedPlaced) EmitRaisedGardenBed(b.X, b.Z, wRight, backOut, sideLat, 0.40f, 4.40f, 3.00f, curbXf, curbCol);
                else EmitSlopedConcreteStrip(b.X, b.Z, wRight, backOut, sideLat, -1.60f, 2.60f, 3.20f, TerracottaPatio, Flagstone, curbXf, curbCol);
            }
        }

        private void EmitDeckAndWorkshopYard(
            WorldSimBuildingMeta b, float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float sideSign,
            float sideLat, bool rearOpen, bool sideOpen, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (rearOpen)
            {
                float deckLat = -sideSign * MathF.Min(wide * 0.10f, 1.30f);
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, deckLat, -0.35f, 3.65f, MathF.Min(wide * 0.72f, 6.60f), CedarDeck, CedarDeck.Darkened(0.08f), curbXf, curbCol);
                float courtLat = sideSign * MathF.Min(wide * 0.26f, 3.20f);
                float courtEnd = IsYardSpotClear(bx, bz, wRight, backOut, courtLat, 5.6f, 2.4f, 1.8f) ? 7.35f : 4.45f;
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, courtLat, -0.35f, courtEnd, 4.80f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                float shopLat = -sideSign * MathF.Min(wide * 0.24f, 2.80f);
                float shopOut = PickClearDepth(bx, bz, wRight, backOut, shopLat, 2.3f, 1.7f, 10.6f, 6.8f);
                if (shopOut > 0f)
                {
                    EmitMeanderingYardPath(bx, bz, wRight, backOut, courtLat * 0.5f, shopLat, 3.55f, shopOut - 1.55f, 1.50f, GravelA, PathConcrete, curbXf, curbCol);
                    EmitBackyardShed(bx, bz, wRight, backOut, shopLat, shopOut, 4.40f, 3.20f, new Color(0.60f, 0.58f, 0.54f), new Color(0.27f, 0.37f, 0.46f), curbXf, curbCol);
                }
            }
            else if (sideOpen)
            {
                EmitSlopedConcreteStrip(b.X, b.Z, wRight, backOut, sideLat, -1.80f, 2.80f, 3.60f, CedarDeck, CedarDeck.Darkened(0.08f), curbXf, curbCol);
            }
        }

        private float PickClearDepth(float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float halfW, float halfD, float primaryOut, float fallbackOut)
        {
            if (primaryOut > 0f && IsYardSpotClear(ox, oz, wRight, wOut, lat, primaryOut, halfW, halfD)) return primaryOut;
            if (fallbackOut > 0f && IsYardSpotClear(ox, oz, wRight, wOut, lat, fallbackOut, halfW, halfD)) return fallbackOut;
            return -1f;
        }

        private bool IsYardSpotClear(float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float outDist, float halfW, float halfD)
        {
            if (_fields == null) return true;
            float cx = ox + wRight.X * lat + wOut.X * outDist, cz = oz + wRight.Z * lat + wOut.Z * outDist;
            if (_fields.InsideBuilding(cx, cz, 1.45f) || _fields.RoadEdgeDist(cx, cz) < 1.80f) return false;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float px = cx + wRight.X * (sx * halfW) + wOut.X * (sz * halfD);
                float pz = cz + wRight.Z * (sx * halfW) + wOut.Z * (sz * halfD);
                if (_fields.InsideBuilding(px, pz, 0.35f) || _fields.RoadEdgeDist(px, pz) < 1.35f) return false;
            }
            return true;
        }

        private void EmitMeanderingYardPath(
            float ox, float oz, Vector3 wRight, Vector3 wOut, float lat0, float lat1, float startOut, float endOut,
            float widthM, Color colA, Color colB, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (endOut - startOut < 0.8f) return;
            float midOut = (startOut + endOut) * 0.5f;
            EmitSlopedConcreteStrip(ox, oz, wRight, wOut, lat0, startOut, midOut + 0.55f, widthM, colA, colB, curbXf, curbCol);
            EmitSlopedConcreteStrip(ox, oz, wRight, wOut, lat1, midOut - 0.10f, endOut, widthM, colB, colA, curbXf, curbCol);
            float minLat = MathF.Min(lat0, lat1), maxLat = MathF.Max(lat0, lat1);
            if (maxLat - minLat > 0.6f)
                EmitSlopedConcreteStrip(ox, oz, wRight, wOut, (minLat + maxLat) * 0.5f, midOut - 0.55f, midOut + 0.85f, maxLat - minLat + widthM * 0.7f, colA, colB, curbXf, curbCol);
        }

        // Rich tilled dark-loam kitchen garden (6.2x4.8m) containing 3 distinct lush raised vegetable beds (all det=+1, dual-axis tilted!).
        private bool EmitTripleBedKitchenGarden(
            float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float outDist, float plotW, float plotD,
            List<Transform3D> curbXf, List<Color> curbCol)
        {
            float mx = ox + wRight.X * lat + wOut.X * outDist, mz = oz + wRight.Z * lat + wOut.Z * outDist;
            if (!BuildTiltedYardFrame(mx, mz, wRight, wOut, plotW, plotD, out var r3, out var u3, out var f3, out float topBase)) return false;
            // Rich tilled dark-loam ground plot + timber border framing 3 raised vegetable beds!
            curbXf.Add(RoadStrip(mx, topBase - 0.32f, mz, r3, u3, f3, plotW + 0.40f, 0.90f, plotD + 0.40f)); curbCol.Add(GardenBorder);
            curbXf.Add(RoadStrip(mx, topBase + 0.14f, mz, r3, u3, f3, plotW, 0.22f, plotD)); curbCol.Add(GardenSoil);
            float bedW = (plotW - 0.95f) / 3f, bedD = plotD - 0.65f, stepX = bedW + 0.34f;
            for (int bIdx = -1; bIdx <= 1; bIdx++)
            {
                var bc = new Vector3(mx, topBase + 0.28f, mz) + r3 * (bIdx * stepX);
                curbXf.Add(RoadStrip(bc.X, bc.Y, bc.Z, r3, u3, f3, bedW, 0.22f, bedD)); curbCol.Add(GardenBorder);
                curbXf.Add(RoadStrip(bc.X, bc.Y + 0.14f, bc.Z, r3, u3, f3, bedW * 0.76f, 0.26f, bedD * 0.88f)); curbCol.Add(GardenCrop);
            }
            return true;
        }

        // Plumb vertical backyard garden/workshop shed with deep hillside foundation plinth (det=+1, contrasting roof crest!).
        private void EmitBackyardShed(
            float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float outDist, float sw, float sd,
            Color wallCol, Color roofCol, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float mx = ox + wRight.X * lat + wOut.X * outDist, mz = oz + wRight.Z * lat + wOut.Z * outDist;
            float hw = sw * 0.48f, hd = sd * 0.48f;
            float gMax = MathF.Max(_ground.Sample(mx, mz), MathF.Max(
                MathF.Max(_ground.Sample(mx - wRight.X * hw, mz - wRight.Z * hw), _ground.Sample(mx + wRight.X * hw, mz + wRight.Z * hw)),
                MathF.Max(_ground.Sample(mx - wOut.X * hd, mz - wOut.Z * hd), _ground.Sample(mx + wOut.X * hd, mz + wOut.Z * hd))));
            var fFlat = new Vector3(wOut.X, 0f, wOut.Z).Normalized();
            var rFlat = Vector3.Up.Cross(fFlat).Normalized(); // guarantees det(rFlat, Up, fFlat) = +1!
            const float sh = 2.25f, bury = 1.20f;
            curbXf.Add(RoadStrip(mx, gMax + (sh - bury) * 0.5f, mz, rFlat, Vector3.Up, fFlat, sw, sh + bury, sd)); curbCol.Add(wallCol);
            curbXf.Add(RoadStrip(mx, gMax + sh + 0.22f, mz, rFlat, Vector3.Up, fFlat, sw + 0.46f, 0.48f, sd + 0.46f)); curbCol.Add(roofCol);
            curbXf.Add(RoadStrip(mx, gMax + sh + 0.60f, mz, rFlat, Vector3.Up, fFlat, sw * 0.56f, 0.40f, sd + 0.42f)); curbCol.Add(roofCol.Lightened(0.08f));
        }

        private bool BuildTiltedYardFrame(
            float mx, float mz, Vector3 wRight, Vector3 wOut, float w, float d,
            out Vector3 right3D, out Vector3 up3D, out Vector3 fwd3D, out float topBase)
        {
            float hw = w * 0.48f, hd = d * 0.48f;
            float gL = _ground.Sample(mx - wRight.X * hw, mz - wRight.Z * hw), gR = _ground.Sample(mx + wRight.X * hw, mz + wRight.Z * hw);
            float gB = _ground.Sample(mx - wOut.X * hd, mz - wOut.Z * hd), gF = _ground.Sample(mx + wOut.X * hd, mz + wOut.Z * hd);
            fwd3D = new Vector3(wOut.X * (hd * 2f), gF - gB, wOut.Z * (hd * 2f)).Normalized();
            var rRaw = new Vector3(wRight.X * (hw * 2f), gR - gL, wRight.Z * (hw * 2f)).Normalized();
            up3D = fwd3D.Cross(rRaw).Normalized();
            if (up3D.Y < 0f) up3D = -up3D;
            right3D = up3D.Cross(fwd3D).Normalized(); // guarantees det(right3D, up3D, fwd3D) = +1!
            topBase = MathF.Max(_ground.Sample(mx, mz), MathF.Max((gL + gR) * 0.5f, (gB + gF) * 0.5f)) + 0.16f;
            return true;
        }

        // Compact 3D hillside-hugging raised vegetable garden bed fallback (det=+1, dual-axis tilted!).
        private bool EmitRaisedGardenBed(
            float originX, float originZ, Vector3 wRight, Vector3 wOut, float lat, float outDist,
            float bedW, float bedD, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float mx = originX + wRight.X * lat + wOut.X * outDist, mz = originZ + wRight.Z * lat + wOut.Z * outDist;
            if (_fields != null && (_fields.InsideBuilding(mx, mz, 0.25f) || _fields.RoadEdgeDist(mx, mz) < 1.15f)) return false;
            BuildTiltedYardFrame(mx, mz, wRight, wOut, bedW, bedD, out var right3D, out var up3D, out var fwd3D, out float topBase);
            curbXf.Add(RoadStrip(mx, topBase - 0.30f, mz, right3D, up3D, fwd3D, bedW + 0.38f, 0.90f, bedD + 0.38f)); curbCol.Add(GardenBorder);
            curbXf.Add(RoadStrip(mx, topBase + 0.18f, mz, right3D, up3D, fwd3D, bedW, 0.24f, bedD)); curbCol.Add(GardenSoil);
            int halfRows = bedD >= 3.8f ? 2 : 1;
            float rowStep = bedD / (halfRows * 2 + 1.4f);
            for (int r = -halfRows; r <= halfRows; r++)
            {
                var rc = new Vector3(mx, topBase + 0.34f, mz) + fwd3D * (r * rowStep);
                curbXf.Add(RoadStrip(rc.X, rc.Y, rc.Z, right3D, up3D, fwd3D, bedW * 0.88f, 0.26f, 0.46f)); curbCol.Add(GardenCrop);
            }
            return true;
        }

        private void EmitClippedHedgeRun(
            float originX, float originZ, Vector3 wRight, Vector3 wOut,
            float lat0, float lat1, float out0, float out1, float thickM, float heightM,
            Color colA, Color colB, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float ax = originX + wRight.X * lat0 + wOut.X * out0;
            float az = originZ + wRight.Z * lat0 + wOut.Z * out0;
            float bx = originX + wRight.X * lat1 + wOut.X * out1;
            float bz = originZ + wRight.Z * lat1 + wOut.Z * out1;
            float dx = bx - ax, dz = bz - az;
            float totalLen = MathF.Sqrt(dx * dx + dz * dz);
            if (totalLen < 1.2f) return;

            int segs = Math.Max(1, (int)MathF.Ceiling(totalLen / 2.6f));
            var dir2 = new Vector3(dx / totalLen, 0f, dz / totalLen);
            var side2 = new Vector3(dir2.Z, 0f, -dir2.X);
            for (var k = 0; k < segs; k++)
            {
                float t0 = k / (float)segs, t1 = (k + 1) / (float)segs;
                float x0 = ax + dx * t0, z0 = az + dz * t0;
                float x1 = ax + dx * t1, z1 = az + dz * t1;
                float mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
                if (_fields != null && (_fields.RoadEdgeDist(mx, mz) < 0.85f || _fields.InsideBuilding(mx, mz, 0.22f))) continue;

                float g0 = _ground.Sample(x0, z0), g1 = _ground.Sample(x1, z1);
                var fwd3 = new Vector3(x1 - x0, g1 - g0, z1 - z0);
                float len3 = MathF.Max(0.2f, fwd3.Length());
                fwd3 /= len3;
                var up3 = fwd3.Cross(side2).Normalized();
                float cy = (g0 + g1) * 0.5f + heightM * 0.5f - 0.22f;
                curbXf.Add(RoadStrip(mx, cy, mz, side2, up3, fwd3, thickM, heightM + 0.22f, len3 + 0.06f));
                curbCol.Add((k & 1) == 0 ? colA : colB);
            }
        }

        // Pave recessed rear service/loading courts behind front-locked NW/SE Main Avenue shops (Defect #1).
        private bool TryEmitCommercialLoadingCourt(
            WorldSimBuildingMeta b, Vector2 townAnchor, float maxDist2,
            List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (b == null) return false;
            float dx = b.X - townAnchor.X, dz = b.Z - townAnchor.Y;
            if (dx * dx + dz * dz > maxDist2) return false;
            int useId = BuildingKitMatcher.UseIdOf(b.Use);
            if (!BuildingKitAssigner.ComputeCommercialRearLoadingCourt(
                    b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, useId, b.Height, _scene,
                    out var axisToRoad, out var courtDepthM, out var facesWidth))
                return false;

            float depthSpan = facesWidth ? b.Width : b.Depth;
            float frontW = facesWidth ? b.Depth : b.Width;
            float shrink = Math.Clamp((depthSpan - courtDepthM) / MathF.Max(1f, depthSpan), 0.64f, 0.74f);
            float actualCourt = depthSpan * (1f - shrink);
            if (actualCourt < 2.6f) return false;

            var wOut = new Vector3(-axisToRoad.X, 0f, -axisToRoad.Y); // outward from stepped-back rear wall
            var wRight = new Vector3(wOut.Z, 0f, -wOut.X);
            float startRearOffset = depthSpan * 0.5f - actualCourt;
            float rx = b.X + wOut.X * startRearOffset, rz = b.Z + wOut.Z * startRearOffset;
            var courtAsphalt = new Color(0.19f, 0.20f, 0.22f);
            var dockApron = new Color(0.56f, 0.55f, 0.52f);
            var kerbCol = new Color(0.62f, 0.60f, 0.57f);

            // Concrete loading apron directly along stepped rear wall + dark asphalt service bay pad + rear kerb edge.
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, -0.35f, 1.35f, frontW * 0.88f, dockApron, dockApron, curbXf, curbCol, ignoreBuildingCheck: true);
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, 1.25f, actualCourt + 0.15f, frontW * 0.90f, courtAsphalt, courtAsphalt.Lightened(0.03f), curbXf, curbCol, ignoreBuildingCheck: true);
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, actualCourt - 0.22f, actualCourt + 0.14f, frontW * 0.92f, kerbCol, kerbCol, curbXf, curbCol, ignoreBuildingCheck: true);
            return true;
        }

        private static bool IsDetachedResidentialHouse(WorldSimBuildingMeta b, Vector2 townAnchor, float maxDist2)
        {
            if (b == null || b.Width < 4.2f || b.Depth < 4.0f || b.Height >= BuildingKitMatcher.TowerMinH || b.Width * b.Depth > 420f) return false;
            float dx = b.X - townAnchor.X, dz = b.Z - townAnchor.Y;
            if (dx * dx + dz * dz > maxDist2) return false;
            var use = b.Use;
            if (string.IsNullOrEmpty(use)) return false;
            return use.Contains("house", StringComparison.OrdinalIgnoreCase)
                || use.Contains("res", StringComparison.OrdinalIgnoreCase)
                || use.Contains("home", StringComparison.OrdinalIgnoreCase)
                || use.Contains("dwelling", StringComparison.OrdinalIgnoreCase)
                || (use.Equals("other", StringComparison.OrdinalIgnoreCase) && b.Height < 10.5f);
        }

        // 3D hillside-hugging strip: tilts along BOTH forward (wOut) AND lateral (wRight) slopes with deep 0.68m skirt
        // so wide 6-7 m patios, cedar decks, and driveways NEVER sink beneath sloped residential terrain!
        private void EmitSlopedConcreteStrip(
            float cx, float cz, Vector3 wRight, Vector3 wOut, float lat,
            float startOut, float endOut, float widthM, Color colA, Color colB,
            List<Transform3D> curbXf, List<Color> curbCol, bool ignoreBuildingCheck = false)
        {
            float runLen = endOut - startOut;
            if (runLen < 0.4f) return;
            int steps = Math.Max(1, (int)MathF.Ceiling(runLen / 2.2f));
            float stepLen = runLen / steps;
            float baseX = cx + wRight.X * lat, baseZ = cz + wRight.Z * lat;
            float hw = widthM * 0.48f;

            for (var k = 0; k < steps; k++)
            {
                float o0 = startOut + k * stepLen, o1 = o0 + stepLen;
                float x0 = baseX + wOut.X * o0, z0 = baseZ + wOut.Z * o0;
                float x1 = baseX + wOut.X * o1, z1 = baseZ + wOut.Z * o1;
                float mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
                if (!ignoreBuildingCheck && o0 > 0.35f && _fields != null && _fields.InsideBuilding(mx, mz, 0.15f)) break;

                float g0 = _ground.Sample(x0, z0), g1 = _ground.Sample(x1, z1);
                float gL = _ground.Sample(mx - wRight.X * hw, mz - wRight.Z * hw);
                float gR = _ground.Sample(mx + wRight.X * hw, mz + wRight.Z * hw);
                var fwdRaw = new Vector3(x1 - x0, g1 - g0, z1 - z0);
                float len3D = MathF.Max(0.1f, fwdRaw.Length());
                var fwd3D = fwdRaw / len3D;
                var right3D = new Vector3(wRight.X * (hw * 2f), gR - gL, wRight.Z * (hw * 2f)).Normalized();
                var upVec = fwd3D.Cross(right3D).Normalized();
                if (upVec.Y < 0f) upVec = -upVec;
                right3D = upVec.Cross(fwd3D).Normalized();
                float topY = MathF.Max((g0 + g1) * 0.5f, (gL + gR) * 0.5f) + 0.14f;
                const float slabH = 0.68f;
                curbXf.Add(RoadStrip(mx, topY - slabH * 0.5f, mz, right3D, upVec, fwd3D, widthM, slabH, len3D + 0.06f));
                curbCol.Add((k & 1) == 0 ? colA : colB);
            }
        }
    }
}
