using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Oriented bounding box guard for one placed building, carrying wall-podium padding and
    ///     a bitmask of street-facing faces (+X=1, -X=2, +Z=4, -Z=8) whose entrance stairs/landings
    ///     require additional vehicle clearance.
    /// </summary>
    public readonly struct ParkedBuildingObbGuard
    {
        public readonly float X;
        public readonly float Z;
        public readonly float HalfW;
        public readonly float HalfD;
        public readonly float Cos;
        public readonly float Sin;
        public readonly bool IsCommercial;
        public readonly int StreetFaceMask;

        public ParkedBuildingObbGuard(
            float x, float z, float halfW, float halfD, float yawRad, bool isCommercial, int streetFaceMask)
        {
            X = x;
            Z = z;
            HalfW = halfW;
            HalfD = halfD;
            Cos = Mathf.Cos(yawRad);
            Sin = Mathf.Sin(yawRad);
            IsCommercial = isCommercial;
            StreetFaceMask = streetFaceMask;
        }

        public static ParkedBuildingObbGuard FromAxisAlignedFootprint(
            Rect footprintXZ, bool isCommercial, int streetFaceMask)
        {
            return new ParkedBuildingObbGuard(
                footprintXZ.center.x, footprintXZ.center.y,
                footprintXZ.width * 0.5f, footprintXZ.height * 0.5f,
                0f, isCommercial, streetFaceMask);
        }
    }

    /// <summary>One road centerline segment plus carriageway half-width for sidewalk setback checks.</summary>
    public readonly struct ParkedRoadSegmentGuard
    {
        public readonly float Ax;
        public readonly float Az;
        public readonly float Bx;
        public readonly float Bz;
        public readonly float HalfWidth;

        public ParkedRoadSegmentGuard(float ax, float az, float bx, float bz, float halfWidth)
        {
            Ax = ax;
            Az = az;
            Bx = bx;
            Bz = bz;
            HalfWidth = halfWidth;
        }
    }

    /// <summary>
    ///     9-point OBB parked-vehicle exclusion guards (center + 4 corners + 4 edge midpoints plus
    ///     inverse building-corner check) against building footprints, raised podiums/skirts,
    ///     street-facing entrance stair aprons, sidewalk/curb setback (&gt;= 2.25 m from road edge),
    ///     and reserved commercial pedestrian crossing / ADA transfer corridors.
    /// </summary>
    public static partial class CityParkedCarPlacer
    {
        public const float DefaultCarHalfWidthMeters = 0.95f;
        public const float DefaultCarHalfLengthMeters = 2.35f;
        public const float DefaultMotoHalfWidthMeters = 0.55f;
        public const float DefaultMotoHalfLengthMeters = 1.20f;
        public const float SidewalkCurbSetbackMeters = 2.25f;
        public const float CommercialWallPodiumPadMeters = 1.65f;
        public const float ResidentialWallPodiumPadMeters = 1.10f;
        public const float CommercialFrontStairPadMeters = 4.20f;
        public const float ResidentialFrontStairPadMeters = 2.60f;
        private const float CommercialStairWidthPadMeters = 1.50f;
        private const float ResidentialStairWidthPadMeters = 0.90f;

        public static List<ParkedRoadSegmentGuard> BuildRoadSegmentGuards(IReadOnlyList<RoadPolyline> roads)
        {
            var segs = new List<ParkedRoadSegmentGuard>(roads != null ? roads.Count * 4 : 0);
            if (roads == null)
                return segs;

            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r]?.pointsXZ;
                if (pts == null || pts.Count < 2)
                    continue;
                var hw = Mathf.Max(2.4f, roads[r].widthMeters * 0.5f);
                for (var i = 1; i < pts.Count; i++)
                    segs.Add(new ParkedRoadSegmentGuard(pts[i - 1].x, pts[i - 1].y, pts[i].x, pts[i].y, hw));
            }
            return segs;
        }

        public static int ComputeStreetFaceMask(
            float bx, float bz, float halfW, float halfD, float cos, float sin, bool isCommercial,
            IReadOnlyList<ParkedRoadSegmentGuard> roads)
        {
            if (roads == null || roads.Count == 0)
                return 0;

            var maxFaceDist = isCommercial ? 14.0f : 11.0f;
            var mask = 0;
            if (IsPointWithinRoadMargin(bx + halfW * cos, bz - halfW * sin, maxFaceDist, roads)) mask |= 1;
            if (IsPointWithinRoadMargin(bx - halfW * cos, bz + halfW * sin, maxFaceDist, roads)) mask |= 2;
            if (IsPointWithinRoadMargin(bx + halfD * sin, bz + halfD * cos, maxFaceDist, roads)) mask |= 4;
            if (IsPointWithinRoadMargin(bx - halfD * sin, bz - halfD * cos, maxFaceDist, roads)) mask |= 8;
            return mask;
        }

        public static int StreetFaceMaskForBlockFace(BlockFace face) => face switch
        {
            BlockFace.East => 1,
            BlockFace.West => 2,
            BlockFace.North => 4,
            _ => 8
        };

        /// <summary>
        ///     Validates a parked vehicle's 9-point OBB against road sidewalks/curbs, buildings + podiums
        ///     + street-facing entrance stairs, and reserved commercial pedestrian crossing corridors.
        /// </summary>
        public static bool IsVehicleObbClear(
            Vector2 centerXZ,
            float yawDegrees,
            float halfWidthMeters,
            float halfLengthMeters,
            IReadOnlyList<ParkedBuildingObbGuard> buildingGuards,
            IReadOnlyList<ParkedRoadSegmentGuard> roadGuards,
            IReadOnlyList<Rect> excludedCorridors = null,
            bool checkSidewalkSetback = true)
        {
            var yawRad = yawDegrees * Mathf.Deg2Rad;
            var cv = Mathf.Cos(yawRad);
            var sv = Mathf.Sin(yawRad);

            Span<Vector2> pts = stackalloc Vector2[9];
            FillVehicleObbSamplePoints(centerXZ.x, centerXZ.y, cv, sv, halfWidthMeters, halfLengthMeters, pts);

            if (checkSidewalkSetback && roadGuards != null && roadGuards.Count > 0)
            {
                for (var i = 0; i < pts.Length; i++)
                    if (IsPointWithinRoadMargin(pts[i].x, pts[i].y, SidewalkCurbSetbackMeters, roadGuards))
                        return false;
            }

            if (excludedCorridors != null && excludedCorridors.Count > 0)
            {
                if (DoesVehicleObbHitAnyRect(centerXZ, cv, sv, halfWidthMeters, halfLengthMeters, pts, excludedCorridors))
                    return false;
            }

            if (buildingGuards != null && buildingGuards.Count > 0)
            {
                for (var b = 0; b < buildingGuards.Count; b++)
                    if (VehicleObbHitsBuildingOrStair(
                            centerXZ.x, centerXZ.y, cv, sv, halfWidthMeters, halfLengthMeters, pts, buildingGuards[b]))
                        return false;
            }

            return true;
        }

        internal static void FillVehicleObbSamplePoints(
            float cx, float cz, float cv, float sv, float hw, float hl, Span<Vector2> pts)
        {
            var rx = hw * cv;
            var rz = -hw * sv;
            var fx = hl * sv;
            var fz = hl * cv;
            pts[0] = new Vector2(cx, cz);
            pts[1] = new Vector2(cx + rx + fx, cz + rz + fz);
            pts[2] = new Vector2(cx - rx + fx, cz - rz + fz);
            pts[3] = new Vector2(cx + rx - fx, cz + rz - fz);
            pts[4] = new Vector2(cx - rx - fx, cz - rz - fz);
            pts[5] = new Vector2(cx + fx, cz + fz);
            pts[6] = new Vector2(cx - fx, cz - fz);
            pts[7] = new Vector2(cx + rx, cz + rz);
            pts[8] = new Vector2(cx - rx, cz - rz);
        }

        private static bool IsPointWithinRoadMargin(
            float x, float z, float marginMeters, IReadOnlyList<ParkedRoadSegmentGuard> roads)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var seg = roads[i];
                var abx = seg.Bx - seg.Ax;
                var abz = seg.Bz - seg.Az;
                var l2 = abx * abx + abz * abz;
                var t = l2 > 1e-5f ? Mathf.Clamp01(((x - seg.Ax) * abx + (z - seg.Az) * abz) / l2) : 0f;
                var dx = x - (seg.Ax + abx * t);
                var dz = z - (seg.Az + abz * t);
                var lim = marginMeters + seg.HalfWidth;
                if (dx * dx + dz * dz <= lim * lim)
                    return true;
            }
            return false;
        }

        private static bool DoesVehicleObbHitAnyRect(
            Vector2 centerXZ, float cv, float sv, float hw, float hl,
            ReadOnlySpan<Vector2> pts, IReadOnlyList<Rect> rects)
        {
            for (var r = 0; r < rects.Count; r++)
            {
                var rect = rects[r];
                for (var i = 0; i < pts.Length; i++)
                    if (rect.Contains(pts[i]))
                        return true;

                // Inverse check: corridor corner inside vehicle OBB.
                var guard = ParkedBuildingObbGuard.FromAxisAlignedFootprint(rect, false, 0);
                if (BuildingCornerInsideVehicleObb(centerXZ.x, centerXZ.y, cv, sv, hw, hl, guard, 0f))
                    return true;
            }
            return false;
        }

        private static bool VehicleObbHitsBuildingOrStair(
            float cx, float cz, float cv, float sv, float hw, float hl,
            ReadOnlySpan<Vector2> pts, ParkedBuildingObbGuard b)
        {
            var wallPad = b.IsCommercial ? CommercialWallPodiumPadMeters : ResidentialWallPodiumPadMeters;
            var frontPad = b.IsCommercial ? CommercialFrontStairPadMeters : ResidentialFrontStairPadMeters;
            var widePad = b.IsCommercial ? CommercialStairWidthPadMeters : ResidentialStairWidthPadMeters;

            for (var i = 0; i < pts.Length; i++)
                if (PointHitsBuildingOrFrontStair(pts[i].x, pts[i].y, b, wallPad, frontPad, widePad))
                    return true;

            return BuildingCornerInsideVehicleObb(cx, cz, cv, sv, hw, hl, b, wallPad);
        }

        private static bool PointHitsBuildingOrFrontStair(
            float px, float pz, ParkedBuildingObbGuard b, float wallPad, float frontPad, float widePad)
        {
            var dx = px - b.X;
            var dz = pz - b.Z;
            var lx = dx * b.Cos - dz * b.Sin;
            var lz = dx * b.Sin + dz * b.Cos;
            if (Mathf.Abs(lx) <= b.HalfW + wallPad && Mathf.Abs(lz) <= b.HalfD + wallPad)
                return true;
            if (b.StreetFaceMask == 0)
                return false;

            if ((b.StreetFaceMask & 1) != 0 && lx >= b.HalfW - 0.5f && lx <= b.HalfW + frontPad && Mathf.Abs(lz) <= b.HalfD + widePad) return true;
            if ((b.StreetFaceMask & 2) != 0 && lx <= -b.HalfW + 0.5f && lx >= -b.HalfW - frontPad && Mathf.Abs(lz) <= b.HalfD + widePad) return true;
            if ((b.StreetFaceMask & 4) != 0 && lz >= b.HalfD - 0.5f && lz <= b.HalfD + frontPad && Mathf.Abs(lx) <= b.HalfW + widePad) return true;
            if ((b.StreetFaceMask & 8) != 0 && lz <= -b.HalfD + 0.5f && lz >= -b.HalfD - frontPad && Mathf.Abs(lx) <= b.HalfW + widePad) return true;
            return false;
        }

        private static bool BuildingCornerInsideVehicleObb(
            float cx, float cz, float cv, float sv, float hw, float hl, ParkedBuildingObbGuard b, float pad)
        {
            var bw = b.HalfW + pad;
            var bd = b.HalfD + pad;
            for (var sx = -1; sx <= 1; sx += 2)
            for (var sz = -1; sz <= 1; sz += 2)
            {
                var wx = b.X + sx * bw * b.Cos + sz * bd * b.Sin;
                var wz = b.Z - sx * bw * b.Sin + sz * bd * b.Cos;
                var dx = wx - cx;
                var dz = wz - cz;
                var vlx = dx * cv - dz * sv;
                var vlz = dx * sv + dz * cv;
                if (Mathf.Abs(vlx) <= hw && Mathf.Abs(vlz) <= hl)
                    return true;
            }
            return false;
        }

        private static List<ParkedBuildingObbGuard> BuildGuardsFromAnchors(
            List<LotDoorAnchor> anchors, bool isCommercial, IReadOnlyList<ParkedRoadSegmentGuard> roadGuards)
        {
            var guards = new List<ParkedBuildingObbGuard>(anchors != null ? anchors.Count : 0);
            if (anchors == null)
                return guards;

            for (var i = 0; i < anchors.Count; i++)
            {
                var f = anchors[i].Footprint;
                if (f.width < 0.5f || f.height < 0.5f)
                    continue;
                var hw = f.width * 0.5f;
                var hd = f.height * 0.5f;
                var mask = ComputeStreetFaceMask(f.center.x, f.center.y, hw, hd, 1f, 0f, isCommercial, roadGuards);
                if (mask == 0 && anchors[i].HasDoor)
                    mask = MaskFromDoorOffset(f, anchors[i].Door);
                guards.Add(ParkedBuildingObbGuard.FromAxisAlignedFootprint(f, isCommercial, mask));
            }
            return guards;
        }

        private static int MaskFromDoorOffset(Rect footprint, Vector2 door)
        {
            var d = door - footprint.center;
            if (Mathf.Abs(d.x) >= Mathf.Abs(d.y))
                return d.x >= 0f ? 1 : 2;
            return d.y >= 0f ? 4 : 8;
        }
    }
}
