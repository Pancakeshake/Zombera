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
        private static readonly Color WallCedar = new(0.56f, 0.38f, 0.24f);
        private static readonly Color WallCream = new(0.76f, 0.74f, 0.69f);
        private static readonly Color PathConcrete = new(0.68f, 0.67f, 0.63f);
        private static readonly Color DriveConcreteA = new(0.65f, 0.64f, 0.60f);
        private static readonly Color DriveConcreteB = new(0.60f, 0.59f, 0.55f);
        private static readonly Color GravelA = new(0.66f, 0.60f, 0.49f);
        private static readonly Color GravelB = new(0.61f, 0.55f, 0.44f);
        private static readonly Color CedarDeck = new(0.52f, 0.34f, 0.21f);
        private static readonly Color Flagstone = new(0.68f, 0.62f, 0.53f);
        private static readonly Color GardenSoil = new(0.20f, 0.14f, 0.10f);
        private static readonly Color GardenCrop = new(0.20f, 0.38f, 0.15f);
        private static readonly Color GardenBorder = new(0.46f, 0.32f, 0.20f);

        private void EmitResidentialPathsAndDriveways(
            Vector2 townAnchor, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (_scene?.Buildings == null || _ground == null) return;
            const float maxDist2 = 420f * 420f;
            int lots = 0, courts = 0;

            for (var bi = 0; bi < _scene.Buildings.Count; bi++)
            {
                var b = _scene.Buildings[bi];
                if (TryEmitCommercialLoadingCourt(b, townAnchor, maxDist2, curbXf, curbCol)) { courts++; continue; }
                if (!IsDetachedResidentialHouse(b, townAnchor, maxDist2)) continue;
                var near = FindNearestPavedRoad(b.X, b.Z, 35f);
                if (near == null) continue;
                var road = near.Value;

                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                var walls = BuildWalls(b);
                var w = walls[FindRoadFacingWall(walls, rdx, rdz)];
                float wallToRoadEdge = (rdx * w.nx + rdz * w.nz) - road.HalfWidth - w.half;
                if (wallToRoadEdge < 1.4f || wallToRoadEdge > 26f) continue;

                float cx = b.X + w.nx * w.half, cz = b.Z + w.nz * w.half;
                var wOut = new Vector3(w.nx, 0f, w.nz);
                var wRight = new Vector3(w.nz, 0f, -w.nx);
                uint h = BuildingKitMatcher.SpatialHash(b.X, b.Z);
                int yardType = (int)((h >> 4) % 4u);
                float sideSign = ((h >> 8) & 1u) == 0u ? 1f : -1f;

                EmitVariedFrontDrivewayAndPath(yardType, cx, cz, wRight, wOut, w.wide, wallToRoadEdge, sideSign, curbXf, curbCol);
                EmitPerimeterYardHedges(yardType, b, cx, cz, wRight, wOut, w.wide, w.half, wallToRoadEdge, sideSign, curbXf, curbCol);
                EmitBackyardDeckOrPatio(yardType, b, wRight, wOut, w.wide, w.half, sideSign, curbXf, curbCol);
                lots++;
            }

            if (lots > 0 || courts > 0) GD.Print($"[RES_YARDS] lots={lots} commercialCourts={courts}");
        }

        // Four visually distinct residential driveway + footpath compositions legible from 320 m overview.
        private void EmitVariedFrontDrivewayAndPath(
            int yardType, float cx, float cz, Vector3 wRight, Vector3 wOut, float wide,
            float wallToRoad, float sideSign, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float pathEnd = MathF.Max(1.2f, wallToRoad - 1.30f);
            float driveEnd = MathF.Max(1.5f, wallToRoad - 0.16f);
            // Align driveway center cleanly with ResidentialDetails' detached side garage/outbuilding bay!
            float driveLat = sideSign * MathF.Min(wide * 0.5f + 0.55f, 7.25f);
            float pathLat = -sideSign * MathF.Min(1.65f, wide * 0.20f);

            switch (yardType)
            {
                case 0: // Wide 4.2m bright double-car concrete driveway straight to detached garage + stone front walk
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.45f, 1.35f, 2.50f, Flagstone, Flagstone, curbXf, curbCol);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, 1.25f, pathEnd, 1.45f, PathConcrete, PathConcrete.Darkened(0.03f), curbXf, curbCol);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat, -3.60f, driveEnd, 4.15f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                    break;
                case 1: // Warm crushed-gravel 3.8m side-entry driveway directly into detached garage + L-bend concrete walk
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat, -4.40f, driveEnd, 3.80f, GravelA, GravelB, curbXf, curbCol);
                    float midOut = MathF.Min(pathEnd * 0.52f, 3.2f);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.45f, midOut + 0.4f, 1.45f, PathConcrete, PathConcrete, curbXf, curbCol);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat * 0.20f, midOut, pathEnd, 1.45f, PathConcrete, PathConcrete.Darkened(0.03f), curbXf, curbCol);
                    break;
                case 2: // Wide 3.6m concrete driveway + bold sandstone front patio terrace + side garden stone path
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat - sideSign * 0.55f, -0.65f, driveEnd, 3.60f, DriveConcreteA, DriveConcreteB, curbXf, curbCol);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.45f, 2.25f, 3.40f, Flagstone, Flagstone, curbXf, curbCol);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, 2.15f, pathEnd, 1.40f, Flagstone, PathConcrete, curbXf, curbCol);
                    break;
                default: // Paved warm flagstone front entry courtyard + bright stone garden walkway wrapping around to rear
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, 0f, -0.45f, MathF.Min(3.15f, pathEnd), MathF.Min(wide * 0.52f, 5.40f), Flagstone, GravelA, curbXf, curbCol);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, MathF.Min(2.7f, pathEnd - 0.4f), pathEnd, 1.55f, PathConcrete, PathConcrete.Darkened(0.03f), curbXf, curbCol);
                    EmitSlopedConcreteStrip(cx, cz, wRight, wOut, -sideSign * MathF.Min(wide * 0.5f + 1.15f, 8.2f), -5.4f, 2.4f, 1.45f, PathConcrete, Flagstone, curbXf, curbCol);
                    break;
            }
        }

        // Bold 320 m-legible clipped dark-green hedges & cedar/cream boundary walls enclosing varied suburban yards.
        private void EmitPerimeterYardHedges(
            int yardType, WorldSimBuildingMeta b, float cx, float cz, Vector3 wRight, Vector3 wOut,
            float wide, float halfD, float wallToRoad, float sideSign, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float lotHalfW = MathF.Min(wide * 0.5f + 2.5f, 9.45f);
            float frontHedgeOut = MathF.Min(wallToRoad - 1.95f, 6.2f);
            float rearOut = -halfD * 2f - 2.65f;
            float sA = sideSign * lotHalfW, sB = -sideSign * lotHalfW;

            if (yardType == 0)
            {
                // Front clipped dark-green street hedge + full-length dark-green side privacy hedge + rear cedar enclosure wall
                if (frontHedgeOut >= 1.8f)
                    EmitClippedHedgeRun(cx, cz, wRight, wOut, MathF.Min(-sideSign * 0.6f, sB), MathF.Max(-sideSign * 0.6f, sB), frontHedgeOut, frontHedgeOut, 1.15f, 1.32f, HedgeDark, HedgeMid, curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, MathF.Max(0.8f, frontHedgeOut - 0.4f), 1.10f, 1.38f, HedgeDark, HedgeMid, curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, -lotHalfW * 0.90f, lotHalfW * 0.90f, rearOut, rearOut, 0.44f, 1.38f, WallCedar, WallCedar.Darkened(0.06f), curbXf, curbCol);
            }
            else if (yardType == 1)
            {
                // Crisp warm-cedar rectangular backyard fence enclosure + front garden hedge bed
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sA, sA, rearOut, -0.4f, 0.44f, 1.38f, WallCedar, WallCedar.Darkened(0.06f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, 0.6f, 0.44f, 1.38f, WallCedar, WallCedar.Darkened(0.06f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, -lotHalfW * 0.92f, lotHalfW * 0.92f, rearOut, rearOut, 1.12f, 1.36f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else if (yardType == 2)
            {
                // Twin dark-green lot-line hedges framing the whole parcel + pale-cream front boundary garden wall
                if (frontHedgeOut >= 1.6f)
                    EmitClippedHedgeRun(cx, cz, wRight, wOut, MathF.Min(-sideSign * 0.5f, sB), MathF.Max(-sideSign * 0.5f, sB), frontHedgeOut, frontHedgeOut, 0.48f, 1.05f, WallCream, WallCream.Darkened(0.04f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, MathF.Max(0.6f, frontHedgeOut - 0.5f), 1.12f, 1.36f, HedgeDark, HedgeMid, curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sA, sA, rearOut, MathF.Max(0.4f, frontHedgeOut - 1.2f), 1.08f, 1.32f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            else
            {
                // Crisp pale-cream walled U-courtyard rear garden + lush dark-green front shrub hedge
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sA, sA, rearOut, 0.4f, 0.44f, 1.36f, WallCream, WallCream.Darkened(0.04f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, sB, sB, rearOut, 0.8f, 0.44f, 1.36f, WallCream, WallCream.Darkened(0.04f), curbXf, curbCol);
                EmitClippedHedgeRun(cx, cz, wRight, wOut, -lotHalfW * 0.92f, lotHalfW * 0.92f, rearOut, rearOut, 0.46f, 1.38f, WallCream, WallCream.Darkened(0.04f), curbXf, curbCol);
                if (frontHedgeOut >= 1.8f)
                    EmitClippedHedgeRun(cx, cz, wRight, wOut, sA * 0.35f, sA * 0.92f, frontHedgeOut, frontHedgeOut, 1.12f, 1.25f, HedgeDark, HedgeMid, curbXf, curbCol);
            }
            _ = b;
        }

        // High-contrast backyard cedar decks, bright sandstone patios, stone paths & dark-loam veggie plots.
        private void EmitBackyardDeckOrPatio(
            int yardType, WorldSimBuildingMeta b, Vector3 wRight, Vector3 wOut,
            float wide, float halfD, float sideSign, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float bx = b.X - wOut.X * halfD, bz = b.Z - wOut.Z * halfD;
            var backOut = -wOut;
            float probeX = bx + backOut.X * 2.2f, probeZ = bz + backOut.Z * 2.2f;
            if (_fields != null && (_fields.InsideBuilding(probeX, probeZ, 0.35f) || _fields.RoadEdgeDist(probeX, probeZ) < 1.2f))
                return;

            float lat = -sideSign * MathF.Min(wide * 0.16f, 2.2f);
            if (yardType == 0 || yardType == 2)
            {
                // Warm cedar timber garden deck + bright stone garden stepping path extending into the yard
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, lat, -0.35f, 3.15f, MathF.Min(wide * 0.42f, 5.6f), CedarDeck, CedarDeck.Darkened(0.08f), curbXf, curbCol);
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, sideSign * MathF.Min(wide * 0.24f, 3.2f), 0.25f, 3.45f, 1.25f, PathConcrete, Flagstone, curbXf, curbCol);
            }
            else
            {
                // Bright warm sandstone backyard patio + rich dark-loam raised vegetable garden plot with lush crop rows!
                EmitSlopedConcreteStrip(bx, bz, wRight, backOut, lat, -0.35f, 3.35f, MathF.Min(wide * 0.44f, 6.0f), Flagstone, GravelA, curbXf, curbCol);
                float bedLat = sideSign * MathF.Min(wide * 0.26f, 3.8f);
                EmitRaisedGardenBed(bx, bz, wRight, backOut, bedLat, 1.95f, 3.80f, 2.45f, curbXf, curbCol);
            }
        }

        private void EmitRaisedGardenBed(
            float originX, float originZ, Vector3 wRight, Vector3 wOut, float lat, float outDist,
            float bedW, float bedD, List<Transform3D> curbXf, List<Color> curbCol)
        {
            float mx = originX + wRight.X * lat + wOut.X * outDist;
            float mz = originZ + wRight.Z * lat + wOut.Z * outDist;
            if (_fields != null && (_fields.InsideBuilding(mx, mz, 0.25f) || _fields.RoadEdgeDist(mx, mz) < 1.1f)) return;
            float gy = _ground.Sample(mx, mz);
            curbXf.Add(RoadStrip(mx, gy + 0.14f, mz, wRight, Vector3.Up, wOut, bedW + 0.30f, 0.36f, bedD + 0.30f));
            curbCol.Add(GardenBorder);
            curbXf.Add(RoadStrip(mx, gy + 0.24f, mz, wRight, Vector3.Up, wOut, bedW, 0.20f, bedD));
            curbCol.Add(GardenSoil);
            for (int r = -1; r <= 1; r++)
            {
                float rx = mx + wOut.X * (r * bedD * 0.28f), rz = mz + wOut.Z * (r * bedD * 0.28f);
                curbXf.Add(RoadStrip(rx, gy + 0.36f, rz, wRight, Vector3.Up, wOut, bedW * 0.86f, 0.22f, 0.38f));
                curbCol.Add(GardenCrop);
            }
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
            float shrink = Math.Clamp((depthSpan - courtDepthM) / MathF.Max(1f, depthSpan), 0.67f, 0.80f);
            float actualCourt = depthSpan * (1f - shrink);
            if (actualCourt < 2.6f) return false;

            var wOut = new Vector3(-axisToRoad.X, 0f, -axisToRoad.Y); // outward from stepped-back rear wall
            var wRight = new Vector3(wOut.Z, 0f, -wOut.X);
            float startRearOffset = depthSpan * 0.5f - actualCourt;
            float rx = b.X + wOut.X * startRearOffset, rz = b.Z + wOut.Z * startRearOffset;
            var courtAsphalt = new Color(0.24f, 0.25f, 0.27f);
            var dockApron = new Color(0.47f, 0.46f, 0.44f);
            var kerbCol = new Color(0.56f, 0.55f, 0.52f);

            // Concrete loading apron directly along stepped rear wall + dark asphalt service bay pad + rear kerb edge.
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, -0.35f, 1.35f, frontW * 0.88f, dockApron, dockApron, curbXf, curbCol, ignoreBuildingCheck: true);
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, 1.25f, actualCourt + 0.15f, frontW * 0.90f, courtAsphalt, courtAsphalt.Lightened(0.03f), curbXf, curbCol, ignoreBuildingCheck: true);
            EmitSlopedConcreteStrip(rx, rz, wRight, wOut, 0f, actualCourt - 0.22f, actualCourt + 0.14f, frontW * 0.92f, kerbCol, kerbCol, curbXf, curbCol, ignoreBuildingCheck: true);
            return true;
        }

        private static bool IsDetachedResidentialHouse(WorldSimBuildingMeta b, Vector2 townAnchor, float maxDist2)
        {
            if (b == null || b.Width < 5.0f || b.Depth < 4.0f || b.Height >= BuildingKitMatcher.TowerMinH || b.Width * b.Depth > 300f) return false;
            float dx = b.X - townAnchor.X, dz = b.Z - townAnchor.Y;
            if (dx * dx + dz * dz > maxDist2) return false;
            var use = b.Use;
            if (string.IsNullOrEmpty(use)) return false;
            return use.Contains("house", StringComparison.OrdinalIgnoreCase)
                || use.Contains("res", StringComparison.OrdinalIgnoreCase)
                || use.Contains("home", StringComparison.OrdinalIgnoreCase)
                || use.Contains("dwelling", StringComparison.OrdinalIgnoreCase);
        }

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

            for (var k = 0; k < steps; k++)
            {
                float o0 = startOut + k * stepLen, o1 = o0 + stepLen;
                float x0 = baseX + wOut.X * o0, z0 = baseZ + wOut.Z * o0;
                float x1 = baseX + wOut.X * o1, z1 = baseZ + wOut.Z * o1;
                float mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
                if (!ignoreBuildingCheck && o0 > 0.35f && _fields != null && _fields.InsideBuilding(mx, mz, 0.15f)) break;

                float g0 = _ground.Sample(x0, z0), g1 = _ground.Sample(x1, z1);
                var fwd3D = new Vector3(x1 - x0, g1 - g0, z1 - z0);
                float len3D = MathF.Max(0.1f, fwd3D.Length());
                fwd3D /= len3D;
                var upVec = fwd3D.Cross(wRight).Normalized();
                float topY = (g0 + g1) * 0.5f + 0.08f;
                const float slabH = 0.22f; // buried 14cm below lawn so sloped paths never float!
                curbXf.Add(RoadStrip(mx, topY - slabH * 0.5f, mz, wRight, upVec, fwd3D, widthM, slabH, len3D + 0.04f));
                curbCol.Add((k & 1) == 0 ? colA : colB);
            }
        }
    }
}
