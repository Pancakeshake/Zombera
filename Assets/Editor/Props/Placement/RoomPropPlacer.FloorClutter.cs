// Plans low, wall-side clutter while preserving doorway and furniture access.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal enum HouseTidiness { Tidy, LivedIn, Messy, ExtremelyMessy }
        internal const string LaundryRoom = "Laundry";
        internal const string PantryRoom = "Pantry";
        internal const string WasherPlaceholder = "Washer footprint";

        internal readonly struct FloorItem
        {
            public readonly RoomPropClutter.Prop Prop;
            public readonly Vector2 Centre;
            public readonly Rect Footprint;
            public readonly float Yaw;

            public FloorItem(RoomPropClutter.Prop prop, Vector2 centre, Rect footprint, float yaw)
            {
                Prop = prop;
                Centre = centre;
                Footprint = footprint;
                Yaw = yaw;
            }
        }

        private static readonly RoomPropClutter.Prop[] _entryItems =
        {
            new("Shoes", 0f, 0f, .23f, .29f, .12f),
            new("Umbrella bag", 0f, 0f, .16f, .20f, .12f),
            new("Canvas bag", 0f, 0f, .28f, .24f, .17f),
            new("Small parcel", 0f, 0f, .23f, .20f, .16f),
        };

        private static readonly RoomPropClutter.Prop[] _hallItems =
        {
            new("Slippers", 0f, 0f, .21f, .22f, .08f),
            new("Rolled newspaper", 0f, 0f, .22f, .09f, .08f),
            new("Small parcel", 0f, 0f, .23f, .20f, .16f),
            new("Folded umbrella", 0f, 0f, .28f, .09f, .07f),
        };

        private static readonly RoomPropClutter.Prop[] _roomItems =
        {
            new("Folded clothes", 0f, 0f, .23f, .18f, .09f),
            new("Paperback", 0f, 0f, .15f, .21f, .04f),
            new("Canvas bag", 0f, 0f, .24f, .22f, .14f),
            new("Loose papers", 0f, 0f, .21f, .28f, .02f),
        };

        private static readonly RoomPropClutter.Prop[] _garageItems =
        {
            new("Tool case", 0f, 0f, .35f, .23f, .12f),
            new("Cleaning jug", 0f, 0f, .18f, .15f, .26f),
            new("Coiled hose", 0f, 0f, .31f, .29f, .10f),
            new("Shop rags", 0f, 0f, .22f, .18f, .06f),
        };

        private static readonly RoomPropClutter.Prop[] _storageItems =
        {
            new("Small carton", 0f, 0f, .31f, .24f, .23f),
            new("Packing paper", 0f, 0f, .23f, .19f, .06f),
            new("Storage tote", 0f, 0f, .34f, .25f, .20f),
            new("Canvas bag", 0f, 0f, .24f, .22f, .14f),
        };

        private static readonly RoomPropClutter.Prop[] _laundryItems =
        {
            new("Laundry basket", 0f, 0f, .42f, .32f, .26f),
            new("Detergent jug", 0f, 0f, .17f, .12f, .26f),
            new("Dropped towel", 0f, 0f, .30f, .22f, .03f),
            new("Loose socks", 0f, 0f, .17f, .12f, .04f),
        };

        private static readonly RoomPropClutter.Prop[] _pantryItems =
        {
            new("Grocery bag", 0f, 0f, .27f, .18f, .25f),
            new("Produce crate", 0f, 0f, .34f, .24f, .17f),
            new("Cereal carton", 0f, 0f, .21f, .07f, .29f),
            new("Empty jar", 0f, 0f, .10f, .10f, .16f),
        };

        private static readonly RoomPropClutter.Prop[] _rubbish =
        {
            new("Crushed can", 0f, 0f, .09f, .13f, .04f),
            new("Takeaway carton", 0f, 0f, .18f, .15f, .06f),
            new("Crumpled wrapper", 0f, 0f, .13f, .10f, .03f),
            new("Empty bottle", 0f, 0f, .07f, .21f, .07f),
        };

        private static readonly RoomPropClutter.Prop[] _misplaced =
        {
            new("Single sneaker", 0f, 0f, .11f, .28f, .10f),
            new("Discarded magazine", 0f, 0f, .20f, .26f, .02f),
            new("Loose spatula", 0f, 0f, .08f, .27f, .03f),
            new("Dropped TV remote", 0f, 0f, .05f, .16f, .03f),
        };

        internal static HouseTidiness TidinessFor(int buildingSeed)
        {
            if (PickIndex(buildingSeed, 709, 10) == 9)
                return HouseTidiness.ExtremelyMessy;

            return PickIndex(buildingSeed, 709, 5) switch
            {
                0 => HouseTidiness.Tidy,
                4 => HouseTidiness.Messy,
                _ => HouseTidiness.LivedIn,
            };
        }

        internal static bool AddsResidentialFloorClutter(string roomType, HouseTidiness tidiness)
        {
            return UsesCheckedFloorFurniture(roomType) ||
                   (tidiness >= HouseTidiness.Messy && roomType == nameof(RoomType.Bedroom)) ||
                   (tidiness == HouseTidiness.ExtremelyMessy &&
                    roomType is nameof(RoomType.LivingRoom) or "Lounge");
        }

        internal static bool IsCirculationRoom(string roomType) =>
            string.Equals(roomType, nameof(RoomType.Entry), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(roomType, nameof(RoomType.Hallway), StringComparison.OrdinalIgnoreCase);

        internal static bool IsHouseStorage(string roomType) =>
            roomType is nameof(RoomType.Garage) or nameof(RoomType.Storage) or LaundryRoom or PantryRoom;

        internal static bool UsesCheckedFloorFurniture(string roomType) =>
            IsCirculationRoom(roomType) || IsHouseStorage(roomType);

        internal static float FloorDoorBand(float doorBand, HouseTidiness tidiness) =>
            tidiness >= HouseTidiness.Messy ? Mathf.Min(doorBand, .45f) : doorBand;

        internal static void PlanCirculationFurniture(
            RoomPlacementRequest request, RoomPropPalette palette, List<RoomPropModule> modules,
            List<RoomPropPlacement> placements, string roomType = null)
        {
            request.DoorFrontClearance = request.DoorBand;
            if (!IsHouseStorage(roomType))
            {
                TryPackAccessibleFloorFurniture(request, palette, modules, placements, roomType);
                return;
            }

            var seed = request.Seed;
            var candidate = new List<RoomPropPlacement>(4);
            placements.Clear();
            for (var attempt = 0; attempt < 5; attempt++)
            {
                request.Seed = attempt == 0 ? seed : PickIndex(seed, 813 + attempt, int.MaxValue);
                TryPackAccessibleFloorFurniture(request, palette, modules, candidate, roomType);
                if (candidate.Count <= placements.Count)
                    continue;

                placements.Clear();
                placements.AddRange(candidate);
                if (placements.Count >= palette.propBudget)
                    break;
            }
            request.Seed = seed;
        }

        private static void TryPackAccessibleFloorFurniture(
            RoomPlacementRequest request, RoomPropPalette palette, List<RoomPropModule> modules,
            List<RoomPropPlacement> placements, string roomType)
        {
            if (TryPack(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                    placements, out _) && KeepAccessibleFurniture(request, modules, placements, roomType))
                return;

            if (!TryPack(request, modules, palette.RequiredRoles, null, placements, out _) ||
                !KeepAccessibleFurniture(request, modules, placements, roomType))
                placements.Clear();
        }

        private static bool KeepAccessibleFurniture(
            RoomPlacementRequest request, List<RoomPropModule> modules, List<RoomPropPlacement> placements,
            string roomType)
        {
            if (roomType == nameof(RoomType.Garage))
            {
                var lane = GarageLane(request.Interior);
                placements.RemoveAll(item => lane.Overlaps(FootprintOf(item, FindModuleFor(modules, item))));
            }

            return HasWalkableAccess(request, modules, placements);
        }

        internal static Rect GarageLane(Rect interior)
        {
            // shortcut: infer the parking direction from the room's long axis until scans carry the bay width.
            const float LaneWidth = 2.50f;
            var centre = interior.center;
            return interior.height >= interior.width
                ? new Rect(centre.x - LaneWidth * .5f, interior.yMin, LaneWidth, interior.height)
                : new Rect(interior.xMin, centre.y - LaneWidth * .5f, interior.width, LaneWidth);
        }

        internal static List<FloorItem> PlanFloorClutter(
            RoomPlacementRequest request, string roomType, int roomSeed, HouseTidiness tidiness,
            IReadOnlyList<RoomPropModule> modules, IReadOnlyList<RoomPropPlacement> furniture)
        {
            var plan = new List<FloorItem>(4);
            var fullClutterBudget = UsesCheckedFloorFurniture(roomType);
            var extremelyMessy = tidiness == HouseTidiness.ExtremelyMessy;
            var options = FloorItemsFor(roomType);
            if (!AddsResidentialFloorClutter(roomType, tidiness) ||
                (request.WallSolid != null && request.FloorParts == null) ||
                request.Doorways.Count == 0 ||
                !HasWalkableAccess(request, modules, furniture))
                return plan;

            var count = FloorItemBudget(tidiness, fullClutterBudget);
            var walls = BuildWallRuns(request);
            var obstacles = new List<Rect>(count);
            var doorBand = FloorDoorBand(request.DoorBand, tidiness);
            var reserved = roomType == nameof(RoomType.Garage) ? GarageLane(request.Interior) : default;
            for (var item = 0; item < count; item++)
            {
                var loose = extremelyMessy && item % 3 != 0;
                var items = loose ? (item % 3 == 1 ? _rubbish : _misplaced) : options;
                var firstOption = PickIndex(roomSeed, 761, items.Length);
                AddFloorItem(request, modules, furniture, roomSeed, items[(firstOption + item) % items.Length],
                    walls, obstacles, plan, item, doorBand, reserved, loose);
            }
            return plan;
        }

        private static int FloorItemBudget(HouseTidiness tidiness, bool fullBudget) => tidiness switch
        {
            HouseTidiness.ExtremelyMessy => fullBudget ? 7 : 5,
            HouseTidiness.Messy => fullBudget ? 4 : 2,
            _ => (int)tidiness + 1,
        };

        private static RoomPropClutter.Prop[] FloorItemsFor(string roomType)
        {
            return roomType switch
            {
                nameof(RoomType.Entry) => _entryItems,
                nameof(RoomType.Hallway) => _hallItems,
                nameof(RoomType.Garage) => _garageItems,
                nameof(RoomType.Storage) => _storageItems,
                LaundryRoom => _laundryItems,
                PantryRoom => _pantryItems,
                _ => _roomItems,
            };
        }

        private static void AddFloorItem(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            IReadOnlyList<RoomPropPlacement> furniture, int seed, RoomPropClutter.Prop prop,
            List<WallRun> walls, List<Rect> obstacles, List<FloorItem> plan, int item, float doorBand, Rect reserved,
            bool loose)
        {
            for (var attempt = 0; attempt < 24; attempt++)
            {
                var wall = walls[PickIndex(seed, 891 + item * 24 + attempt, walls.Count)];
                var fraction = .09f + PickIndex(seed, 1021 + item * 24 + attempt, 83) * .01f;
                var candidate = loose
                    ? LooseFloorItem(request.Interior, prop, seed, item * 24 + attempt)
                    : AlongWall(wall, fraction, prop);
                if ((reserved.width > 0f && reserved.Overlaps(candidate.Footprint)) ||
                    !CanPlaceFloorItem(request, modules, furniture, obstacles, candidate.Footprint, doorBand))
                    continue;

                obstacles.Add(candidate.Footprint);
                if (HasAccessAroundClutter(request, modules, furniture, obstacles))
                {
                    plan.Add(candidate);
                    return;
                }
                obstacles.RemoveAt(obstacles.Count - 1);
            }
        }

        private static FloorItem LooseFloorItem(Rect interior, RoomPropClutter.Prop prop, int seed, int attempt)
        {
            var x = Mathf.Lerp(interior.xMin, interior.xMax, .10f + PickIndex(seed, 1433 + attempt, 81) * .01f);
            var z = Mathf.Lerp(interior.yMin, interior.yMax, .10f + PickIndex(seed, 1703 + attempt, 81) * .01f);
            var quarterTurn = PickIndex(seed, 1999 + attempt, 4);
            var width = quarterTurn % 2 == 0 ? prop.Width : prop.Depth;
            var depth = quarterTurn % 2 == 0 ? prop.Depth : prop.Width;
            return new FloorItem(prop, new Vector2(x, z),
                new Rect(x - width * .5f, z - depth * .5f, width, depth), quarterTurn * 90f);
        }

        private static FloorItem AlongWall(in WallRun wall, float fraction, RoomPropClutter.Prop prop)
        {
            var along = Mathf.Lerp(wall.RunStart, wall.RunEnd, fraction);
            var across = wall.WallCoord + (wall.RunsAlongX ? wall.InwardNormal.y : wall.InwardNormal.x)
                * (prop.Depth * .5f + .035f);
            var centre = wall.RunsAlongX ? new Vector2(along, across) : new Vector2(across, along);
            var size = wall.RunsAlongX ? new Vector2(prop.Width, prop.Depth) : new Vector2(prop.Depth, prop.Width);
            var minimum = centre - size * .5f;
            var footprint = new Rect(minimum.x, minimum.y, size.x, size.y);
            return new FloorItem(prop, centre, footprint, wall.Yaw);
        }

        private static bool CanPlaceFloorItem(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            IReadOnlyList<RoomPropPlacement> furniture, List<Rect> obstacles, Rect footprint, float doorBand)
        {
            if (!InsideRoom(footprint, request.Interior) || BlocksDoorway(footprint, request.Doorways, doorBand))
                return false;

            foreach (var placed in furniture)
            {
                var module = FindModuleFor(modules, placed);
                if (module.IsValid && FootprintOf(placed, module).Overlaps(footprint))
                    return false;
            }

            foreach (var obstacle in obstacles)
                if (obstacle.Overlaps(footprint))
                    return false;

            return true;
        }
    }
}
#endif
