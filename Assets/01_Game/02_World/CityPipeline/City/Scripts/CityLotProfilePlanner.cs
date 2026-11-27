using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>
    ///     Building use, floors and floodplain flag for one planned city lot. This is the only
    ///     place that decides them, so the map export and the game read the same values.
    /// </summary>
    public static partial class CityLotProfilePlanner
    {
        private const float FloorHeightMeters = 3.4f;
        private const float FloodplainReachMeters = 150f;
        // The low bank: within 1 m above to 5 m below the local river/lake surface.
        private const float FloodplainMarginMeters = 1f;
        private const float FloodplainBankDepthMeters = 5f;
        private const float ServiceRowSpacingMeters = 24f;
        private const float CbdRadiusMeters = 350f;
        private const int CbdMinFloors = 8;
        private const int CbdFloorSpread = 23;
        private const float VacantPad = -1e8f;

        private static readonly string[] VillageServices = { "pub", "servo", "store" };

        private static readonly string[] TownServices =
        {
            "pub", "servo", "store", "school", "church", "police", "clinic",
            "pharmacy", "hardware", "supermarket"
        };

        /// <summary>Writes use, floodplain, floors and height onto every lot of one settlement.</summary>
        public static void Assign(IReadOnlyList<CityGroundLot> lots, int seed, CitySiteType siteType,
            Vector2 cityCenter, HydrologyPlan water, LandformField field, LandformField natural = null)
        {
            if (lots == null)
                return;

            for (var i = 0; i < lots.Count; i++)
                InitLot(lots[i], i, seed, siteType, cityCenter, water, field, natural ?? field);
            AssignServices(lots, seed, siteType);
        }

        private static void InitLot(CityGroundLot lot, int index, int seed, CitySiteType siteType,
            Vector2 cityCenter, HydrologyPlan water, LandformField field, LandformField natural)
        {
            var footprint = HasBuilding(lot) ? lot.Building : lot.Outline;
            lot.Floodplain = IsFloodplain(footprint, water, natural, field);
            if ((lot.Floodplain || siteType != CitySiteType.Village && IsForeshore(footprint, lot.Bounds, water)) && IsResidential(lot))
            {
                MakeOpenSpace(lot);
                return;
            }

            if (!HasBuilding(lot))
            {
                lot.Use = "vacant";
                lot.Floors = 0;
                lot.HeightMeters = 0f;
                return;
            }

            lot.Use = DefaultUse(ScaleDistrict(lot, siteType));
            lot.Floors = DefaultFloors(lot, index, seed, siteType, cityCenter);
            lot.HeightMeters = HeightOf(lot.Floors);
        }

        private static bool IsResidential(CityGroundLot lot) =>
            lot.DistrictType is CityDistrictType.Residential or CityDistrictType.Mixed;

        /// <summary>Low bank strips become open space; the house goes, the ground is not raised.</summary>
        private static void MakeOpenSpace(CityGroundLot lot)
        {
            lot.Use = AreaOf(lot) >= 1200f ? "oval" : "park";
            lot.Building = null;
            lot.Outline = null;
            lot.Pad = VacantPad;
            lot.FootDrop = 0f;
            lot.Floors = 0;
            lot.HeightMeters = 0f;
        }

        private static bool HasBuilding(CityGroundLot lot) =>
            lot != null && lot.Building != null && lot.Building.Length >= 3 && lot.Pad > VacantPad;

        private static string DefaultUse(CityGroundLot lot)
        {
            switch (lot.DistrictType)
            {
                case CityDistrictType.CityCore:
                    return "office";
                case CityDistrictType.Commercial:
                    return lot.CommercialKind == CommercialLotKind.GasStation ||
                           lot.CommercialKind == CommercialLotKind.GasStationSite
                        ? "servo"
                        : "store";
                case CityDistrictType.Industrial:
                    return "warehouse";
                case CityDistrictType.Hospital:
                    return "hospital";
                case CityDistrictType.Military:
                    return "depot";
                case CityDistrictType.Park:
                    return "park";
                default:
                    return "house";
            }
        }

        private static int DefaultFloors(CityGroundLot lot, int index, int seed,
            CitySiteType siteType, Vector2 cityCenter)
        {
            var city = siteType is CitySiteType.City or CitySiteType.Metropolis;
            if (city && IsCbd(lot, cityCenter) &&
                lot.DistrictType is not (CityDistrictType.Industrial or CityDistrictType.Park))
                return CbdMinFloors + (int)(Hash01(seed, index, 17) * CbdFloorSpread);

            if (lot.DistrictType == CityDistrictType.CityCore)
                return city
                    ? CbdMinFloors + (int)(Hash01(seed, index, 19) * CbdFloorSpread)
                    : 4 + (int)(Hash01(seed, index, 19) * 3);

            switch (lot.DistrictType)
            {
                case CityDistrictType.Commercial:
                    return 1 + (int)(Hash01(seed, index, 23) * 3);
                case CityDistrictType.Industrial:
                    return 1 + (int)(Hash01(seed, index, 29) * 2);
                case CityDistrictType.Hospital:
                    return 3 + (int)(Hash01(seed, index, 31) * 4);
                case CityDistrictType.Military:
                    return 1 + (int)(Hash01(seed, index, 37) * 2);
                default:
                    return 1 + (int)(Hash01(seed, index, 41) * 3);
            }
        }

        private static bool IsCbd(CityGroundLot lot, Vector2 cityCenter)
        {
            if (lot.Bounds == null || lot.Bounds.Length != 4)
                return false;
            var x = (lot.Bounds[0] + lot.Bounds[2]) * 0.5f - cityCenter.x;
            var z = (lot.Bounds[1] + lot.Bounds[3]) * 0.5f - cityCenter.y;
            return x * x + z * z <= CbdRadiusMeters * CbdRadiusMeters;
        }

        /// <summary>
        ///     A footprint is floodplain when its lowest natural ground is within the low bank of
        ///     the nearest river/lake surface, sampling the same cell centres the review uses.
        /// </summary>
        internal static bool IsFloodplain(float[][] polygon, HydrologyPlan water, LandformField natural,
            LandformField field)
        {
            if (water?.WaterClass == null || water.SurfaceWorldY == null ||
                natural == null || field == null || polygon == null || polygon.Length < 3 ||
                natural.WorldHeights.Length != field.WorldHeights.Length ||
                water.WaterClass.Length != water.Width * water.Height ||
                water.SurfaceWorldY.Length != water.WaterClass.Length)
                return false;

            var minX = polygon[0][0];
            var maxX = polygon[0][0];
            var minZ = polygon[0][1];
            var maxZ = polygon[0][1];
            for (var i = 1; i < polygon.Length; i++)
            {
                minX = Mathf.Min(minX, polygon[i][0]);
                maxX = Mathf.Max(maxX, polygon[i][0]);
                minZ = Mathf.Min(minZ, polygon[i][1]);
                maxZ = Mathf.Max(maxZ, polygon[i][1]);
            }

            var ground = float.PositiveInfinity;
            var x0 = Mathf.Clamp(Mathf.FloorToInt((minX - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
                if (Inside(polygon, field.CellCenterXZ(x, z)))
                    ground = Mathf.Min(ground, natural.WorldHeights[z * field.Width + x]);

            // Nearest river/lake water to the footprint, the same box distance the review uses.
            var cell = water.CellSizeMeters;
            var reachSquared = FloodplainReachMeters * FloodplainReachMeters;
            var best = float.PositiveInfinity;
            var surface = float.NegativeInfinity;
            var wx0 = Mathf.Clamp(Mathf.FloorToInt((minX - FloodplainReachMeters - water.OriginXZ.x) / cell),
                0, water.Width - 1);
            var wx1 = Mathf.Clamp(Mathf.CeilToInt((maxX + FloodplainReachMeters - water.OriginXZ.x) / cell),
                0, water.Width - 1);
            var wz0 = Mathf.Clamp(Mathf.FloorToInt((minZ - FloodplainReachMeters - water.OriginXZ.y) / cell),
                0, water.Height - 1);
            var wz1 = Mathf.Clamp(Mathf.CeilToInt((maxZ + FloodplainReachMeters - water.OriginXZ.y) / cell),
                0, water.Height - 1);
            for (var wz = wz0; wz <= wz1; wz++)
            for (var wx = wx0; wx <= wx1; wx++)
            {
                var index = wz * water.Width + wx;
                var waterClass = water.WaterClass[index];
                if (waterClass != WorldWaterClass.River && waterClass != WorldWaterClass.Lake)
                    continue;
                var cx = water.OriginXZ.x + (wx + 0.5f) * cell;
                var cz = water.OriginXZ.y + (wz + 0.5f) * cell;
                var dx = Mathf.Max(0f, Mathf.Max(minX - cx, cx - maxX));
                var dz = Mathf.Max(0f, Mathf.Max(minZ - cz, cz - maxZ));
                var distance = dx * dx + dz * dz;
                if (distance > reachSquared || distance >= best)
                    continue;
                best = distance;
                surface = water.SurfaceWorldY[index];
            }

            return best <= reachSquared &&
                   ground <= surface + FloodplainMarginMeters &&
                   ground >= surface - FloodplainBankDepthMeters;
        }

        private static void StampPad(LandformField field, float[][] building, float pad)
        {
            var minX = building[0][0];
            var maxX = building[0][0];
            var minZ = building[0][1];
            var maxZ = building[0][1];
            for (var i = 1; i < building.Length; i++)
            {
                minX = Mathf.Min(minX, building[i][0]);
                maxX = Mathf.Max(maxX, building[i][0]);
                minZ = Mathf.Min(minZ, building[i][1]);
                maxZ = Mathf.Max(maxZ, building[i][1]);
            }

            var x0 = Mathf.Clamp(Mathf.FloorToInt((minX - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
                if (Inside(building, field.CellCenterXZ(x, z)))
                    field.WorldHeights[z * field.Width + x] = pad;
        }

        // The same ray cast the review viewer uses, so it sees every raised cell as level.
        private static bool Inside(float[][] polygon, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                double xi = polygon[i][0], zi = polygon[i][1];
                double xj = polygon[j][0], zj = polygon[j][1];
                if ((zi > point.y) != (zj > point.y) &&
                    point.x < (xj - xi) * (point.y - zi) / (zj - zi) + xi)
                    inside = !inside;
            }

            return inside;
        }

        /// <summary>Gives any service missing after the footprint prune a surviving flat building.</summary>
        public static void EnsureServices(IReadOnlyList<CityGroundLot> lots, int seed, CitySiteType siteType)
        {
            var required = RequiredServices(siteType);
            var used = new bool[lots.Count];
            for (var s = 0; s < required.Length; s++)
            {
                if (ContainsUse(lots, required[s]))
                    continue;
                var pick = FindPlainOrSharedLot(lots, used, required[s], out var stack);
                if (pick < 0)
                    continue;
                used[pick] = true;
                SetService(lots[pick], required[s], seed, pick, 43 + s, stack);
            }
        }

        private static void AssignServices(IReadOnlyList<CityGroundLot> lots, int seed, CitySiteType siteType)
        {
            var required = RequiredServices(siteType);
            var used = new bool[lots.Count];
            for (var s = 0; s < required.Length; s++)
            {
                var pick = FindServiceLot(lots, used, required[s], true);
                if (pick < 0)
                    continue;

                used[pick] = true;
                SetService(lots[pick], required[s], seed, pick, 43 + s, false);
            }

            // A hamlet with fewer buildings shares a counter (pub + post office, servo + store).
            for (var s = 0; s < required.Length; s++)
            {
                if (ContainsUse(lots, required[s]))
                    continue;
                var pick = FindServiceLot(lots, used, required[s], false);
                if (pick < 0)
                    continue;
                SetService(lots[pick], required[s], seed, pick, 43 + s, true);
            }
        }

        private static bool ContainsUse(IReadOnlyList<CityGroundLot> lots, string service)
        {
            for (var i = 0; i < lots.Count; i++)
            {
                var use = lots[i].Use;
                if (string.IsNullOrEmpty(use))
                    continue;
                foreach (var part in use.Split(','))
                    if (part.Trim() == service)
                        return true;
            }

            return false;
        }

        private static void SetService(CityGroundLot lot, string service, int seed, int index, int salt,
            bool stack)
        {
            if (stack)
            {
                if (lot.Use != service)
                    lot.Use = string.IsNullOrEmpty(lot.Use) ? service : lot.Use + ", " + service;
                return;
            }

            lot.Use = service;
            lot.Floors = 1 + (int)(Hash01(seed, index, salt) * 2);
            lot.HeightMeters = HeightOf(lot.Floors);
        }

        private static int FindServiceLot(IReadOnlyList<CityGroundLot> lots, bool[] used, string service,
            bool requireUnused, bool plainOnly = false)
        {
            var best = -1;
            var bestScore = int.MinValue;
            for (var i = 0; i < lots.Count; i++)
            {
                if (requireUnused && used != null && used[i])
                    continue;
                if (!HasBuilding(lots[i]) || (plainOnly && !IsMixBase(lots[i].Use)))
                    continue;

                var score = ServiceScore(lots[i], service);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = i;
            }

            return best;
        }

        /// <summary>
        ///     A real service row for a settlement whose blocks were all trimmed away: one built
        ///     lot per required use, on the nearest dry ground, kept off the floodplain flag.
        /// </summary>
        public static CityGroundLot[] BuildServiceRow(CitySiteType siteType, int seed, Vector2 center, LandformField field,
            LandformField natural = null, float seaLevel = 0f, Vector2 along = default, bool[] blocked = null,
            IReadOnlyList<RoadPolyline> roads = null, IReadOnlyList<CityGroundLot> placed = null,
            IReadOnlyList<CityGroundLot> own = null)
        {
            var services = RowServices(siteType, own);
            var lots = new List<CityGroundLot>(services.Length);
            var ground = natural ?? field;
            var axis = along.sqrMagnitude > 1e-6f ? along.normalized : Vector2.right;
            var across = new Vector2(-axis.y, axis.x);
            var columns = Mathf.Max(1, services.Length);
            var rows = 1;
            var width = (columns - 1) * ServiceRowSpacingMeters;
            var depth = (rows - 1) * ServiceRowSpacingMeters;
            if (roads != null && FindServiceRowFrontage(ground, roads, placed, center, seaLevel, width, out var front) &&
            NearOwnLots(front.Centre, own))
                (center, axis, across) = (front.Centre, front.Axis, front.Across);
            else
                center = NearOwnOr(ServiceSite(ground, center, seaLevel, axis, services.Length, blocked, roads), own, center);
            for (var i = 0; i < services.Length; i++)
            {
                var offset = i % columns * ServiceRowSpacingMeters - width * 0.5f;
                var rowOffset = i / columns * ServiceRowSpacingMeters - depth * 0.5f;
                var point = center + axis * offset + across * rowOffset;
                var outline = Corners(point, axis, across, 8f, 12f);
                if (OverlapsPlaced(OutlineBounds(outline), placed))
                    continue;
                var building = Corners(point, axis, across, 5f, 7f);
                var pad = MaxHeight(ground, building);
                if (field != null)
                    StampPad(field, building, pad);
                var floors = 1 + (int)(Hash01(seed, i, 43 + i) * 2);
                lots.Add(new CityGroundLot
                {
                    Bounds = OutlineBounds(outline),
                    Outline = outline,
                    Building = building,
                    Pad = pad,
                    Street = new[] { outline[0], outline[1] },
                    DistrictType = CityDistrictType.Commercial,
                    Use = services[i],
                    Floors = floors,
                    HeightMeters = HeightOf(floors)
                });
            }

            return lots.ToArray();
        }

        /// <summary>The four corners of an axis-aligned lot turned to the row's own axis.</summary>
        private static float[][] Corners(Vector2 center, Vector2 axis, Vector2 across, float halfAlong, float halfAcross)
        {
            var a = axis * halfAlong;
            var b = across * halfAcross;
            return new[]
            {
                new[] { center.x - a.x - b.x, center.y - a.y - b.y },
                new[] { center.x + a.x - b.x, center.y + a.y - b.y },
                new[] { center.x + a.x + b.x, center.y + a.y + b.y },
                new[] { center.x - a.x + b.x, center.y - a.y + b.y }
            };
        }

        private static float MaxHeight(LandformField field, float[][] building)
        {
            if (field == null || building == null || building.Length < 3)
                return 0f;
            var minX = building[0][0];
            var maxX = building[0][0];
            var minZ = building[0][1];
            var maxZ = building[0][1];
            for (var i = 1; i < building.Length; i++)
            {
                minX = Mathf.Min(minX, building[i][0]);
                maxX = Mathf.Max(maxX, building[i][0]);
                minZ = Mathf.Min(minZ, building[i][1]);
                maxZ = Mathf.Max(maxZ, building[i][1]);
            }

            var x0 = Mathf.Clamp(Mathf.FloorToInt((minX - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - field.OriginXZ.x) / field.CellSize), x0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((minZ - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - field.OriginXZ.y) / field.CellSize), z0, field.Height - 1);
            var highest = float.NegativeInfinity;
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
                if (Inside(building, field.CellCenterXZ(x, z)))
                    highest = Mathf.Max(highest, field.WorldHeights[z * field.Width + x]);
            return highest > float.NegativeInfinity
                ? highest
                : field.WorldHeights[z0 * field.Width + x0];
        }

        private static int ServiceScore(CityGroundLot lot, string service)
        {
            var score = lot.DistrictType switch
            {
                CityDistrictType.Commercial => 40,
                CityDistrictType.CityCore => 30,
                CityDistrictType.Mixed => 20,
                CityDistrictType.Residential => 10,
                CityDistrictType.Industrial => 0,
                CityDistrictType.Hospital => 0,
                CityDistrictType.Military => -10,
                _ => -100
            };

            if (service == "servo" && (lot.CommercialKind == CommercialLotKind.GasStation ||
                                       lot.CommercialKind == CommercialLotKind.GasStationSite))
                score += 100;
            if (lot.Floors >= CbdMinFloors)
                score -= 100;
            if (service is "school" or "church")
                score += Mathf.Min(20, (int)(AreaOf(lot) / 500f));
            return score + RoadBonus(lot, service);
        }

        private static float AreaOf(CityGroundLot lot)
        {
            if (lot.Bounds == null || lot.Bounds.Length != 4)
                return 0f;
            return Mathf.Max(0f, lot.Bounds[2] - lot.Bounds[0]) *
                   Mathf.Max(0f, lot.Bounds[3] - lot.Bounds[1]);
        }

        private static float HeightOf(int floors) => floors <= 0 ? 0f : floors * FloorHeightMeters + 0.6f;

        private static float Hash01(int seed, int index, int salt)
        {
            unchecked
            {
                var hash = (uint)(seed * 73856093 ^ index * 19349663 ^ salt * 83492791);
                hash ^= hash >> 16;
                hash *= 0x7feb352d;
                hash ^= hash >> 15;
                return (hash & 0xFFFFFF) / 16777215f;
            }
        }
    }
}
