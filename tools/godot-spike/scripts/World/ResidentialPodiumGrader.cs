// ResidentialPodiumGrader.cs — port of residential-lot-grading.js computeGradedSingleStoreyFloorY: single-storey
// residential houses sit at most 0.62 m above the front sidewalk, cutting up to 1.95 m uphill behind.

using System;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public static class ResidentialPodiumGrader
    {
        public const float MaxFrontPodiumRiseM = 0.62f;
        private const float SingleStoreyMaxH = 6.2f;
        private const float MaxUphillCutM = 1.95f;
        private const float RoadSearchM = 44f;

        public readonly record struct NearRoad(float X, float Z, float Dist, float HalfWidth);

        // Returns the graded floor Y, or null when the house needs no podium change.
        public static float? GradedFloorY(in SceneBuildingRec b, NearRoad? road, WorldTerrainSampler terrain)
        {
            if (b.District != 0 || b.H > SingleStoreyMaxH || b.W * b.D > 240f || road == null || terrain == null) return null;
            var r = road.Value;
            float cx = b.Cx, cz = b.Cz;
            float cY0 = MathF.Cos(b.YawRad), sY0 = MathF.Sin(b.YawRad);
            float dx = r.X - cx, dz = r.Z - cz;
            float px = dx * cY0 - dz * sY0, pz = dx * sY0 + dz * cY0;
            var k = MathF.Abs(px) - b.W * 0.5f > MathF.Abs(pz) - b.D * 0.5f ? (px >= 0 ? 1 : 3) : (pz >= 0 ? 0 : 2);
            var yaw = b.YawRad + k * MathF.PI * 0.5f;
            var swap = (k & 1) == 1;
            float hw = (swap ? b.D : b.W) * 0.5f, hd = (swap ? b.W : b.D) * 0.5f;
            float cY = MathF.Cos(yaw), sY = MathF.Sin(yaw);
            var probe = Math.Clamp(MathF.Max(1.2f, r.Dist) - hd - r.HalfWidth - 1.1f, 1.5f, 5.2f);
            float Ty(float lx, float lz) => terrain.Sample(cx + lx * cY + lz * sY, cz - lx * sY + lz * cY);
            var frontSwY = Ty(0, hd + probe) * 0.5f + Ty(-hw * 0.65f, hd + probe) * 0.25f + Ty(hw * 0.65f, hd + probe) * 0.25f;
            float hFL = Ty(-hw, hd), hFC = Ty(0, hd), hFR = Ty(hw, hd), hBL = Ty(-hw, -hd), hBR = Ty(hw, -hd);
            var frontWallAvg = (hFL + hFC + hFR) / 3f;
            var maxCorner = MathF.Max(MathF.Max(hFL, hFR), MathF.Max(hBL, hBR));
            var ungradedRefY = MathF.Max(float.IsFinite(b.Y) ? b.Y : -1e9f, maxCorner + 0.06f);
            if (ungradedRefY - frontSwY <= MaxFrontPodiumRiseM + 0.03f) return null;
            if (maxCorner - frontSwY > MaxUphillCutM + MaxFrontPodiumRiseM + 0.6f) return null;
            var minDoorClear = MathF.Max(frontSwY + 0.28f, MathF.Min(frontWallAvg + 0.32f, hFC + 0.32f));
            var target = Math.Clamp(MathF.Max(minDoorClear, maxCorner - MaxUphillCutM), frontSwY + 0.26f, frontSwY + MaxFrontPodiumRiseM);
            return target >= ungradedRefY - 0.12f ? null : target;
        }

        public static NearRoad? FindNearestRoad(LoadedWorldSimScene scene, float x, float z)
        {
            var roads = scene?.QueryPolylinesNear(x, z, RoadSearchM);
            if (roads == null) return null;
            NearRoad? best = null;
            var bestD2 = RoadSearchM * RoadSearchM;
            foreach (var road in roads)
            {
                var pts = road.pointsXZ;
                if (pts == null) continue;
                var hw = road.widthMeters > 0 ? road.widthMeters * 0.5f : 3.5f;
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    var (rx, rz) = ClosestOnSegment(pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y, x, z);
                    var d2 = (x - rx) * (x - rx) + (z - rz) * (z - rz);
                    if (d2 >= bestD2) continue;
                    bestD2 = d2;
                    best = new NearRoad(rx, rz, MathF.Sqrt(d2), hw);
                }
            }
            return best;
        }

        private static (float, float) ClosestOnSegment(float ax, float az, float bx, float bz, float x, float z)
        {
            float sx = bx - ax, sz = bz - az;
            var len2 = sx * sx + sz * sz;
            var t = len2 > 1e-4f ? Math.Clamp(((x - ax) * sx + (z - az) * sz) / len2, 0f, 1f) : 0f;
            return (ax + sx * t, az + sz * t);
        }
    }
}
