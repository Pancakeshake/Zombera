// Routes commercial volumes by their planned room type, including rooms labelled Back Room.
#if UNITY_EDITOR
using UnityEngine;
using Zombera.Data;
using Zombera.Interiors;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool TryPlaceCommercialRoom(GenerationContext context, RoomPropPlacementTool.Session session,
            RoomScan.RoomCandidate room, string key, out RoomPropPlacementTool.PlacementResult result)
        {
            result = default;
            var type = FindCommercialRoomType(context, room.Volume);
            if (type == null)
                return false;

            var seed = HouseRegenerationPolicy.SeedFor(key) ^ context.RandomSeed;
            var store = DedicatedStore(context.ActiveTemplate);
            if (store == null && context.BuildingCategory == CityDistrictType.Commercial)
                AddDedicatedRetailOpenings(context, room);
            if (store != null)
            {
                AddDedicatedRetailOpenings(context, room);
                var use = store switch
                {
                    "hospital" or "clinic" => RoomPropPlacer.HealthcareRoomUse(type, room.RoomName),
                    "police" or "fire" => RoomPropPlacer.StationRoomUse(store, type, room.RoomName),
                    "school" or "library" => RoomPropPlacer.EducationRoomUse(store, type, room.RoomName),
                    "hotel" or "motel" => RoomPropPlacer.HospitalityRoomUse(store, type, room.RoomName),
                    "gym" or "church" => RoomPropPlacer.ActivityRoomUse(store, type, room.RoomName),
                    "office-tower" or "mall" => RoomPropPlacer.OfficeMallRoomUse(store, type, room.RoomName),
                    "prison" or "gun-store" => RoomPropPlacer.FacilityRoomUse(store, type, room.RoomName),
                    "warehouse" or "factory" when room.Volume.floorIndex == 0 => IndustrialRoomUse(store, room.RoomName, type),
                    "shed" => type is "Utility" or "Workshop" ? "IndustrialWorkshop" : type,
                    _ => DedicatedRoomUse(store, type, room.RoomName),
                };
                if (store != "school" || use != "Gym")
                    use = RoomPropPlacer.CoverageRoomUse(use);
                if (RoomPropPlacer.IsDedicatedRetailRoom(use))
                {
                    result = RoomPropPlacementTool.PlaceCommercialFurniture(session, room, use, seed, false,
                        store, IndustrialFixtureAreas(context, room, use));
                    return true;
                }
                type = use;
                if (type is "Entry" or "Hallway" or "Concourse" or "Yard" or "LiftShaft" or "Stairwell" or "VehicleBay" ||
                    (store == "school" && type == "Gym"))
                {
                    result.Ok = true;
                    return true;
                }
            }
            if (RoomPropPlacer.IsCommercialFurnitureRoom(type))
            {
                var clothingShop = string.Equals(context.ActiveTemplate?.DisplayName, "Commercial Clothing Store",
                    System.StringComparison.OrdinalIgnoreCase);
                result = RoomPropPlacementTool.PlaceCommercialFurniture(session, room, type, seed, clothingShop);
                return true;
            }

            if (!(RoomPropPlacementTool.UsesFurnitureAccess(type) || type == "Bathroom") ||
                !TryGetPalette(type, out var palette))
                return false;

            result = RoomPropPlacementTool.PlaceFurniture(session, room, palette, seed, furnishingType: type,
                publicRestroom: type == "Bathroom" && !room.RoomName.StartsWith("Showers", System.StringComparison.Ordinal) &&
                    store != null && room.RoomName != "Ensuite");
            return true;
        }

        private static string FindCommercialRoomType(GenerationContext context, RoomVolume volume)
        {
            var plans = context.Plan?.FloorRoomPlans;
            if (volume == null || plans == null || volume.floorIndex < 0 || volume.floorIndex >= plans.Count)
                return null;

            var plan = plans[volume.floorIndex];
            var centre = (volume.boundsMin + volume.boundsMax) * .5f;
            var origin = GetFloorOriginOffset(context, volume.floorIndex);
            var index = RoomIndexAtCell(plan.RoomAt, plan.FloorPlanWidth, plan.FloorPlanDepth, centre - origin);
            return index >= 0 && index < plan.Rooms.Count
                ? CommercialTypeName(context, plan.Rooms[index].RoomType)
                : null;
        }

        private static string CommercialTypeName(GenerationContext context, RoomType type)
        {
            var store = DedicatedStore(context.ActiveTemplate);
            if (store is "warehouse" or "factory" or "hospital" or "clinic" or "police" or "fire" or "school" or "library"
                or "hotel" or "motel" or "gym" or "church" or "office-tower" or "mall" or "prison" or "gun-store" or "shed")
                return type.ToString();
            if (context.BuildingCategory != CityDistrictType.Commercial)
                return null;
            if (store == "restaurant" && type is RoomType.Storage or RoomType.LivingRoom)
                return type.ToString();
            if (store is "bank" or "post-office" &&
                type is RoomType.Waiting or RoomType.Briefing or RoomType.Records or RoomType.Vault
                    or RoomType.LockerRoom or RoomType.Storage or RoomType.ProductionHall)
                return type.ToString();
            if (store != null &&
                type is RoomType.Pharmacy or RoomType.ColdRoom or RoomType.ExamRoom or RoomType.Reception
                    or RoomType.Entry or RoomType.Hallway or RoomType.Utility or RoomType.Bathroom
                    or RoomType.Yard or RoomType.Workshop)
                return type.ToString();
            if (type is RoomType.SalesFloor or RoomType.Stockroom or RoomType.CommercialKitchen or RoomType.ChangeRoom
                or RoomType.Office or RoomType.StaffRoom or RoomType.Dining or RoomType.Utility or RoomType.Bathroom)
                return RoomFloorSkinConfig.RoomTypeNameFromIndex((int)type);
            return null;
        }

        private static string DedicatedStore(ResidentialHouseTemplate template)
        {
            if (template?.LotType == CityDistrictType.Hospital)
                return UsesClinicProgram(template) ? "clinic" : "hospital";
            if (UsesPoliceProgram(template)) return "police";
            if (UsesFireStationProgram(template)) return "fire";
            if (UsesSchoolProgram(template)) return "school";
            if (UsesLibraryProgram(template)) return "library";
            if (UsesHotelProgram(template)) return "hotel";
            if (UsesMotelProgram(template)) return "motel";
            if (UsesGymProgram(template)) return "gym";
            if (UsesChurchProgram(template)) return "church";
            if (UsesOfficeProgram(template) || UsesTowerProgram(template)) return "office-tower";
            if (UsesMallProgram(template)) return "mall";
            if (UsesPrisonProgram(template)) return "prison";
            if (UsesGunStoreProgram(template)) return "gun-store";
            if (UsesGasStationProgram(template)) return "gas";
            if (UsesHardwareStoreProgram(template)) return "hardware";
            if (UsesSupermarketProgram(template)) return "supermarket";
            if (UsesRestaurantProgram(template)) return "restaurant";
            if (UsesBankProgram(template)) return "bank";
            if (UsesPostOfficeProgram(template)) return "post-office";
            if (UsesWarehouseProgram(template)) return "warehouse";
            if (UsesFactoryProgram(template)) return "factory";
            if (template?.LotType == CityDistrictType.Industrial && template.DisplayName == "Shed")
                return "shed";
            if (template != null && template.LotType == CityDistrictType.Commercial &&
                template.DisplayName == "Commercial Kitchen") return "cafe";
            return UsesPharmacyProgram(template) ? "pharmacy" : null;
        }

        private static string DedicatedRoomUse(string store, string type, string name) =>
            (store, name) switch
            {
                ("gas", "Coffee / food") => "CoffeeCounter",
                ("hardware", "Paint") => "Paint",
                ("hardware", "Garden centre") => "GardenCentre",
                ("hardware", "Paint mixing") => "PaintMixing",
                ("hardware", "Order pickup") or ("hardware", "Order pickup / dispatch") => "OrderPickup",
                ("restaurant", "Main dining") or ("restaurant", "Private dining") => "DiningGroups",
                ("restaurant", "Bar") => "DiningBar",
                ("restaurant", "Host / waiting") => "HostWaiting",
                ("restaurant", "Staff / lockers") => "StaffLockers",
                ("restaurant", "Kitchen") => "RestaurantKitchen",
                ("restaurant", "Cold prep") => "ColdPrep",
                ("restaurant", "Dish return") => "DishReturn",
                ("restaurant", "Wash-up") => "WashUp",
                ("restaurant", "Cold store") or ("restaurant", "Freezer") => "ColdRoom",
                ("restaurant", "Service station") => "ServiceStation",
                ("cafe", "Dining Area") => "CafeDining",
                ("cafe", "Kitchen") => "CafeKitchen",
                ("bank", "Banking hall") => "BankingHall",
                ("bank", "Teller counters") => "TellerLine",
                ("bank", "Business banking") or ("bank", "Meeting room") => "ConferenceRoom",
                ("bank", "Records") => "RecordsRoom",
                ("bank", "Vault") => "VaultStorage",
                ("post-office", "Customer lobby") => "PostalLobby",
                ("post-office", "Service counters") => "PostalLine",
                ("post-office", "Parcel collection") => "ParcelCollection",
                ("post-office", "PO box lobby") => "PoBoxLobby",
                ("post-office", "Lockers") => "PostalLockers",
                ("post-office", "Parcel hold") => "ParcelHold",
                ("post-office", "Packaging / supplies") => "Packaging",
                ("post-office", "Receiving") => "MailReceiving",
                ("post-office", "Sorting hall") => "MailSorting",
                ("post-office", "Route preparation") => "RoutePrep",
                ("post-office", "Dispatch staging") => "MailDispatch",
                (_, "Receiving") when type == "Stockroom" => "Receiving",
                _ => type,
            };
    }
}
#endif
