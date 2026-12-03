// Places the defining fixtures before decor, reserving their footprints and clearances.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private readonly Dictionary<string, string> _essentialRoomFixtures = new(StringComparer.Ordinal);
        private readonly HashSet<string> _furnishedLogicalRooms = new(StringComparer.Ordinal);
        internal IReadOnlyDictionary<string, string> EssentialRoomFixtures => _essentialRoomFixtures;

        private void PlaceEssentialFixtures(Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            _homeSeatedRooms.Clear();
            _fittedHomeSockets.Clear();
            HomeFitSamples?.Clear();
            ResidentRoutes?.Clear();
            _roomBeds.Clear();
            BedroomStorage.Clear();
            _bedroomRoutes.Clear();
            _essentialRoomFixtures.Clear();
            _furnishedLogicalRooms.Clear();
            foreach (var room in _activeRooms)
            {
                var logical = _logicalRoomIds.GetValueOrDefault(room.RoomId, room.RoomId);
                if (_furnishedLogicalRooms.Contains(logical)) continue;
                var key = PlaceRetailRoom(room, rot, origin, maxX, maxZ)
                        ?? PlaceCivicRoom(room, rot, origin, maxX, maxZ)
                        ?? PlaceRoomCore(room, rot, origin, maxX, maxZ);
                if (key == null) continue;
                _essentialRoomFixtures[room.RoomId] = key;
                _furnishedLogicalRooms.Add(logical);
            }
            FitBedroomStorage(rot, origin, maxX, maxZ);
        }

        private bool TryPlaceFixtureInRoom(string key, Vector3 size, int wall, float baseY, CutawayRoomInfo room,
            Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            if (TryEmitWallSnappedRealProp(key, rot, origin, baseY, size, room.CenterX, room.CenterZ,
                room.Width, room.Depth, maxX, maxZ, wall, out _, out _, out _)) return true;
            foreach (var angle in FixtureAngles)
            {
                float ex = (angle % 180f == 0f ? size.X : size.Z) * 0.5f + 0.16f;
                float ez = (angle % 180f == 0f ? size.Z : size.X) * 0.5f + 0.16f;
                if (ex * 2f > room.Width || ez * 2f > room.Depth) continue;
                if (TryCornerFixture(key, size, angle, baseY, room, rot, origin, maxX, maxZ, ex, ez)) return true;
            }
            return false;
        }

        private bool TryCornerFixture(string key, Vector3 size, float angle, float baseY, CutawayRoomInfo room,
            Basis rot, Vector3 origin, float maxX, float maxZ, float ex, float ez)
        {
            foreach (var fx in FixtureFractions)
            foreach (var fz in FixtureFractions)
            {
                float x = Mathf.Lerp(room.MinX + ex, room.MaxX - ex, fx);
                float z = Mathf.Lerp(room.MinZ + ez, room.MaxZ - ez, fz);
                if (TryEmitRealPropInRoom(key, rot, origin, x, baseY, z, angle, size, room.CenterX, room.CenterZ,
                    room.Width, room.Depth, maxX, maxZ)) return true;
            }
            return false;
        }

        private static readonly float[] FixtureAngles = { 0f, 90f, 180f, 270f };
        private static readonly float[] FixtureFractions = { 0f, 1f, 0.5f, 0.25f, 0.75f };
        internal (int Overlaps, int DoorClips) AuditActiveFurniture() => (CountOccupiedOverlaps(), AuditPlacedDoorClearanceViolations());

        private string PlaceRoomCore(CutawayRoomInfo room, Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            bool Place(string key, Vector3 size, int wall = 0, float baseY = 0f) =>
                TryPlaceFixtureInRoom(key, size, wall, baseY, room, rot, origin, maxX, maxZ);
            if (_activeBuildingIsResidential && _authoredKitId.Length > 0)
            {
                var home = PlaceDomesticRoom(room,rot,origin,maxX,maxZ);
                if (home != null) return home;
            }
            if (_activeBuildingIsResidential && room.Role == "Bedroom") return PlaceBedroom(room, Place);
            if (_activeBuildingIsResidential && room.Role == "LivingRoom") return PlaceLivingRoom(Place);
            if (room.Role == "Kitchen") return PlaceKitchen(Place);
            if (room.Role == "Dining")
            {
                if (!Place("dining_table", new(1.20f, 0.78f, 0.74f))) return null;
                var at = _placedPropLocalXZ[_placedFootprintCount - 1];
                foreach (float side in ChairSides)
                    TryEmitRealPropInRoom("dining_chair", rot, origin, at.X, 0f, at.Y + side * 0.76f,
                        side > 0 ? 180f : 0f, new(0.46f, 0.88f, 0.49f), room.CenterX, room.CenterZ, room.Width, room.Depth, maxX, maxZ);
                return "dining_table";
            }
            if (room.Role == "Sales" || (_authoredKitId == "pharmacy" && room.Role == "Pharmacy"))
                return PlaceTradeDisplay(room, Place, rot, origin, maxX, maxZ);

            if (room.Role == "Checkout" && Place("shop_counter", new(1.8f, 1.0f, 0.76f)))
            {
                var at = _placedPropLocalXZ[_placedFootprintCount - 1];
                TryEmitRealPropInRoom("cash_register", rot, origin, at.X, 0.94f, at.Y, 0f,
                    new(0.52f, 0.38f, 0.42f), room.CenterX, room.CenterZ, room.Width, room.Depth, maxX, maxZ);
                return "shop_counter";
            }
            if (room.Role == "Storage" && !_activeBuildingIsResidential && Place("storage_boxes", new(1.04f, 0.86f, 0.70f)))
            {
                Place("storage_boxes", new(0.82f, 0.68f, 0.56f), 2);
                return "storage_boxes";
            }
            if (room.Role == "Bathroom" && Place("toilet", new(0.44f, 0.78f, 0.66f)))
            {
                Place("washbasin", new(0.58f, 0.36f, 0.44f), 2, 0.45f);
                return "toilet";
            }
            return null;
        }
        private delegate bool PlaceFixture(string key, Vector3 size, int wall = 0, float baseY = 0f);
        private static readonly float[] ChairSides = { 1f, -1f };

        private static string PlaceLivingRoom(PlaceFixture place)
        {
            var seat = place("sofa_3seat", new(2.04f, 0.9f, 0.88f)) ? "sofa_3seat" :
                place("sofa_2seat", new(1.51f, 0.87f, 0.84f)) ? "sofa_2seat" :
                place("armchair", new(0.8f, 0.88f, 0.82f)) ? "armchair" : null;
            if (seat != null) place("coffee_table", new(0.95f, 0.45f, 0.52f), 2);
            return seat;
        }

        private static string PlaceKitchen(PlaceFixture place)
        {
            var workspace = place("kitchen_counter", new(1.6f, 0.91f, 0.65f)) ? "kitchen_counter" :
                place("kitchen_sink", new(0.82f, 0.92f, 0.58f)) ? "kitchen_sink" : null;
            var fridge = place("fridge", new(0.72f, 1.72f, 0.7f), 2);
            return workspace ?? (fridge ? "fridge" : null);
        }
    }
}
