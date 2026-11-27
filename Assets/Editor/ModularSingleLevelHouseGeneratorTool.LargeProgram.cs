#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The brief's large-program predicate: Hospital, the gas-station shop, the pharmacy, the police station and the office tower.</summary>
        internal static bool UsesLargeProgram(ResidentialHouseTemplate template) =>
            template != null && (template.LotType == CityDistrictType.Hospital || UsesTowerProgram(template) ||
                                 UsesGasStationProgram(template) || // gas-station dispatch
                                 UsesFactoryProgram(template) || // factory dispatch
                                 UsesPharmacyProgram(template) || // pharmacy dispatch
                                 UsesBankProgram(template) || // bank dispatch
                                 UsesRestaurantProgram(template) || // restaurant dispatch
                                 UsesPoliceProgram(template) || // police-station dispatch
                                 UsesPostOfficeProgram(template) || // post-office dispatch
                                 UsesSupermarketProgram(template) || // supermarket dispatch
                                 UsesWarehouseProgram(template) || // warehouse dispatch
                                 UsesPrisonProgram(template) || // prison-campus dispatch
                                 UsesMallProgram(template) || // shopping-mall dispatch
                                 UsesGunStoreProgram(template) || // gun-store dispatch
                                 UsesFireStationProgram(template) || // fire-station dispatch
                                 UsesHardwareStoreProgram(template) || // hardware-store dispatch
                                 UsesHotelProgram(template) || UsesMotelProgram(template) ||
                                 UsesOfficeProgram(template) || // office-building dispatch
                                 UsesSchoolProgram(template) || // high-school dispatch
                                 UsesLibraryProgram(template) || // library dispatch
                                 UsesChurchProgram(template) || // church dispatch
                                 UsesGymProgram(template)); // gym dispatch

        /// <summary>Per-type dispatcher for the large-program footprint holes.</summary>
        private static List<RectInt> LargeFootprintCutouts(GenerationPlan plan, ResidentialHouseTemplate template,
            int level)
        {
            if (UsesBankProgram(template))
                return level == 0
                    ? new List<RectInt> { new(0, 0, 7, 1), new(11, 0, 5, 1) } // bank dispatch
                    : new List<RectInt>();
            if (UsesPoliceProgram(template))
                return PoliceFootprintCutouts(plan, template, level); // police-station dispatch
            if (UsesWarehouseProgram(template))
                return WarehouseFootprintCutouts(plan, template, level); // warehouse dispatch
            if (UsesPrisonProgram(template))
                return PrisonFootprintCutouts(plan, template, level); // prison-campus dispatch
            if (UsesHotelProgram(template))
                return HotelFootprintCutouts(plan, template, level); // hotel dispatch
            if (UsesSchoolProgram(template))
                return SchoolFootprintCutouts(plan, template, level); // high-school dispatch

            var rects = new List<RectInt>();
            if (UsesFactoryProgram(template)) rects.AddRange(FactoryFootprintCutouts(level)); // factory dispatch
            if (template?.LotType == CityDistrictType.Hospital) rects.AddRange(HospitalFootprintCutouts(plan, template, level)); // hospital-layout dispatch
            if (UsesRestaurantProgram(template))
                rects.AddRange(RestaurantCutouts(level)); // restaurant dispatch
            if (UsesGunStoreProgram(template) && level == 0)
                rects.Add(new RectInt(0, 7, 1, 1)); // gun-store dispatch
            if (UsesFireStationProgram(template)) rects.AddRange(FireStationFootprintCutouts(level)); // fire-station dispatch
            if (UsesHardwareStoreProgram(template))
                rects.AddRange(HardwareStoreCutouts()); // hardware-store dispatch
            if (UsesLibraryProgram(template))
                return level == 0
                    ? new List<RectInt> { new(13, 2, 1, 3), new(13, 5, 2, 5), new(13, 10, 2, 1), new(14, 0, 1, 5) } // library dispatch
                    : rects;
            if (UsesChurchProgram(template))
                return ChurchFootprintCutouts(plan, template, level); // church dispatch
            var overrides = plan.FootprintCutoutOverride;
            if (overrides == null)
                return rects;

            // Lot-type dispatch lines land here as each type gains authored cut-outs.
            foreach (var (cutLevel, rect) in overrides)
                if (cutLevel == level)
                    rects.Add(rect);
            return rects;
        }

        /// <summary>Per-type dispatcher for the reachability seeds. Default is the one front-door room.</summary>
        private static List<int> LargeProgramReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            if (UsesFactoryProgram(context?.ActiveTemplate)) // factory dispatch
                return FactoryReachSeeds(rooms, roomAt, level);
            if (UsesBankProgram(context?.ActiveTemplate))
                return BankReachSeeds(rooms, level); // bank dispatch
            if (UsesPoliceProgram(context?.ActiveTemplate))
                return PoliceReachSeeds(context, rooms, roomAt, level, width, depth); // police-station dispatch
            if (UsesWarehouseProgram(context?.ActiveTemplate))
                return WarehouseReachSeeds(context, rooms, roomAt, level, width, depth); // warehouse dispatch
            if (UsesHotelProgram(context?.ActiveTemplate))
                return HotelReachSeeds(context, rooms, roomAt, level, width, depth); // hotel dispatch
            if (UsesMotelProgram(context?.ActiveTemplate))
                return MotelReachSeeds(roomAt, level);

            // Per-type seed lines land here as each type gains its own reach seeds.
            if (UsesPharmacyProgram(context?.ActiveTemplate))
                return PharmacyReachSeeds(context, rooms, roomAt, level, width, depth); // pharmacy dispatch
            if (UsesPostOfficeProgram(context?.ActiveTemplate))
                return PostOfficeReachSeeds(rooms, level); // post-office dispatch
            if (UsesSupermarketProgram(context?.ActiveTemplate))
                return SupermarketReachSeeds(rooms, level); // supermarket dispatch
            if (UsesGymProgram(context?.ActiveTemplate))
                return GymReachSeeds(context, rooms, roomAt, level, width, depth); // gym dispatch
            if (UsesPrisonProgram(context?.ActiveTemplate))
                return PrisonReachSeeds(context, rooms, roomAt, level, width, depth); // prison-campus dispatch
            if (UsesMallProgram(context?.ActiveTemplate))
                return MallReachSeeds(level, roomAt); // shopping-mall dispatch
            if (UsesGunStoreProgram(context?.ActiveTemplate))
                return GunStoreReachSeeds(context, rooms, roomAt, level, width, depth); // gun-store dispatch
            if (UsesFireStationProgram(context?.ActiveTemplate))
                return FireStationReachSeeds(rooms, roomAt, level); // fire-station dispatch
            if (UsesHardwareStoreProgram(context?.ActiveTemplate))
                return HardwareStoreReachSeeds(rooms, roomAt, width, depth); // hardware-store dispatch
            if (UsesOfficeProgram(context?.ActiveTemplate))
                return OfficeReachSeeds(context, rooms, roomAt, level, width, depth); // office-building dispatch
            if (UsesSchoolProgram(context?.ActiveTemplate))
                return SchoolReachSeeds(context, rooms, roomAt, level, width, depth); // high-school dispatch
            if (UsesLibraryProgram(context?.ActiveTemplate))
                return LibraryReachSeeds(rooms, level); // library dispatch
            if (UsesChurchProgram(context?.ActiveTemplate))
                return ChurchReachSeeds(context, rooms, roomAt, level, width, depth); // church dispatch
            var start = FrontDoorRoomIndex(context?.Plan, roomAt, width, depth);
            return start < 0 ? new List<int>() : new List<int> { start };
        }

        /// <summary>Union of the single-start floods, so each zone can be entered from its own door.</summary>
        private static HashSet<int> FloodRooms(
            List<RoomRegion> rooms,
            int[,] roomAt,
            HashSet<((int x, int z) a, (int x, int z) b)> blocked,
            int width,
            int depth,
            IReadOnlyList<int> starts)
        {
            var reached = new HashSet<int>();
            if (starts == null) return reached;
            foreach (var start in starts)
                reached.UnionWith(FloodRooms(rooms, roomAt, blocked, width, depth, start));
            return reached;
        }

        /// <summary>Lab-only hook: a one-pair cut door on a chosen level, null in production.</summary>
        private static Func<GenerationPlan, int, List<(Vector2Int owned, Vector2Int cut)>> LabCutoutDoorsOverride;

        /// <summary>Per-type dispatcher for the doors on cut-out edges. Default is no door.</summary>
        private static List<(Vector2Int owned, Vector2Int cut)> LargeCutoutDoors(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var overridden = LabCutoutDoorsOverride?.Invoke(plan, level);
            if (overridden != null)
                return overridden;
            if (UsesFactoryProgram(template)) // factory dispatch
                return FactoryCutoutDoors(level);
            if (UsesRestaurantProgram(template))
                return RestaurantCutoutDoors(level); // restaurant dispatch
            // large-program dispatch
            if (template?.LotType == CityDistrictType.Hospital) return HospitalCutoutDoors(plan, template, level); // hospital-layout dispatch
            if (UsesPrisonProgram(template))
                return PrisonCutoutDoors(plan, template, level); // prison-campus dispatch
            if (UsesGunStoreProgram(template)) // gun-store dispatch
                return new List<(Vector2Int owned, Vector2Int cut)> { (new Vector2Int(1, 7), new Vector2Int(0, 7)) };
            if (UsesFireStationProgram(template)) // fire-station dispatch
                return FireStationCutoutDoors(level);
            if (UsesHardwareStoreProgram(template))
                return HardwareStoreCutoutDoors(); // hardware-store dispatch
            if (UsesHotelProgram(template))
                return HotelCutoutDoors(plan, template, level); // hotel dispatch
            if (UsesSchoolProgram(template)) return SchoolCutoutDoors(plan, template, level); // high-school dispatch
            if (UsesLibraryProgram(template))
                return LibraryCutoutDoors(level); // library dispatch
            if (UsesChurchProgram(template))
                return ChurchCutoutDoors(plan, template, level); // church dispatch
            return new List<(Vector2Int owned, Vector2Int cut)>();
        }

        /// <summary>Per-type cut-seam window rule; null keeps the default random draw.</summary>
        private static bool? LargeCutSeamWindow(GenerationContext context, int level, Vector2Int owned, Vector2Int cut)
        {
            if (UsesBankProgram(context.ActiveTemplate))
                return IsBankWindowEdge(owned, cut); // bank dispatch
            if (UsesChurchProgram(context.ActiveTemplate))
                return ChurchCutSeamWindow(owned, cut); // church dispatch
            return null;
        }

        /// <summary>Per-type dispatcher for the large-program interior doors. Default does nothing.</summary>
        private static void ApplyLargeProgramDoors(GenerationContext context, int level, List<RoomRegion> rooms,
            int[,] roomAt, List<PlannedInteriorWallSegment> planned, HashSet<(int ix, int iz)> doorCells)
        {
            if (UsesFactoryProgram(context?.ActiveTemplate)) ApplyFactoryDoors(context, level, rooms, roomAt, planned, doorCells); // factory dispatch
            if (UsesPoliceProgram(context?.ActiveTemplate)) ApplyPoliceDoors(context, level, rooms, roomAt, planned, doorCells); // police-station dispatch
            if (UsesWarehouseProgram(context?.ActiveTemplate)) ApplyWarehouseDoors(context, level, rooms, roomAt, planned, doorCells); // warehouse dispatch
            if (UsesClinicProgram(context?.ActiveTemplate))
                ApplyClinicDoors(roomAt, planned, doorCells);
            else if (context.ActiveTemplate?.LotType == CityDistrictType.Hospital)
                ApplyHospitalDoors(context, level, rooms, roomAt, planned, doorCells);
            if (UsesPrisonProgram(context?.ActiveTemplate))
                ApplyPrisonDoors(context, level, rooms, roomAt, planned, doorCells); // prison-campus dispatch
            if (UsesFireStationProgram(context?.ActiveTemplate))
                ApplyFireStationDoors(context, level, rooms, roomAt, planned, doorCells); // fire-station dispatch
            if (UsesHotelProgram(context?.ActiveTemplate))
                ApplyHotelDoors(context, level, rooms, roomAt, planned, doorCells); // hotel dispatch
            if (UsesMotelProgram(context?.ActiveTemplate))
                ApplyMotelDoors(planned, doorCells);
            if (UsesOfficeProgram(context?.ActiveTemplate))
                ApplyOfficeDoors(context, level, rooms, roomAt, planned, doorCells); // office-building dispatch
            if (UsesSchoolProgram(context?.ActiveTemplate)) ApplySchoolDoors(context, level, rooms, roomAt, planned, doorCells); // high-school dispatch
        }

        /// <summary>Lab-only hook: a level's vehicle-door edges, null in production.</summary>
        private static Func<GenerationPlan, int, List<(Vector2Int owned, Vector2Int outside)>> LabVehicleDoorsOverride;

        /// <summary>Per-type dispatcher for vehicle-door edges. Default is none: every door stays as picked.</summary>
        private static List<(Vector2Int owned, Vector2Int outside)> LargeVehicleDoorEdges(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var overridden = LabVehicleDoorsOverride?.Invoke(plan, level);
            if (overridden != null)
                return overridden;
            if (UsesWarehouseProgram(template))
                return WarehouseVehicleDoorEdges(plan, template, level); // warehouse dispatch
            if (UsesFactoryProgram(template)) // factory dispatch
                return FactoryVehicleDoorEdges(level);
            if (UsesPostOfficeProgram(template))
                return PostOfficeVehicleDoorEdges(plan, level); // post-office dispatch
            if (UsesSupermarketProgram(template))
                return SupermarketVehicleDoorEdges(plan, level); // supermarket dispatch
            if (UsesMallProgram(template))
                return MallVehicleDoorEdges(plan, level); // shopping-mall dispatch
            if (UsesFireStationProgram(template)) return FireStationVehicleDoorEdges(level); // fire-station dispatch
            if (UsesHardwareStoreProgram(template))
                return HardwareStoreVehicleDoorEdges(level); // hardware-store dispatch
            if (UsesOfficeProgram(template))
                return OfficeVehicleDoorEdges(plan, template, level); // office-building dispatch
            // <chat> dispatch
            return new List<(Vector2Int owned, Vector2Int outside)>();
        }

        /// <summary>Per-type dispatcher for the large-program floor layout.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceLargeProgramRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            if (UsesFactoryProgram(context.ActiveTemplate)) // factory dispatch
                return PlaceFactoryRooms(context, level, width, depth, blockedDoorwayCells);
            if (UsesBankProgram(context.ActiveTemplate))
                return PlaceBankRooms(context, level, width, depth, blockedDoorwayCells); // bank dispatch
            if (UsesGasStationProgram(context.ActiveTemplate))
                return PlaceGasStationRooms(context, level, width, depth, blockedDoorwayCells); // gas-station dispatch
            if (UsesPharmacyProgram(context.ActiveTemplate))
                return PlacePharmacyRooms(context, level, width, depth, blockedDoorwayCells); // pharmacy dispatch
            if (UsesRestaurantProgram(context.ActiveTemplate))
                return PlaceRestaurantRooms(context, level, width, depth, blockedDoorwayCells); // restaurant dispatch
            if (UsesTowerProgram(context.ActiveTemplate)) // tower dispatch
                return PlaceTowerProgramRooms(context, level, width, depth, blockedDoorwayCells);
            if (UsesWarehouseProgram(context.ActiveTemplate)) // warehouse dispatch
                return PlaceWarehouseRooms(context, level, width, depth, blockedDoorwayCells);
            if (UsesPostOfficeProgram(context.ActiveTemplate))
                return PlacePostOfficeRooms(context, level, width, depth, blockedDoorwayCells); // post-office dispatch
            if (UsesSupermarketProgram(context.ActiveTemplate))
                return PlaceSupermarketRooms(context, level, width, depth, blockedDoorwayCells); // supermarket dispatch
            if (UsesGymProgram(context.ActiveTemplate))
                return PlaceGymRooms(context, level, width, depth, blockedDoorwayCells); // gym dispatch
            if (UsesPrisonProgram(context.ActiveTemplate)) // prison-campus dispatch
                return PlacePrisonRooms(context, level, width, depth, blockedDoorwayCells);
            if (UsesMallProgram(context.ActiveTemplate))
                return PlaceMallRooms(context, level, width, depth, blockedDoorwayCells); // shopping-mall dispatch
            if (UsesGunStoreProgram(context.ActiveTemplate))
                return PlaceGunStoreRooms(context, level, width, depth, blockedDoorwayCells); // gun-store dispatch
            if (UsesFireStationProgram(context.ActiveTemplate))
                return PlaceFireStationRooms(context, level, width, depth, blockedDoorwayCells); // fire-station dispatch
            if (UsesHardwareStoreProgram(context.ActiveTemplate))
                return PlaceHardwareStoreRooms(context, level, width, depth, blockedDoorwayCells); // hardware-store dispatch
            if (UsesClinicProgram(context.ActiveTemplate))
                return PlaceClinicRooms(level, width, depth);
            if (UsesMotelProgram(context.ActiveTemplate))
                return PlaceMotelRooms(level, width, depth);
            var result = UsesPoliceProgram(context.ActiveTemplate)
                ? PlacePoliceRooms(context, level, width, depth, blockedDoorwayCells) // police-station dispatch
                : UsesHotelProgram(context.ActiveTemplate) ? PlaceHotelRooms(context, level, width, depth, blockedDoorwayCells) // hotel dispatch
                : UsesOfficeProgram(context.ActiveTemplate) ? PlaceOfficeRooms(context, level, width, depth, blockedDoorwayCells) // office-building dispatch
                : UsesSchoolProgram(context.ActiveTemplate)
                    ? PlaceSchoolRooms(context, level, width, depth, blockedDoorwayCells) // high-school dispatch
                : UsesLibraryProgram(context.ActiveTemplate)
                    ? PlaceLibraryRooms(context, level, width, depth, blockedDoorwayCells) // library dispatch
                : UsesChurchProgram(context.ActiveTemplate)
                    ? PlaceChurchRooms(context, level, width, depth, blockedDoorwayCells) // church dispatch
                    : PlaceHospitalProgramRooms(context, level, width, depth, blockedDoorwayCells); // hospital-layout dispatch
            ClipLargeRoomsToCutouts(context.Plan, level, result.rooms, result.roomAt); // cutout
            return result;
        }

        /// <summary>Per-type dispatcher for the large-program exterior doors.</summary>
        private static HashSet<int> PickLargeProgramDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth, ResidentialHouseTemplate template)
        {
            if (UsesClinicProgram(template))
                return PickClinicDoorIndices(plan, settings);
            if (UsesMotelProgram(template))
                return PickMotelDoorIndices(plan, settings);
            if (UsesFactoryProgram(template)) // factory dispatch
                return PickFactoryDoorIndices(plan, settings, groundWidth, groundDepth);
            if (UsesBankProgram(template))
                return PickBankDoorIndices(plan, settings, groundWidth, groundDepth); // bank dispatch
            if (UsesGasStationProgram(template))
                return PickGasStationDoorIndices(plan, settings, groundWidth, groundDepth); // gas-station dispatch
            if (UsesPharmacyProgram(template))
                return PickPharmacyDoorIndices(plan, settings, groundWidth, groundDepth); // pharmacy dispatch
            if (UsesRestaurantProgram(template))
                return PickRestaurantDoorIndices(plan, settings, groundWidth, groundDepth); // restaurant dispatch
            if (UsesTowerProgram(template)) // tower dispatch
                return PickTowerDoorIndices(plan, settings, groundWidth, groundDepth);
            if (UsesWarehouseProgram(template)) // warehouse dispatch
            {
                var warehouseDoors = PickWarehouseDoorIndices(plan, settings, groundWidth, groundDepth);
                RemoveCutFacingDoors(plan, settings, 0, groundWidth, groundDepth, warehouseDoors); // cutout
                return warehouseDoors;
            }

            if (UsesPostOfficeProgram(template))
                return PickPostOfficeDoorIndices(plan, settings, groundWidth, groundDepth); // post-office dispatch
            if (UsesSupermarketProgram(template))
                return PickSupermarketDoorIndices(plan, settings, groundWidth, groundDepth); // supermarket dispatch
            if (UsesGymProgram(template))
                return PickGymDoorIndices(plan, settings, groundWidth, groundDepth); // gym dispatch
            if (UsesPrisonProgram(template)) // prison-campus dispatch
                return PickPrisonDoorIndices(plan, settings, groundWidth, groundDepth);
            if (UsesMallProgram(template))
                return PickMallDoorIndices(plan, settings, groundWidth, groundDepth); // shopping-mall dispatch
            if (UsesGunStoreProgram(template))
                return PickGunStoreDoorIndices(plan, settings, groundWidth, groundDepth); // gun-store dispatch
            if (UsesFireStationProgram(template))
                return PickFireStationDoorIndices(plan, settings, groundWidth, groundDepth); // fire-station dispatch
            if (UsesHardwareStoreProgram(template))
                return PickHardwareStoreDoorIndices(plan, settings, groundWidth, groundDepth); // hardware-store dispatch
            var doors = UsesPoliceProgram(ResolveActiveTemplate(settings))
                ? PickPoliceDoorIndices(plan, settings, groundWidth, groundDepth) // police-station dispatch
                : UsesHotelProgram(template) ? PickHotelDoorIndices(plan, settings, groundWidth, groundDepth) // hotel dispatch
                : UsesOfficeProgram(template) ? PickOfficeDoorIndices(plan, settings, groundWidth, groundDepth) // office-building dispatch
                : UsesSchoolProgram(ResolveActiveTemplate(settings))
                    ? PickSchoolDoorIndices(plan, settings, groundWidth, groundDepth) // high-school dispatch
                : UsesLibraryProgram(template)
                    ? PickLibraryDoorIndices(plan, settings, groundWidth, groundDepth) // library dispatch
                : UsesChurchProgram(template)
                    ? PickChurchDoorIndices(plan, settings, groundWidth, groundDepth) // church dispatch
                    : PickHospitalDoorIndices(plan, settings, groundWidth, groundDepth); // hospital-layout dispatch
            RemoveCutFacingDoors(plan, settings, 0, groundWidth, groundDepth, doors); // cutout
            return doors;
        }
    }
}
#endif
