#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        // Pharmacy-owned roles: the live prop pass names these, and the footprint fields are the
        // pharmacy layout's own, not the forecourt shop's.
        private static readonly RetailPrefab PharmacyWallShelf = new("PharmacyWallShelf",
            "Shelf3m_URP Variant",
            "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf3m_URP Variant.prefab",
            "fd31aa4274dea0c4cbc6f32378f1ac17", 0.97f, 0.17f, 0.97f);

        private static readonly RetailPrefab PharmacyGondola = new("PharmacyGondola", "Shelf3m_URP Variant",
            "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf3m_URP Variant.prefab",
            "fd31aa4274dea0c4cbc6f32378f1ac17", 0.5f, 1.7f, 0f);

        private static readonly RetailPrefab PharmacyCheckout = new("PharmacyCheckout", "SM_Desk",
            "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/SM_Desk.prefab",
            "b7052a38bd42d7b429593bf311e2225c", 0.75f, 0.2f, 0f);

        private static readonly RetailPrefab PharmacyChair = new("PharmacyChair", "Chair04",
            "Assets/02_Shared/Prefabs/Props Library/Chairs/Chair04.prefab",
            "f67dcd098116f564e9254a36dabc3092", 0.2f, 0.2f, 0f);

        private static readonly RetailPrefab PharmacyIsland = new("PharmacyIsland", "Shelf3m_URP Variant",
            "Assets/02_Shared/Prefabs/Props Library/Shelves/Shelf3m_URP Variant.prefab",
            "fd31aa4274dea0c4cbc6f32378f1ac17", 0.5f, 1.7f, 0f);

        private static readonly RetailPrefab PharmacyCounter = new("PharmacyCounter",
            "CabinetBase_E01_042x060x092_White",
            "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_E01_042x060x092_White.prefab",
            "fec02892bb3e93843861d4933d9e6abc", 0.14f, 0.2f, 0.14f);

        private static readonly RetailPrefab PharmacyServiceDesk = new("PharmacyServiceDesk", "SM_Desk",
            "Assets/03_ThirdParty/GameReady3D/Post_Apocalyptic_Asset_Pack/Prefabs/SM_Desk.prefab",
            "b7052a38bd42d7b429593bf311e2225c", 0.75f, 0.2f, 0f);

        /// <summary>
        ///     The table's fixture rects are in cell-index units (cell i spans [i, i+1)); the retail
        ///     builder multiplies by 3 and therefore puts cell i at its centre. P converts a table
        ///     coordinate to the builder's frame so the fixture lands physically in that cell.
        /// </summary>
        private static float P(float targetCell) => targetCell - 0.5f;

        private static RetailRoomRect Shift(RetailRoomRect room) =>
            new(room.Type, room.X0 - 0.5f, room.Z0 - 0.5f, room.X1 - 0.5f, room.Z1 - 0.5f);

        /// <summary>Storefront glass on the pharmacy's street face only: front row, SalesFloor cells.</summary>
        private static bool WantsPharmacyStorefrontWindow(GenerationPlan plan, int level, int segmentIndex,
            int levelWidth, int levelDepth)
        {
            if (level != 0 || segmentIndex < 0 || segmentIndex >= levelWidth)
                return false;

            foreach (var floor in plan.FloorRoomPlans)
            {
                if (floor.Level != 0 || floor.RoomAt == null)
                    continue;
                var room = floor.RoomAt[segmentIndex, 0];
                if (room < 0 || room >= floor.Rooms.Count)
                    return false;
                return floor.Rooms[room].RoomType == RoomType.SalesFloor;
            }

            return false;
        }

        private static RetailFixturePlan BuildPharmacyPlan(IReadOnlyList<RetailRoomRect> rooms)
        {
            if (!TryFindRetailRoom(rooms, RoomType.SalesFloor, out var sales) ||
                !TryFindRetailRoom(rooms, RoomType.Pharmacy, out var dispensary))
                return new RetailFixturePlan();

            var plan = new RetailFixturePlan();
            // The chairs are the only seating now; the second slot is unused by these placers.
            var builder = new RetailFixtureBuilder(PharmacyGondola, PharmacyChair, PharmacyChair);

            // Skincare and Baby care: the west wall of the sales floor, split at the checkout row.
            plan.Placements.AddRange(builder.PlaceWallCases(Shift(sales), RetailFixtureWall.West,
                P(4.02f), P(6f), PharmacyWallShelf));
            plan.Placements.AddRange(builder.PlaceWallCases(Shift(sales), RetailFixtureWall.West,
                P(0.4f), P(3.8f), PharmacyWallShelf));

            plan.Placements.AddRange(builder.PlaceGondolaRuns(
                Shift(new RetailRoomRect(RoomType.SalesFloor, 1.4f, 1.5f, 6.9f, 2.9f)), 4, 1.4f,
                RetailFixtureAxis.Z, new[] { P(1.9f), P(3.4f), P(4.9f), P(6.4f) }));

            plan.Placements.AddRange(builder.PlaceCheckouts(
                new RetailRoomRect(RoomType.SalesFloor, 0.8f, P(0.75f), 2.8f, P(1f)),
                1, RetailFixtureWall.South, P(0.8f), P(2.8f), PharmacyCheckout));
            plan.Placements.AddRange(builder.PlaceCheckouts(
                new RetailRoomRect(RoomType.SalesFloor, 3.6f, P(0.4f), 4.6f, P(0.9f)),
                1, RetailFixtureWall.South, P(3.6f), P(4.6f), PharmacyServiceDesk));

            plan.Placements.AddRange(builder.PlaceChairRows(
                Shift(new RetailRoomRect(RoomType.SalesFloor, 6.3f, 3f, 7.5f, 3.8f)),
                2, 3, PharmacyChair, 0f));

            plan.Placements.AddRange(builder.PlaceWallCounterRun(
                new RetailRoomRect(RoomType.Pharmacy, 2f, P(4.02f), 6f, P(4.4f)),
                RetailFixtureWall.South, new RetailSpan(P(2.02f), P(6f)), PharmacyCounter));

            var islandBuilder = new RetailFixtureBuilder(PharmacyIsland, PharmacyChair, PharmacyChair);
            plan.Placements.AddRange(islandBuilder.PlaceGondolaRuns(
                Shift(new RetailRoomRect(RoomType.Pharmacy, 3f, 4.6f, 5.8f, 5.5f)),
                1, 2.8f, RetailFixtureAxis.X, new[] { P(5.05f) }));

            plan.Placements.AddRange(builder.PlaceCheckouts(
                new RetailRoomRect(RoomType.Pharmacy, 6.3f, P(4.55f), 7.3f, P(5f)),
                1, RetailFixtureWall.South, P(6.3f), P(7.3f), PharmacyServiceDesk));

            var shelf = Shift(new RetailRoomRect(RoomType.Pharmacy, 2f, 4f, 8f, 6f));
            plan.Placements.AddRange(builder.PlaceWallCases(shelf, RetailFixtureWall.North, P(2.02f), P(3.05f),
                PharmacyWallShelf));
            plan.Placements.AddRange(builder.PlaceWallCases(shelf, RetailFixtureWall.North, P(4.1f), P(8f),
                PharmacyWallShelf));

            AddPharmacyZones(plan);
            return plan;
        }

        private static void AddPharmacyZones(RetailFixturePlan plan)
        {
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "PharmacyGondola",
                Kind = RetailFixtureZoneKind.RunSet,
                Count = 4,
                Centres = new[] { P(1.9f), P(3.4f), P(4.9f), P(6.4f) },
                Tolerance = 0.5f,
                Axis = RetailFixtureAxis.Z
            });
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "PharmacyCheckout",
                Kind = RetailFixtureZoneKind.Checkout,
                XMin = P(0.8f),
                XMax = P(2.8f),
                Anchor = P(0.75f),
                Tolerance = 0.1f
            });
            plan.Zones.Add(new RetailFixtureZone
            {
                Role = "PharmacyCounter",
                Kind = RetailFixtureZoneKind.WallCounter,
                Anchor = P(2f),
                Tolerance = 0.1f
            });
        }
    }

    /// <summary>The two kind-local placers the pharmacy needs; the shared builder stays gas-owned.</summary>
    internal sealed partial class RetailFixtureBuilder
    {
        /// <summary>One continuous run of a prefab along any wall, back to the wall.</summary>
        internal List<RetailFixturePlacement> PlaceWallCounterRun(RetailRoomRect room,
            RetailFixtureWall wall, RetailSpan span, RetailPrefab prefab)
        {
            const float gap = 0.02f;
            var stride = prefab.Pitch > 0f ? prefab.Pitch : Math.Max(0.01f, prefab.Width);
            var count = Math.Max(1, (int)Math.Ceiling((span.To - span.From) / stride));
            var result = new List<RetailFixturePlacement>(count);
            for (var i = 0; i < count; i++)
            {
                var a = span.From + i * stride;
                var b = Math.Min(span.To, a + stride);
                if (b - a <= 0.0001f)
                    break;
                switch (wall)
                {
                    case RetailFixtureWall.North:
                        result.Add(Add(prefab, room.Type, a, room.Z1 - gap - prefab.Depth, b,
                            room.Z1 - gap));
                        break;
                    case RetailFixtureWall.South:
                        result.Add(Add(prefab, room.Type, a, room.Z0 + gap, b,
                            room.Z0 + gap + prefab.Depth));
                        break;
                    case RetailFixtureWall.West:
                        result.Add(Add(prefab, room.Type, room.X0 + gap, a,
                            room.X0 + gap + prefab.Depth, b));
                        break;
                    default:
                        result.Add(Add(prefab, room.Type, room.X1 - gap - prefab.Depth, a,
                            room.X1 - gap, b));
                        break;
                }
            }

            return result;
        }

        /// <summary>Rows of chairs only, laid out along the axis perpendicular to the facing yaw.</summary>
        internal List<RetailFixturePlacement> PlaceChairRows(RetailRoomRect zone, int rows, int perRow,
            RetailPrefab chair, float facingYawDeg)
        {
            rows = Math.Max(1, rows);
            perRow = Math.Max(1, perRow);
            var quarter = (int)Math.Round(facingYawDeg / 90.0) % 4;
            if (quarter < 0) quarter += 4;
            var alongX = quarter % 2 == 0;
            var result = new List<RetailFixturePlacement>(rows * perRow);
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < perRow; c++)
            {
                var row = quarter == 2 ? rows - 1 - r : r;
                var column = quarter == 3 ? perRow - 1 - c : c;
                float cx, cz, w, d;
                if (alongX)
                {
                    cx = zone.X0 + zone.Width * (column + 0.5f) / perRow;
                    cz = zone.Z0 + zone.Depth * (row + 0.5f) / rows;
                    w = chair.Width;
                    d = chair.Depth;
                }
                else
                {
                    cx = zone.X0 + zone.Width * (row + 0.5f) / rows;
                    cz = zone.Z0 + zone.Depth * (column + 0.5f) / perRow;
                    w = chair.Depth;
                    d = chair.Width;
                }

                result.Add(Add(chair, zone.Type, cx - w * 0.5f, cz - d * 0.5f,
                    cx + w * 0.5f, cz + d * 0.5f));
            }

            return result;
        }
    }
}
#endif
