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
        private static readonly Color HedgeDark = new(0.11f, 0.23f, 0.10f), HedgeMid = new(0.15f, 0.28f, 0.13f);
        private static readonly Color WallCedar = new(0.44f, 0.33f, 0.23f), WallOliveStone = new(0.44f, 0.39f, 0.32f);
        private static readonly Color PathConcrete = new(0.56f, 0.55f, 0.51f), DriveConcreteA = new(0.52f, 0.51f, 0.48f), DriveConcreteB = new(0.47f, 0.46f, 0.43f);
        private static readonly Color GravelA = new(0.57f, 0.52f, 0.43f), GravelB = new(0.51f, 0.46f, 0.38f), EarthTrack = new(0.45f, 0.38f, 0.29f);
        private static readonly Color CedarDeck = new(0.50f, 0.27f, 0.15f), TerracottaPatio = new(0.62f, 0.43f, 0.31f), Flagstone = new(0.58f, 0.54f, 0.46f);
        private static readonly Color GardenSoil = new(0.14f, 0.09f, 0.06f), GardenCrop = new(0.16f, 0.49f, 0.14f), GardenBorder = new(0.42f, 0.29f, 0.18f);
        private static readonly Color ScrubOlive = new(0.28f, 0.31f, 0.17f), ScrubMulch = new(0.32f, 0.26f, 0.17f);

        private readonly record struct FenceSeg(float Ax, float Az, float Bx, float Bz);

        private void EmitResidentialPathsAndDriveways(Vector2 townAnchor, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (_scene?.Buildings == null || _ground == null) return;
            const float resMaxDist2 = 1200f * 1200f, commMaxDist2 = 780f * 780f;
            var fenceGrid = BuildFencePanelGrid(townAnchor, 1320f * 1320f);
            int lots = 0, courts = 0, deepLots = 0;
            for (var bi = 0; bi < _scene.Buildings.Count; bi++)
            {
                var b = _scene.Buildings[bi];
                if (TryEmitCommercialLoadingCourt(b, townAnchor, commMaxDist2, curbXf, curbCol)) { courts++; continue; }
                if (!IsDetachedResidentialHouse(b, townAnchor, resMaxDist2) || FindNearestPavedRoad(b.X, b.Z, 52f) is not { } road) continue;
                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                var walls = BuildWalls(b);
                var w = walls[FindRoadFacingWall(walls, rdx, rdz)];
                float wallToRoadEdge = (rdx * w.nx + rdz * w.nz) - road.HalfWidth - w.half;
                if (wallToRoadEdge < 1.2f || wallToRoadEdge > 44f) continue;
                float cx = b.X + w.nx * w.half, cz = b.Z + w.nz * w.half, bx = b.X - w.nx * w.half, bz = b.Z - w.nz * w.half;
                Vector3 wOut = new(w.nx, 0f, w.nz), wRight = new(w.nz, 0f, -w.nx);
                uint h = BuildingKitMatcher.SpatialHash(b.X, b.Z);
                int lotKind = (int)(h % 3u);
                bool openLawnLot = ((h >> 4) & 3u) == 3u, isOuterLot = (b.X - townAnchor.X) * (b.X - townAnchor.X) + (b.Z - townAnchor.Y) * (b.Z - townAnchor.Y) > 190f * 190f;
                float sideSign = ((h >> 8) & 1u) == 0u ? 1f : -1f;
                float fenceDepth = FindRearFenceDepthM(fenceGrid, bx, bz, wRight, -wOut, MathF.Min(w.wide * 0.5f + 2.2f, 9.2f), isOuterLot ? 44f : 16f);
                float yardRearMax = isOuterLot && fenceDepth > 10.0f ? MathF.Min(fenceDepth - 1.20f, 18.0f) : (fenceDepth > 0f ? MathF.Min(fenceDepth - 0.90f, 8.20f) : 4.20f);
                if (isOuterLot && yardRearMax >= 7.5f) deepLots++;
                EmitVariedFrontDrivewayAndPath(lotKind, cx, cz, wRight, wOut, w.wide, w.half, wallToRoadEdge, sideSign, yardRearMax, curbXf, curbCol);
                EmitPerimeterYardHedges(lotKind, cx, cz, wRight, wOut, w.wide, w.half, wallToRoadEdge, sideSign, yardRearMax, curbXf, curbCol);
                EmitBackyardDeckOrPatio(lotKind, openLawnLot, isOuterLot, fenceGrid, b, bx, bz, wRight, -wOut, w.wide, w.half, sideSign, yardRearMax, curbXf, curbCol);
                lots++;
            }
            int vacant = EmitVacantFencedParcelVariety(townAnchor, fenceGrid, curbXf, curbCol);
            if (lots > 0 || courts > 0 || vacant > 0)
                GD.Print($"[RES_YARDS] lots={lots} deepOuterLots={deepLots} vacantParcels={vacant} commercialCourts={courts} fenceBuckets={fenceGrid.Count}");
        }

        private void EmitVariedFrontDrivewayAndPath(int lotKind, float cx, float cz, Vector3 wRight, Vector3 wOut, float wide, float halfD, float wallToRoad, float sideSign, float yardRearMax, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float pathEnd = MathF.Max(1.2f, wallToRoad - 1.30f), driveEnd = MathF.Max(1.5f, wallToRoad - 0.16f);
            float driveLat = sideSign * MathF.Min(wide * 0.5f + 0.55f, 7.25f), pathLat = -sideSign * MathF.Min(1.65f, wide * 0.20f);
            float rearSafeBack = -(halfD * 2f + MathF.Max(0f, MathF.Min(1.6f, yardRearMax - 1.2f)));
            if (lotKind == 2)
            {
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat, MathF.Max(-7.6f, rearSafeBack), driveEnd, 4.10f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.45f, 1.65f, 2.60f, Flagstone, Flagstone, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, 1.55f, pathEnd, 1.45f, PathConcrete, PathConcrete.Darkened(0.03f), curbXf, curbCol);
            }
            else if (lotKind == 1)
            {
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, 0f, -0.45f, MathF.Min(3.20f, pathEnd), MathF.Min(wide * 0.50f, 5.20f), TerracottaPatio, Flagstone, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, MathF.Min(2.7f, pathEnd - 0.4f), pathEnd, 1.50f, Flagstone, Flagstone.Darkened(0.03f), curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat, -0.55f, driveEnd, 3.20f, GravelA, GravelB, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, -sideSign * MathF.Min(wide * 0.5f + 1.15f, 8.0f), MathF.Max(-5.4f, rearSafeBack), 2.4f, 1.55f, TerracottaPatio, Flagstone, curbXf, curbCol);
            }
            else
            {
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat - sideSign * 0.55f, -0.55f, driveEnd, 3.20f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                float midOut = MathF.Min(pathEnd * 0.50f, 3.2f);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.45f, midOut + 0.45f, 1.50f, Flagstone, Flagstone, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat * 0.20f, midOut, pathEnd, 1.50f, Flagstone, Flagstone.Darkened(0.03f), curbXf, curbCol);
            }
        }

        private void EmitPerimeterYardHedges(int lotKind, float cx, float cz, Vector3 wRight, Vector3 wOut, float wide, float halfD, float wallToRoad, float sideSign, float yardRearMax, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float lotHalfW = MathF.Min(wide * 0.5f + 2.3f, 9.10f), frontHedgeOut = MathF.Min(wallToRoad - 2.65f, 6.2f);
            float rearOut = -halfD * 2f - MathF.Min(2.20f, MathF.Max(0.25f, yardRearMax - 0.65f)), sA = sideSign * lotHalfW, sB = -sideSign * lotHalfW;
            if (lotKind == 0)
            {
                if (frontHedgeOut >= 1.8f) EmitClippedHedgeRun(cx, cz, wRight, wOut, MathF.Min(-sideSign * 0.6f, sB), MathF.Max(-sideSign * 0.6f, sB), frontHedgeOut, frontHedgeOut, 1.15f, 1.32f, HedgeDark, HedgeMid, curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, MathF.Max(0.8f, frontHedgeOut - 0.4f), 1.10f, 1.34f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else if (lotKind == 1)
            {
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sA, sA, rearOut, -0.4f, 0.42f, 1.32f, WallCedar, WallCedar.Darkened(0.06f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, 0.6f, 0.42f, 1.32f, WallCedar, WallCedar.Darkened(0.06f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, -lotHalfW * 0.90f, lotHalfW * 0.90f, rearOut, rearOut, 1.12f, 1.32f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else
            {
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, MathF.Max(0.6f, frontHedgeOut - 0.5f), 1.10f, 1.32f, HedgeDark, HedgeMid, curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, -lotHalfW * 0.90f, lotHalfW * 0.90f, rearOut, rearOut, 0.44f, 1.32f, WallOliveStone, WallOliveStone.Darkened(0.05f), curbXf, curbCol);
            }
        }

        private void EmitBackyardDeckOrPatio(int lotKind, bool openLawnLot, bool isOuterLot, Dictionary<long, List<FenceSeg>> fences, WorldSimBuildingMeta b, float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float halfD, float sideSign, float yardRearMax, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (yardRearMax < 1.6f) return;
            bool rearOpen = IsYardSpotClear(fences, bx, bz, wRight, backOut, 0f, MathF.Min(1.7f, yardRearMax * 0.5f), 1.3f, 1.0f);
            if (openLawnLot)
            {
                if (rearOpen) EmitSlopedConcreteStrip(bx, bz, wRight, backOut, 0f, -0.35f, MathF.Min(isOuterLot ? 2.85f : 2.15f, yardRearMax), MathF.Min(wide * 0.48f, 4.40f), Flagstone, GravelA, curbXf, curbCol);
                if (isOuterLot && yardRearMax >= 6.5f)
                {
                    float hLat = sideSign * MathF.Min(wide * 0.5f + 2.2f, 8.4f), hEnd = MathF.Min(7.5f, yardRearMax - 0.9f);
                    EmitClippedHedgeRun(bx, bz, wRight, backOut, hLat, hLat, 0.4f, hEnd, 1.15f, 1.30f, HedgeDark, HedgeMid, curbXf, curbCol);
                    EmitClippedHedgeRun(bx, bz, wRight, backOut, MathF.Min(0f, hLat), MathF.Max(0f, hLat), hEnd, hEnd, 1.15f, 1.28f, HedgeDark, HedgeMid, curbXf, curbCol);
                    if (IsYardSpotClear(fences, bx, bz, wRight, backOut, -sideSign * 2.2f, 4.4f, 2.2f, 1.5f)) EmitSlopedConcreteStrip(bx, bz, wRight, backOut, -sideSign * 2.2f, 2.9f, 5.9f, 4.20f, ScrubMulch, ScrubOlive, curbXf, curbCol);
                }
                return;
            }
            if (isOuterLot && yardRearMax >= 7.5f && rearOpen) { EmitDeepOuterYard(lotKind, fences, bx, bz, wRight, backOut, wide, halfD, sideSign, yardRearMax, curbXf, curbCol); return; }
            float sideLat = -sideSign * MathF.Min(wide * 0.5f + 2.35f, 7.40f);
            bool sideOpen = IsYardSpotClear(fences, b.X, b.Z, wRight, backOut, sideLat, 0f, 1.4f, 1.4f);
            if (lotKind == 1) EmitKitchenGardenYard(fences, b, bx, bz, wRight, backOut, wide, sideSign, sideLat, rearOpen, sideOpen, yardRearMax, curbXf, curbCol);
            else if (lotKind == 2) EmitDeckAndWorkshopYard(fences, b, bx, bz, wRight, backOut, wide, sideSign, sideLat, rearOpen, sideOpen, yardRearMax, curbXf, curbCol);
            else EmitFlagstoneAndShedYard(fences, bx, bz, wRight, backOut, wide, sideSign, rearOpen, yardRearMax, curbXf, curbCol);
        }

        // Concentrated outer-lot landscaping around houses (01 #2): long driveway connections, crisp hedge rows, garden beds & outbuildings!
        private void EmitDeepOuterYard(int lotKind, Dictionary<long, List<FenceSeg>> fences, float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float halfD, float sideSign, float yardRearMax, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float hedgeLat = sideSign * MathF.Min(wide * 0.5f + 2.3f, 8.6f), hedgeEnd = MathF.Min(yardRearMax - 1.0f, 11.8f);
            EmitClippedHedgeRun(bx, bz, wRight, backOut, -hedgeLat, -hedgeLat, 0.4f, hedgeEnd, 1.18f, 1.34f, HedgeDark, HedgeMid, curbXf, curbCol);
            if (lotKind == 0)
            {
                float garLat = sideSign * MathF.Min(wide * 0.42f, 4.60f), maxOut = yardRearMax - 2.0f;
                float garOut = PickClearDepth(fences, bx, bz, wRight, backOut, garLat, 2.60f, 1.90f, MathF.Min(11.5f, maxOut), MathF.Min(7.2f, maxOut));
                float driveEnd = garOut > 0f ? garOut - 1.6f : MathF.Min(8.2f, yardRearMax - 1.2f);
                float sideDriveLat = sideSign * (wide * 0.5f + 1.85f);
                if (IsYardSpotClear(fences, bx, bz, wRight, backOut, sideDriveLat, -halfD, 1.4f, halfD)) EmitSlopedConcreteStrip(bx, bz, wRight, backOut, sideDriveLat, -halfD * 1.9f, 1.4f, 2.90f, DriveConcreteA, GravelB, curbXf, curbCol);
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, garLat, -0.35f, driveEnd, 3.60f, DriveConcreteA, GravelB, curbXf, curbCol);
                if (IsYardSpotClear(fences, bx, bz, wRight, backOut, 0f, MathF.Min(5.8f, driveEnd), 3.1f, 2.3f)) EmitSlopedConcreteStrip(bx, bz, wRight, backOut, 0f, MathF.Min(3.5f, driveEnd - 2.3f), MathF.Min(8.1f, driveEnd + 2.3f), 6.20f, GravelA, EarthTrack, curbXf, curbCol);
                if (garOut > 0f) EmitBackyardShed(bx, bz, wRight, backOut, garLat, garOut, 5.00f, 3.60f, new Color(0.38f, 0.30f, 0.22f), new Color(0.21f, 0.24f, 0.28f), curbXf, curbCol, 2.30f);
                EmitClippedHedgeRun(bx, bz, wRight, backOut, -hedgeLat, hedgeLat * 0.4f, hedgeEnd, hedgeEnd, 1.15f, 1.28f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else if (lotKind == 1)
            {
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, sideSign * 1.2f, -0.35f, 3.10f, MathF.Min(wide * 0.58f, 4.80f), TerracottaPatio, Flagstone, curbXf, curbCol);
                bool bigPlot = yardRearMax >= 10.5f;
                float plotOut = PickClearDepth(fences, bx, bz, wRight, backOut, -sideSign * 0.5f, bigPlot ? 3.9f : 2.8f, bigPlot ? 2.8f : 2.0f, MathF.Min(bigPlot ? 7.8f : 5.4f, yardRearMax - 3.0f), MathF.Min(5.2f, yardRearMax - 2.4f));
                if (plotOut > 0f) { EmitSlopedConcreteStrip(bx, bz, wRight, backOut, sideSign * 1.2f, 2.95f, plotOut - 2.1f, 1.50f, GravelA, GravelB, curbXf, curbCol); EmitMultiBedKitchenGarden(bx, bz, wRight, backOut, -sideSign * 0.5f, plotOut, bigPlot ? 7.60f : 5.40f, bigPlot ? 5.40f : 3.80f, bigPlot ? 4 : 3, curbXf, curbCol); }
                if (IsYardSpotClear(fences, bx, bz, wRight, backOut, sideSign * 4.4f, 4.2f, 1.4f, 2.4f)) EmitSlopedConcreteStrip(bx, bz, wRight, backOut, sideSign * 4.4f, 1.8f, 6.6f, 2.60f, ScrubMulch, ScrubOlive, curbXf, curbCol);
                float shedLat = sideSign * MathF.Min(wide * 0.30f, 3.40f), shedOut = PickClearDepth(fences, bx, bz, wRight, backOut, shedLat, 1.85f, 1.45f, MathF.Min(12.2f, yardRearMax - 1.7f), MathF.Min(4.8f, yardRearMax - 1.7f));
                if (shedOut > 0f) EmitBackyardShed(bx, bz, wRight, backOut, shedLat, shedOut, 3.40f, 2.60f, new Color(0.42f, 0.29f, 0.18f), new Color(0.54f, 0.24f, 0.16f), curbXf, curbCol, 2.15f);
            }
            else
            {
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, -sideSign * 1.4f, -0.35f, 3.80f, MathF.Min(wide * 0.64f, 5.80f), CedarDeck, CedarDeck.Darkened(0.08f), curbXf, curbCol);
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, sideSign * 2.5f, -0.35f, MathF.Min(5.40f, yardRearMax - 0.8f), 4.80f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                float shopOut = PickClearDepth(fences, bx, bz, wRight, backOut, sideSign * 2.6f, 2.15f, 1.55f, MathF.Min(9.2f, yardRearMax - 1.8f), MathF.Min(6.8f, yardRearMax - 1.8f));
                if (shopOut > 0f) EmitBackyardShed(bx, bz, wRight, backOut, sideSign * 2.6f, shopOut, 4.00f, 2.80f, new Color(0.38f, 0.36f, 0.30f), new Color(0.22f, 0.30f, 0.38f), curbXf, curbCol, 2.20f);
                float mOut = MathF.Min(7.6f, yardRearMax - 2.3f);
                if (IsYardSpotClear(fences, bx, bz, wRight, backOut, -sideSign * 2.2f, mOut, 2.9f, 2.1f)) EmitSlopedConcreteStrip(bx, bz, wRight, backOut, -sideSign * 2.2f, mOut - 2.1f, mOut + 2.1f, 5.80f, ScrubOlive, ScrubMulch, curbXf, curbCol);
                EmitClippedHedgeRun(bx, bz, wRight, backOut, -hedgeLat, sideSign * 1.6f, MathF.Min(mOut + 2.4f, hedgeEnd), MathF.Min(mOut + 2.4f, hedgeEnd), 1.25f, 1.28f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
        }

        private void EmitFlagstoneAndShedYard(Dictionary<long, List<FenceSeg>> fences, float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float sideSign, bool rearOpen, float yardRearMax, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (!rearOpen) return;
            float patioEnd = MathF.Min(3.40f, yardRearMax), patioW = MathF.Min(wide * 0.62f, 4.80f), patioLat = sideSign * MathF.Min(wide * 0.14f, 1.2f), shedLat = -sideSign * MathF.Min(wide * 0.24f, 2.50f), maxShedCenter = yardRearMax - 1.45f;
            EmitSlopedConcreteStrip(bx, bz, wRight, backOut, patioLat, -0.35f, patioEnd, patioW, Flagstone, PathConcrete, curbXf, curbCol);
            float shedOut = PickClearDepth(fences, bx, bz, wRight, backOut, shedLat, 1.65f, 1.35f, MathF.Min(5.8f, maxShedCenter), MathF.Min(2.40f, maxShedCenter));
            if (shedOut < 1.55f) return;
            if (shedOut > patioEnd + 0.6f) EmitMeanderingYardPath(bx, bz, wRight, backOut, patioLat, shedLat, patioEnd - 0.15f, shedOut - 1.15f, 1.35f, Flagstone, GravelA, curbXf, curbCol);
            EmitBackyardShed(bx, bz, wRight, backOut, shedLat, shedOut, 2.90f, 2.30f, new Color(0.36f, 0.28f, 0.20f), new Color(0.20f, 0.23f, 0.27f), curbXf, curbCol);
        }

        private void EmitKitchenGardenYard(Dictionary<long, List<FenceSeg>> fences, WorldSimBuildingMeta b, float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float sideSign, float sideLat, bool rearOpen, bool sideOpen, float yardRearMax, List<Transform3D> curbXf, List<Color> curbCol)
        {
            bool bedPlaced = false;
            if (rearOpen)
            {
                float patioEnd = MathF.Min(2.60f, yardRearMax * 0.55f), patioW = MathF.Min(wide * 0.56f, 4.60f), patioLat = sideSign * MathF.Min(wide * 0.15f, 1.3f), gardenLat = -sideSign * 0.45f, fullPlotOut = MathF.Min(5.10f, yardRearMax - 2.05f);
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, patioLat, -0.35f, patioEnd, patioW, TerracottaPatio, Flagstone, curbXf, curbCol);
                float gardenOut = fullPlotOut >= 3.20f ? PickClearDepth(fences, bx, bz, wRight, backOut, gardenLat, 2.85f, 2.05f, fullPlotOut, 0f) : -1f;
                if (gardenOut > 0f) { EmitSlopedConcreteStrip(bx, bz, wRight, backOut, patioLat, patioEnd - 0.10f, gardenOut - 1.85f, 1.40f, GravelA, GravelB, curbXf, curbCol); bedPlaced = EmitMultiBedKitchenGarden(bx, bz, wRight, backOut, gardenLat, gardenOut, MathF.Min(wide * 0.74f, 5.40f), 3.80f, 3, curbXf, curbCol); }
                else if (yardRearMax >= 3.25f)
                {
                    float compactOut = MathF.Min(2.15f, yardRearMax - 1.40f);
                    if (compactOut >= 1.50f && IsYardSpotClear(fences, bx, bz, wRight, backOut, gardenLat, compactOut, 2.15f, 1.40f)) bedPlaced = EmitMultiBedKitchenGarden(bx, bz, wRight, backOut, gardenLat, compactOut, MathF.Min(wide * 0.64f, 4.00f), 2.60f, 2, curbXf, curbCol);
                }
                float shedLat = sideSign * MathF.Min(wide * 0.30f, 3.00f), maxShedCenter = yardRearMax - 1.40f, shedOut = PickClearDepth(fences, bx, bz, wRight, backOut, shedLat, 1.60f, 1.30f, MathF.Min(6.1f, maxShedCenter), MathF.Min(2.35f, maxShedCenter));
                if (shedOut >= 1.55f) EmitBackyardShed(bx, bz, wRight, backOut, shedLat, shedOut, 2.80f, 2.20f, new Color(0.42f, 0.29f, 0.18f), new Color(0.54f, 0.24f, 0.16f), curbXf, curbCol);
            }
            if (!sideOpen) return;
            if (!bedPlaced && IsYardSpotClear(fences, b.X, b.Z, wRight, backOut, sideLat, 0.30f, 2.1f, 1.4f)) EmitMultiBedKitchenGarden(b.X, b.Z, wRight, backOut, sideLat, 0.30f, 4.00f, 2.60f, 2, curbXf, curbCol);
            else if (bedPlaced) EmitSlopedConcreteStrip(b.X, b.Z, wRight, backOut, sideLat, -1.40f, 2.20f, 2.90f, TerracottaPatio, Flagstone, curbXf, curbCol);
        }

        private void EmitDeckAndWorkshopYard(Dictionary<long, List<FenceSeg>> fences, WorldSimBuildingMeta b, float bx, float bz, Vector3 wRight, Vector3 backOut, float wide, float sideSign, float sideLat, bool rearOpen, bool sideOpen, float yardRearMax, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (!rearOpen) { if (sideOpen) EmitSlopedConcreteStrip(b.X, b.Z, wRight, backOut, sideLat, -1.60f, 2.40f, 3.30f, CedarDeck, CedarDeck.Darkened(0.08f), curbXf, curbCol); return; }
            float deckEnd = MathF.Min(3.40f, yardRearMax), deckLat = -sideSign * MathF.Min(wide * 0.10f, 1.20f), courtLat = sideSign * MathF.Min(wide * 0.26f, 2.90f);
            float courtEnd = MathF.Min(IsYardSpotClear(fences, bx, bz, wRight, backOut, courtLat, 4.2f, 2.2f, 1.6f) ? 5.60f : 3.40f, yardRearMax);
            EmitSlopedConcreteStrip(bx, bz, wRight, backOut, deckLat, -0.35f, deckEnd, MathF.Min(wide * 0.68f, 5.60f), CedarDeck, CedarDeck.Darkened(0.08f), curbXf, curbCol);
            EmitSlopedConcreteStrip(bx, bz, wRight, backOut, courtLat, -0.35f, courtEnd, 4.20f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
            float shopLat = -sideSign * MathF.Min(wide * 0.24f, 2.60f), maxShopCenter = yardRearMax - 1.50f, shopOut = PickClearDepth(fences, bx, bz, wRight, backOut, shopLat, 1.70f, 1.40f, MathF.Min(6.0f, maxShopCenter), MathF.Min(2.40f, maxShopCenter));
            if (shopOut < 1.60f) return;
            if (shopOut > deckEnd + 0.6f) EmitMeanderingYardPath(bx, bz, wRight, backOut, courtLat * 0.5f, shopLat, deckEnd - 0.15f, shopOut - 1.25f, 1.40f, GravelA, PathConcrete, curbXf, curbCol);
            EmitBackyardShed(bx, bz, wRight, backOut, shopLat, shopOut, 3.00f, 2.40f, new Color(0.38f, 0.36f, 0.30f), new Color(0.22f, 0.30f, 0.38f), curbXf, curbCol);
        }

        // Strictly 3-side fence-enclosed vacant residential block plots (beam <= 16m + nearby house 12..44m -> ZERO outer meadows in 06!).
        private int EmitVacantFencedParcelVariety(Vector2 anchor, Dictionary<long, List<FenceSeg>> fences, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (_fields == null || fences.Count == 0) return 0;
            const float stepM = 26f, minR2 = 120f * 120f, maxR2 = 720f * 720f;
            int dressed = 0;
            for (float gx = anchor.X - 720f; gx <= anchor.X + 720f; gx += stepM)
            for (float gz = anchor.Y - 720f; gz <= anchor.Y + 720f; gz += stepM)
            {
                float d2 = (gx - anchor.X) * (gx - anchor.X) + (gz - anchor.Y) * (gz - anchor.Y);
                if (d2 < minR2 || d2 > maxR2 || _carparkRect.HasPoint(new Vector2(gx, gz))) continue;
                if (IsOnRoadOrSidewalk(gx, gz, 4.2f) || _fields.InsideBuilding(gx, gz, 12.0f) || FindNearestPavedRoad(gx, gz, 60f) is not { } r) continue;
                float rdx = r.X - gx, rdz = r.Z - gz, rLen = MathF.Sqrt(rdx * rdx + rdz * rdz), px = gx, pz = gz;
                if (rLen < 1f) continue;
                Vector3 wOut = new(rdx / rLen, 0f, rdz / rLen), wRight = new(wOut.Z, 0f, -wOut.X);
                if (!FindClearParcelCenter(fences, wRight, wOut, ref px, ref pz) || !IsStrictlyBlockEnclosed(fences, px, pz, wRight, wOut)) continue;
                if (!HasNearbyResidentialHouse(px, pz, 12f, 44f)) continue;
                int kind = (int)(BuildingKitMatcher.SpatialHash(px * 0.37 + 11.3, pz * 0.41 - 7.9) & 3u);
                if (kind == 3) continue; // ~25% open grass plots
                EmitSingleVacantParcel(kind, fences, px, pz, wRight, wOut, MathF.Min(rLen - r.HalfWidth - 1.2f, 10f), curbXf, curbCol);
                dressed++;
            }
            return dressed;
        }

        private bool FindClearParcelCenter(Dictionary<long, List<FenceSeg>> fences, Vector3 wRight, Vector3 wOut, ref float px, ref float pz)
        {
            if (!TouchesRealFence(fences, px, pz, 3.2f)) return true;
            for (int d = 0; d < 4; d++)
            {
                float s = (d & 1) == 0 ? 5.2f : -5.2f, nx = px + (d < 2 ? wRight.X : wOut.X) * s, nz = pz + (d < 2 ? wRight.Z : wOut.Z) * s;
                if (!IsOnRoadOrSidewalk(nx, nz, 4.2f) && !_fields.InsideBuilding(nx, nz, 12.0f) && !TouchesRealFence(fences, nx, nz, 3.2f)) { px = nx; pz = nz; return true; }
            }
            return false;
        }

        // Subtle varied scrub/gravel/storage nook on genuinely 3-side-fenced vacant residential plots (ZERO identical green beds!).
        private void EmitSingleVacantParcel(int kind, Dictionary<long, List<FenceSeg>> fences, float px, float pz, Vector3 wRight, Vector3 wOut, float distToRoad, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (kind == 0)
            {
                if (IsYardSpotClear(fences, px, pz, wRight, wOut, -1.6f, 0.8f, 3.2f, 2.4f)) EmitSlopedConcreteStrip(px, pz, wRight, wOut, -1.6f, -1.6f, 3.2f, 6.40f, ScrubOlive, ScrubMulch, curbXf, curbCol);
                if (IsYardSpotClear(fences, px, pz, wRight, wOut, 2.0f, -2.2f, 2.9f, 2.1f)) EmitSlopedConcreteStrip(px, pz, wRight, wOut, 2.0f, -4.3f, -0.1f, 5.80f, ScrubMulch, EarthTrack, curbXf, curbCol);
                EmitClippedHedgeRun(px, pz, wRight, wOut, -3.2f, 2.2f, -2.8f, -2.4f, 1.30f, 1.22f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else if (kind == 1)
            {
                float frontFence = FindRearFenceDepthM(fences, px, pz, wRight, wOut, 4.0f, distToRoad);
                float driveEnd = frontFence > 0f ? MathF.Min(frontFence - 0.8f, distToRoad) : MathF.Min(6.0f, distToRoad);
                if (driveEnd > 2.0f) EmitSlopedConcreteStrip(px, pz, wRight, wOut, 0f, -1.6f, driveEnd, 3.10f, EarthTrack, GravelB, curbXf, curbCol);
                if (IsYardSpotClear(fences, px, pz, wRight, wOut, 0f, -0.6f, 2.8f, 2.2f)) EmitSlopedConcreteStrip(px, pz, wRight, wOut, 0f, -2.8f, 1.6f, 5.60f, GravelA, EarthTrack, curbXf, curbCol);
            }
            else
            {
                if (IsYardSpotClear(fences, px, pz, wRight, wOut, 0f, 0f, 2.9f, 2.2f)) EmitSlopedConcreteStrip(px, pz, wRight, wOut, 0f, -2.2f, 2.2f, 5.80f, ScrubMulch, GravelB, curbXf, curbCol);
                if (IsYardSpotClear(fences, px, pz, wRight, wOut, -1.4f, -2.8f, 1.8f, 1.4f)) EmitBackyardShed(px, pz, wRight, wOut, -1.4f, -2.8f, 3.40f, 2.50f, new Color(0.38f, 0.30f, 0.22f), new Color(0.21f, 0.24f, 0.28f), curbXf, curbCol, 2.05f);
            }
        }

        // Strict 4-direction perpendicular beam test (<= 16m, +-3.0m corridor): requires >= 3 distinct fenced sides (rejects outer meadows!).
        private static bool IsStrictlyBlockEnclosed(Dictionary<long, List<FenceSeg>> grid, float cx, float cz, Vector3 wRight, Vector3 wOut)
        {
            int hits = (FindRearFenceDepthM(grid, cx, cz, wOut, wRight, 3.0f, 16f) > 0f ? 1 : 0)
                     + (FindRearFenceDepthM(grid, cx, cz, wOut, -wRight, 3.0f, 16f) > 0f ? 1 : 0)
                     + (FindRearFenceDepthM(grid, cx, cz, wRight, wOut, 3.0f, 16f) > 0f ? 1 : 0)
                     + (FindRearFenceDepthM(grid, cx, cz, wRight, -wOut, 3.0f, 16f) > 0f ? 1 : 0);
            return hits >= 3;
        }

        private bool HasNearbyResidentialHouse(float px, float pz, float minDistM, float maxDistM)
        {
            float min2 = minDistM * minDistM, max2 = maxDistM * maxDistM;
            bool found = false;
            for (var i = 0; i < _scene.Buildings.Count; i++)
            {
                var b = _scene.Buildings[i];
                float dx = b.X - px, dz = b.Z - pz, d2 = dx * dx + dz * dz;
                if (d2 < min2) return false;
                if (d2 <= max2 && b.Height < BuildingKitMatcher.TowerMinH) found = true;
            }
            return found;
        }

        private Dictionary<long, List<FenceSeg>> BuildFencePanelGrid(Vector2 anchor, float maxDist2)
        {
            var grid = new Dictionary<long, List<FenceSeg>>(512);
            foreach (var cell in _cells.Values)
            foreach (var p in cell.Panels)
            {
                float mx = (p.A.X + p.B.X) * 0.5f - anchor.X, mz = (p.A.Z + p.B.Z) * 0.5f - anchor.Y;
                if (mx * mx + mz * mz > maxDist2) continue;
                var seg = new FenceSeg(p.A.X, p.A.Z, p.B.X, p.B.Z);
                int gx0 = (int)MathF.Floor(MathF.Min(p.A.X, p.B.X) / 16f), gx1 = (int)MathF.Floor(MathF.Max(p.A.X, p.B.X) / 16f), gz0 = (int)MathF.Floor(MathF.Min(p.A.Z, p.B.Z) / 16f), gz1 = (int)MathF.Floor(MathF.Max(p.A.Z, p.B.Z) / 16f);
                for (int gx = gx0; gx <= gx1; gx++)
                for (int gz = gz0; gz <= gz1; gz++)
                {
                    long k = ((long)gx << 32) | (uint)gz;
                    if (!grid.TryGetValue(k, out var list)) grid[k] = list = new List<FenceSeg>(8);
                    list.Add(seg);
                }
            }
            return grid;
        }

        private static float FindRearFenceDepthM(Dictionary<long, List<FenceSeg>> grid, float bx, float bz, Vector3 wRight, Vector3 backOut, float halfLat, float maxProbeM)
        {
            float cx = bx + backOut.X * (maxProbeM * 0.5f), cz = bz + backOut.Z * (maxProbeM * 0.5f), rad = MathF.Sqrt(halfLat * halfLat + maxProbeM * maxProbeM * 0.25f) + 2f, best = float.MaxValue;
            int gx0 = (int)MathF.Floor((cx - rad) / 16f), gx1 = (int)MathF.Floor((cx + rad) / 16f), gz0 = (int)MathF.Floor((cz - rad) / 16f), gz1 = (int)MathF.Floor((cz + rad) / 16f);
            for (int gx = gx0; gx <= gx1; gx++)
            for (int gz = gz0; gz <= gz1; gz++)
            {
                if (!grid.TryGetValue(((long)gx << 32) | (uint)gz, out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    float dAx = s.Ax - bx, dAz = s.Az - bz, dBx = s.Bx - bx, dBz = s.Bz - bz;
                    float latA = dAx * wRight.X + dAz * wRight.Z, latB = dBx * wRight.X + dBz * wRight.Z;
                    if (MathF.Max(latA, latB) < -halfLat || MathF.Min(latA, latB) > halfLat) continue;
                    float depA = dAx * backOut.X + dAz * backOut.Z, depB = dBx * backOut.X + dBz * backOut.Z, dMid = (depA + depB) * 0.5f;
                    if (MathF.Abs(latB - latA) < MathF.Abs(depB - depA) * 0.65f || MathF.Max(depA, depB) < 0.25f || MathF.Min(depA, depB) > maxProbeM) continue;
                    if (dMid >= 0.25f && dMid < best) best = dMid;
                }
            }
            return best < float.MaxValue ? best : -1f;
        }

        private static bool TouchesRealFence(Dictionary<long, List<FenceSeg>> grid, float cx, float cz, float clearR)
        {
            float r2 = clearR * clearR;
            int gx0 = (int)MathF.Floor((cx - clearR) / 16f), gx1 = (int)MathF.Floor((cx + clearR) / 16f), gz0 = (int)MathF.Floor((cz - clearR) / 16f), gz1 = (int)MathF.Floor((cz + clearR) / 16f);
            for (int gx = gx0; gx <= gx1; gx++)
            for (int gz = gz0; gz <= gz1; gz++)
            {
                if (!grid.TryGetValue(((long)gx << 32) | (uint)gz, out var list)) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    float sx = s.Bx - s.Ax, sz = s.Bz - s.Az, l2 = sx * sx + sz * sz;
                    float t = l2 > 1e-5f ? Math.Clamp(((cx - s.Ax) * sx + (cz - s.Az) * sz) / l2, 0f, 1f) : 0f;
                    float dx = cx - (s.Ax + sx * t), dz = cz - (s.Az + sz * t);
                    if (dx * dx + dz * dz < r2) return true;
                }
            }
            return false;
        }

        private float PickClearDepth(Dictionary<long, List<FenceSeg>> fences, float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float halfW, float halfD, float primaryOut, float fallbackOut)
        {
            if (primaryOut > 0f && IsYardSpotClear(fences, ox, oz, wRight, wOut, lat, primaryOut, halfW, halfD)) return primaryOut;
            if (fallbackOut > 0f && IsYardSpotClear(fences, ox, oz, wRight, wOut, lat, fallbackOut, halfW, halfD)) return fallbackOut;
            return -1f;
        }

        private bool IsYardSpotClear(Dictionary<long, List<FenceSeg>> fences, float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float outDist, float halfW, float halfD)
        {
            float cx = ox + wRight.X * lat + wOut.X * outDist, cz = oz + wRight.Z * lat + wOut.Z * outDist;
            if (TouchesRealFence(fences, cx, cz, MathF.Max(halfW, halfD) + 0.55f)) return false;
            if (_fields != null && _fields.InsideBuilding(cx, cz, 1.85f)) return false;
            if (IsOnRoadOrSidewalk(cx, cz, 2.0f)) return false;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float px = cx + wRight.X * (sx * halfW) + wOut.X * (sz * halfD), pz = cz + wRight.Z * (sx * halfW) + wOut.Z * (sz * halfD);
                if ((_fields != null && _fields.InsideBuilding(px, pz, 0.75f)) || IsOnRoadOrSidewalk(px, pz, 1.85f)) return false;
            }
            return true;
        }

        private void EmitMeanderingYardPath(float ox, float oz, Vector3 wRight, Vector3 wOut, float lat0, float lat1, float startOut, float endOut, float widthM, Color colA, Color colB, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (endOut - startOut < 0.8f) return;
            float midOut = (startOut + endOut) * 0.5f, minLat = MathF.Min(lat0, lat1), maxLat = MathF.Max(lat0, lat1);
            EmitSlopedConcreteStrip(ox, oz, wRight, wOut, lat0, startOut, midOut + 0.55f, widthM, colA, colB, curbXf, curbCol);
            EmitSlopedConcreteStrip(ox, oz, wRight, wOut, lat1, midOut - 0.10f, endOut, widthM, colB, colA, curbXf, curbCol);
            if (maxLat - minLat > 0.6f)
                EmitSlopedConcreteStrip(ox, oz, wRight, wOut, (minLat + maxLat) * 0.5f, midOut - 0.55f, midOut + 0.85f, maxLat - minLat + widthM * 0.7f, colA, colB, curbXf, curbCol);
        }

        // Rich tilled dark-loam kitchen garden / allotment with 3 or 4 lush raised vegetable beds (all det=+1, dual-axis tilted!).
        private bool EmitMultiBedKitchenGarden(float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float outDist, float plotW, float plotD, int bedCount, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float mx = ox + wRight.X * lat + wOut.X * outDist, mz = oz + wRight.Z * lat + wOut.Z * outDist, hw = plotW * 0.5f, hd = plotD * 0.5f;
            if (IsOnRoadOrSidewalk(mx, mz, 1.95f) || !IsSegmentClearOfRoads(mx - wRight.X * hw, mz - wRight.Z * hw, mx + wRight.X * hw, mz + wRight.Z * hw, 1.85f) || !IsSegmentClearOfRoads(mx - wOut.X * hd, mz - wOut.Z * hd, mx + wOut.X * hd, mz + wOut.Z * hd, 1.85f)) return false;
            if (!BuildTiltedYardFrame(mx, mz, wRight, wOut, plotW, plotD, out var r3, out var u3, out var f3, out float topBase)) return false;
            curbXf.Add(RoadStrip(mx, topBase - 0.32f, mz, r3, u3, f3, plotW + 0.40f, 0.90f, plotD + 0.40f)); curbCol.Add(GardenBorder);
            curbXf.Add(RoadStrip(mx, topBase + 0.14f, mz, r3, u3, f3, plotW, 0.22f, plotD)); curbCol.Add(GardenSoil);
            float aisle = 0.38f, bedW = (plotW - (bedCount + 1) * aisle) / bedCount, bedD = plotD - 0.70f, stepX = bedW + aisle;
            float firstOff = -0.5f * (bedCount - 1) * stepX;
            for (int bIdx = 0; bIdx < bedCount; bIdx++)
            {
                var bc = new Vector3(mx, topBase + 0.28f, mz) + r3 * (firstOff + bIdx * stepX);
                curbXf.Add(RoadStrip(bc.X, bc.Y, bc.Z, r3, u3, f3, bedW, 0.22f, bedD)); curbCol.Add(GardenBorder);
                curbXf.Add(RoadStrip(bc.X, bc.Y + 0.14f, bc.Z, r3, u3, f3, bedW * 0.78f, 0.26f, bedD * 0.88f)); curbCol.Add(GardenCrop);
            }
            return true;
        }

        private void EmitBackyardShed(float ox, float oz, Vector3 wRight, Vector3 wOut, float lat, float outDist, float sw, float sd, Color wallCol, Color roofCol, List<Transform3D> curbXf, List<Color> curbCol, float sh = 2.05f)
        {
            float mx = ox + wRight.X * lat + wOut.X * outDist, mz = oz + wRight.Z * lat + wOut.Z * outDist, hw = sw * 0.48f, hd = sd * 0.48f;
            if (_fields != null && (_fields.InsideBuilding(mx, mz, 3.5f) || _fields.RoadEdgeDist(mx, mz) < 2.5f || _fields.InsideBuilding(mx - wRight.X * hw, mz - wRight.Z * hw, 1.6f) || _fields.InsideBuilding(mx + wRight.X * hw, mz + wRight.Z * hw, 1.6f) || _fields.InsideBuilding(mx - wOut.X * hd, mz - wOut.Z * hd, 1.6f) || _fields.InsideBuilding(mx + wOut.X * hd, mz + wOut.Z * hd, 1.6f))) return;
            float gMax = MathF.Max(_ground.Sample(mx, mz), MathF.Max(MathF.Max(_ground.Sample(mx - wRight.X * hw, mz - wRight.Z * hw), _ground.Sample(mx + wRight.X * hw, mz + wRight.Z * hw)), MathF.Max(_ground.Sample(mx - wOut.X * hd, mz - wOut.Z * hd), _ground.Sample(mx + wOut.X * hd, mz + wOut.Z * hd))));
            Vector3 fFlat = new Vector3(wOut.X, 0f, wOut.Z).Normalized(), rFlat = Vector3.Up.Cross(fFlat).Normalized();
            curbXf.Add(RoadStrip(mx, gMax + (sh - 1.20f) * 0.5f, mz, rFlat, Vector3.Up, fFlat, sw, sh + 1.20f, sd)); curbCol.Add(wallCol);
            curbXf.Add(RoadStrip(mx, gMax + sh + 0.18f, mz, rFlat, Vector3.Up, fFlat, sw + 0.42f, 0.40f, sd + 0.42f)); curbCol.Add(roofCol);
            curbXf.Add(RoadStrip(mx, gMax + sh + 0.50f, mz, rFlat, Vector3.Up, fFlat, sw * 0.52f, 0.34f, sd + 0.38f)); curbCol.Add(roofCol.Lightened(0.06f));
        }

        private bool BuildTiltedYardFrame(float mx, float mz, Vector3 wRight, Vector3 wOut, float w, float d, out Vector3 right3D, out Vector3 up3D, out Vector3 fwd3D, out float topBase)
        {
            float hw = w * 0.48f, hd = d * 0.48f;
            float gL = _ground.Sample(mx - wRight.X * hw, mz - wRight.Z * hw), gR = _ground.Sample(mx + wRight.X * hw, mz + wRight.Z * hw), gB = _ground.Sample(mx - wOut.X * hd, mz - wOut.Z * hd), gF = _ground.Sample(mx + wOut.X * hd, mz + wOut.Z * hd);
            fwd3D = new Vector3(wOut.X * (hd * 2f), gF - gB, wOut.Z * (hd * 2f)).Normalized();
            up3D = fwd3D.Cross(new Vector3(wRight.X * (hw * 2f), gR - gL, wRight.Z * (hw * 2f)).Normalized()).Normalized();
            if (up3D.Y < 0f) up3D = -up3D; right3D = up3D.Cross(fwd3D).Normalized();
            topBase = MathF.Max(_ground.Sample(mx, mz), MathF.Max((gL + gR) * 0.5f, (gB + gF) * 0.5f)) + 0.16f; return true;
        }
        private void EmitClippedHedgeRun(float originX, float originZ, Vector3 wRight, Vector3 wOut, float lat0, float lat1, float out0, float out1, float thickM, float heightM, Color colA, Color colB, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float ax = originX + wRight.X * lat0 + wOut.X * out0, az = originZ + wRight.Z * lat0 + wOut.Z * out0, dx = (originX + wRight.X * lat1 + wOut.X * out1) - ax, dz = (originZ + wRight.Z * lat1 + wOut.Z * out1) - az, totalLen = MathF.Sqrt(dx * dx + dz * dz);
            if (totalLen < 1.2f) return;
            int segs = Math.Max(1, (int)MathF.Ceiling(totalLen / 2.6f)); float roadPad = 1.85f + thickM * 0.5f;
            var side2 = new Vector3(dz / totalLen, 0f, -dx / totalLen);
            for (var k = 0; k < segs; k++)
            {
                float t0 = k / (float)segs, t1 = (k + 1) / (float)segs, x0 = ax + dx * t0, z0 = az + dz * t0, x1 = ax + dx * t1, z1 = az + dz * t1, mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
                if (!IsSegmentClearOfRoads(x0, z0, x1, z1, roadPad) || InDriveway(mx, mz) || _carparkRect.HasPoint(new Vector2(mx, mz))) continue;
                if (_fields != null && (_fields.InsideScaledBuilding(mx, mz, 0.25f) || _fields.InsideScaledBuilding(x0, z0, 0.15f) || _fields.InsideScaledBuilding(x1, z1, 0.15f))) continue;
                float g0 = _ground.Sample(x0, z0), g1 = _ground.Sample(x1, z1);
                var fwd3 = new Vector3(x1 - x0, g1 - g0, z1 - z0); float len3 = MathF.Max(0.2f, fwd3.Length()); fwd3 /= len3;
                curbXf.Add(RoadStrip(mx, (g0 + g1) * 0.5f + heightM * 0.5f - 0.22f, mz, side2, fwd3.Cross(side2).Normalized(), fwd3, thickM, heightM + 0.22f, len3 + 0.06f)); curbCol.Add((k & 1) == 0 ? colA : colB);
            }
        }

        private bool TryEmitCommercialLoadingCourt(WorldSimBuildingMeta b, Vector2 townAnchor, float maxDist2, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (b == null || (b.X - townAnchor.X) * (b.X - townAnchor.X) + (b.Z - townAnchor.Y) * (b.Z - townAnchor.Y) > maxDist2) return false;
            if (!BuildingKitAssigner.ComputeCommercialRearLoadingCourt(b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, BuildingKitMatcher.UseIdOf(b.Use), b.Height, _scene, out var axisToRoad, out var courtDepthM, out var facesWidth)) return false;
            float depthSpan = facesWidth ? b.Width : b.Depth, frontW = facesWidth ? b.Depth : b.Width;
            float actualCourt = depthSpan * (1f - Math.Clamp((depthSpan - courtDepthM) / MathF.Max(1f, depthSpan), 0.64f, 0.74f));
            if (actualCourt < 2.6f) return false;
            Vector3 wOut = new(-axisToRoad.X, 0f, -axisToRoad.Y), wRight = new(wOut.Z, 0f, -wOut.X);
            float startRearOffset = depthSpan * 0.5f - actualCourt, rx = b.X + wOut.X * startRearOffset, rz = b.Z + wOut.Z * startRearOffset;
            Color courtAsphalt = new(0.19f, 0.20f, 0.22f), dockApron = new(0.56f, 0.55f, 0.52f), kerbCol = new(0.62f, 0.60f, 0.57f);
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, -0.35f, 1.35f, frontW * 0.88f, dockApron, dockApron, curbXf, curbCol, ignoreBuildingCheck: true);
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, 1.25f, actualCourt + 0.15f, frontW * 0.90f, courtAsphalt, courtAsphalt.Lightened(0.03f), curbXf, curbCol, ignoreBuildingCheck: true);
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, actualCourt - 0.22f, actualCourt + 0.14f, frontW * 0.92f, kerbCol, kerbCol, curbXf, curbCol, ignoreBuildingCheck: true);
            return true;
        }

        private static bool IsDetachedResidentialHouse(WorldSimBuildingMeta b, Vector2 townAnchor, float maxDist2)
        {
            if (b == null || b.Width < 4.2f || b.Depth < 4.0f || b.Height >= BuildingKitMatcher.TowerMinH || b.Width * b.Depth > 420f) return false;
            if ((b.X - townAnchor.X) * (b.X - townAnchor.X) + (b.Z - townAnchor.Y) * (b.Z - townAnchor.Y) > maxDist2 || string.IsNullOrEmpty(b.Use)) return false;
            return b.Use.Contains("house", StringComparison.OrdinalIgnoreCase) || b.Use.Contains("res", StringComparison.OrdinalIgnoreCase) || b.Use.Contains("home", StringComparison.OrdinalIgnoreCase) || b.Use.Contains("dwelling", StringComparison.OrdinalIgnoreCase) || (b.Use.Equals("other", StringComparison.OrdinalIgnoreCase) && b.Height < 10.5f);
        }

        private void EmitSlopedConcreteStrip(float cx, float cz, Vector3 wRight, Vector3 wOut, float lat, float startOut, float endOut, float widthM, Color colA, Color colB, List<Transform3D> curbXf, List<Color> curbCol, bool ignoreBuildingCheck = false)
        {
            float runLen = endOut - startOut;
            if (runLen < 0.4f) return;
            int steps = Math.Max(1, (int)MathF.Ceiling(runLen / 2.2f));
            float stepLen = runLen / steps, baseX = cx + wRight.X * lat, baseZ = cz + wRight.Z * lat, hw = widthM * 0.48f;
            bool isScrub = colA == ScrubOlive || colA == ScrubMulch;
            for (var k = 0; k < steps; k++)
            {
                float o0 = startOut + k * stepLen, o1 = o0 + stepLen, x0 = baseX + wOut.X * o0, z0 = baseZ + wOut.Z * o0, x1 = baseX + wOut.X * o1, z1 = baseZ + wOut.Z * o1, mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
                if (!ignoreBuildingCheck && o0 > 0.35f && _fields != null && _fields.InsideBuilding(mx, mz, 0.15f)) break;
                if (isScrub && !IsSegmentClearOfRoads(x0, z0, x1, z1, 1.90f)) continue;
                float g0 = _ground.Sample(x0, z0), g1 = _ground.Sample(x1, z1), gL = _ground.Sample(mx - wRight.X * hw, mz - wRight.Z * hw), gR = _ground.Sample(mx + wRight.X * hw, mz + wRight.Z * hw);
                var fwdRaw = new Vector3(x1 - x0, g1 - g0, z1 - z0);
                float len3D = MathF.Max(0.1f, fwdRaw.Length()), topY = MathF.Max((g0 + g1) * 0.5f, (gL + gR) * 0.5f) + 0.14f;
                var fwd3D = fwdRaw / len3D; var upVec = fwd3D.Cross(new Vector3(wRight.X * (hw * 2f), gR - gL, wRight.Z * (hw * 2f)).Normalized()).Normalized();
                if (upVec.Y < 0f) upVec = -upVec;
                curbXf.Add(RoadStrip(mx, topY - 0.34f, mz, upVec.Cross(fwd3D).Normalized(), upVec, fwd3D, widthM, 0.68f, len3D + 0.06f)); curbCol.Add((k & 1) == 0 ? colA : colB);
            }
        }
    }
}
