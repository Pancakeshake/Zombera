// GodotStreetscapeDresser.ResidentialPaths.cs — R33-A2 residential lot footpaths & concrete driveways:
// connects detached suburban houses (within 420m of townAnchor) cleanly from front porches & side garage bays
// to street sidewalks/curbs using terrain-hugging sloped concrete segments batched into RoadCurbsAndGutters
// (ZERO extra draw calls!).
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private void EmitResidentialPathsAndDriveways(
            Vector2 townAnchor, List<Transform3D> curbXf, List<Color> curbCol)
        {
            if (_scene?.Buildings == null || _ground == null) return;
            const float maxDist2 = 420f * 420f;
            var pathCol = new Color(0.58f, 0.57f, 0.54f);
            var driveColA = new Color(0.52f, 0.51f, 0.49f);
            var driveColB = new Color(0.49f, 0.48f, 0.46f);
            int paths = 0, drives = 0;

            for (var bi = 0; bi < _scene.Buildings.Count; bi++)
            {
                var b = _scene.Buildings[bi];
                if (!IsDetachedResidentialHouse(b, townAnchor, maxDist2)) continue;
                var near = FindNearestPavedRoad(b.X, b.Z, 35f);
                if (near == null) continue;
                var road = near.Value;

                float rdx = road.X - b.X, rdz = road.Z - b.Z;
                var walls = BuildWalls(b);
                int front = FindRoadFacingWall(walls, rdx, rdz);
                var w = walls[front];
                float wallToRoadEdge = (rdx * w.nx + rdz * w.nz) - road.HalfWidth - w.half;
                if (wallToRoadEdge < 1.4f || wallToRoadEdge > 26f) continue;

                float cx = b.X + w.nx * w.half, cz = b.Z + w.nz * w.half;
                var wOut = new Vector3(w.nx, 0f, w.nz);
                var wRight = new Vector3(w.nz, 0f, -w.nx);

                uint h = BuildingKitMatcher.SpatialHash(b.X, b.Z);
                bool hasDrive = (h % 100) < 55 && w.wide >= 6.8f;
                float sideSign = ((h >> 8) & 1) == 0 ? 1f : -1f;
                float pathLat = hasDrive ? -sideSign * MathF.Min(1.25f, w.wide * 0.18f) : 0f;

                // Front porch concrete landing pad + 1.25m garden footpath straight out to the street sidewalk
                float pathEnd = MathF.Max(1.2f, wallToRoadEdge - 1.30f);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, -0.15f, 1.05f, 1.90f, pathCol, pathCol, curbXf, curbCol);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, pathLat, 0.95f, pathEnd, 1.25f, pathCol, pathCol.Darkened(0.03f), curbXf, curbCol);
                paths++;

                // Side garage bay 3.0m weathered concrete driveway straight out to the curb apron (never crosses into asphalt!)
                if (!hasDrive) continue;
                float driveLat = sideSign * (w.wide * 0.5f - 1.65f);
                float driveEnd = MathF.Max(1.5f, wallToRoadEdge - 0.16f);
                EmitSlopedConcreteStrip(cx, cz, wRight, wOut, driveLat, -0.15f, driveEnd, 3.00f, driveColA, driveColB, curbXf, curbCol);
                drives++;
            }

            if (paths > 0) GD.Print($"[RES_PATHS] footpaths={paths} driveways={drives}");
        }

        private static bool IsDetachedResidentialHouse(WorldSimBuildingMeta b, Vector2 townAnchor, float maxDist2)
        {
            if (b == null || b.Width < 5.0f || b.Depth < 4.0f || b.Height > 8.5f || b.Width * b.Depth > 300f) return false;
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
            List<Transform3D> curbXf, List<Color> curbCol)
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
                // Keep path/driveway strictly outside neighboring building footprints
                if (o0 > 0.35f && _fields != null && _fields.InsideBuilding(mx, mz, 0.15f)) break;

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
