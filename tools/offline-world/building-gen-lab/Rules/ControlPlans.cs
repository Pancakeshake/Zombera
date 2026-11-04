using System;
using System.Collections.Generic;
using Zombera.Editor;

namespace Zombera.BuildingGenLab
{
    /// <summary>
    ///     Hand-built, generator-free plans the controls judge. Nothing here calls the generator; the
    ///     controls exist to prove each rule can both pass and fail on a plan whose shape is known by hand.
    /// </summary>
    public static class ControlPlans
    {
        public const string Living = "LivingRoom";
        public const string Hall = "Hallway";
        public const string Kitchen = "Kitchen";
        public const string Stairwell = "Stairwell";

        /// <summary>4x3, one floor, three rooms, doorway pieces, one front door, full perimeter.</summary>
        public static PlanView Healthy()
        {
            var plan = NewPlan("control/healthy");
            var level = NewLevel(0, 4, 3);
            AddRoom(level, 0, Living, 0, 0, 2, 3);
            AddRoom(level, 1, Hall, 2, 0, 3, 3);
            AddRoom(level, 2, Kitchen, 3, 0, 4, 3);
            FillGrid(level);
            AddConfig(plan, Living);
            AddConfig(plan, Hall);
            AddConfig(plan, Kitchen);

            for (var iz = 0; iz < 3; iz++)
            {
                AddWall(level, 4.5f, iz * 3f, false, 0, 1, iz == 1);
                AddWall(level, 7.5f, iz * 3f, false, 1, 2, iz == 1);
            }

            AddRing(level, new[] { 1 }, new[] { 3 });
            plan.GroundDoorIndices.Add(1);
            plan.Levels.Add(level);
            return plan;
        }

        /// <summary>Healthy plus one arch tile on a room seam, with both rooms allowing open plan.</summary>
        public static PlanView HealthyArch()
        {
            var plan = Healthy();
            var level = plan.Levels[0];
            level.InteriorWalls.RemoveAll(w => w.X == 4.5f && w.Z == 3f);
            level.Arches.Add(new ArchView
            {
                X = 4.5f,
                Z = 3f,
                RotY = 90f,
                AlongX = false,
                Tiles = 1,
                RoomA = 0,
                RoomB = 1,
                Ordinal = 0
            });
            level.GenArchCovered.Add((1, 1, 2, 1));
            return plan;
        }

        /// <summary>Healthy plus the commercial snap flag. Door stays on the front row (segment 1).</summary>
        public static PlanView Commercial()
        {
            var plan = Healthy();
            plan.IsCommercialSnap = true;
            return plan;
        }

        /// <summary>
        ///     Two floors, four rooms; the stair cell (1,1) is a one-cell Stairwell on both levels.
        ///     Stair faces +Z, so the lower entrance is (1,2) and the upper landing opens to (1,0).
        /// </summary>
        public static PlanView HealthyStair()
        {
            var plan = NewPlan("control/healthy-stair");
            plan.FloorCount = 2;
            plan.EffectiveStairCount = 1;
            plan.NeedsStairs = true;

            for (var levelIndex = 0; levelIndex < 2; levelIndex++)
            {
                var level = NewLevel(levelIndex, 4, 3);
                AddRoom(level, 0, Living, 0, 0, 2, 3);
                AddRoom(level, 1, Hall, 2, 0, 3, 3);
                AddRoom(level, 2, Stairwell, 1, 1, 2, 2);
                AddRoom(level, 3, Kitchen, 3, 0, 4, 3);
                FillGridWithStair(level);
                AddWall(level, 4.5f, 0f, false, 0, 1, true);
                AddWall(level, 4.5f, 3f, false, 2, 1, false);
                AddWall(level, 4.5f, 6f, false, 0, 1, false);
                AddWall(level, 7.5f, 0f, false, 1, 3, false);
                AddWall(level, 7.5f, 3f, false, 1, 3, true);
                AddWall(level, 7.5f, 6f, false, 1, 3, false);
                AddWall(level, 1.5f, 3f, false, 0, 2, false);

                // Lower level: the stair entrance at (1,2) is open (X=3,Z=4.5). Upper level: the
                // landing at (1,0) is open (X=3,Z=1.5). The other side of the shaft is solid.
                if (levelIndex == 0)
                    AddWall(level, 3f, 1.5f, true, 0, 2, false);
                else
                    AddWall(level, 3f, 4.5f, true, 0, 2, false);

                AddRing(level, levelIndex == 0 ? new[] { 1 } : Array.Empty<int>(), new[] { 3 });
                plan.Levels.Add(level);
            }

            foreach (var type in new[] { Living, Hall, Stairwell, Kitchen })
                AddConfig(plan, type);
            plan.Stairs.Add(new StairView { LowerLevel = 0, Ix = 1, Iz = 1, RotationY = 0f });
            plan.SkipUpperLanding.Add((1, 1, 1));
            plan.GroundDoorIndices.Add(1);
            return plan;
        }

        public static PlanView NewPlan(string label) => new()
        {
            Label = label,
            Seed = 1,
            Width = 4,
            Depth = 3,
            FloorCount = 1,
            Computed = true,
            RoomsRequested = true,
            LegacyRoomPath = false,
            GroundDoorCountRequested = 1,
            PrimaryDoorSegmentIndex = 1,
            MinExteriorDoors = -1,
            MaxExteriorDoors = -1
        };

        public static LevelView NewLevel(int level, int width, int depth) => new()
        {
            Level = level,
            Width = width,
            Depth = depth,
            RoomAt = new int[width, depth],
            PerimeterWallY = 0f
        };

        public static void AddRoom(LevelView level, int index, string type, int ix0, int iz0, int ix1, int iz1)
        {
            level.Rooms.Add(new RoomView
            {
                Index = index,
                Name = type,
                Type = type,
                Ix0 = ix0,
                Iz0 = iz0,
                Ix1 = ix1,
                Iz1 = iz1
            });
        }

        public static void AddConfig(PlanView plan, string type, int minTiles = 0, int minSide = 0,
            bool blockFrontDoor = false, bool allowOpenPlan = true)
        {
            plan.RoomConfigs[type] = new RoomConfigView
            {
                AllowOpenPlan = allowOpenPlan,
                BlockFrontDoor = blockFrontDoor,
                HostsFrontDoor = true,
                MinTiles = minTiles,
                MinTileSide = minSide,
                MinExternalWallCells = 0,
                FloorPercentageMin = 0,
                FloorPercentageMax = 100
            };
        }

        public static void FillGrid(LevelView level)
        {
            foreach (var room in level.Rooms)
                for (var ix = room.Ix0; ix < room.Ix1; ix++)
                for (var iz = room.Iz0; iz < room.Iz1; iz++)
                    level.RoomAt[ix, iz] = room.Index;
        }

        private static void FillGridWithStair(LevelView level)
        {
            for (var ix = 0; ix < level.Width; ix++)
            for (var iz = 0; iz < level.Depth; iz++)
                level.RoomAt[ix, iz] = -1;
            level.RoomAt[0, 0] = 0;
            level.RoomAt[0, 1] = 0;
            level.RoomAt[0, 2] = 0;
            level.RoomAt[1, 0] = 0;
            level.RoomAt[1, 2] = 0;
            level.RoomAt[1, 1] = 2;
            level.RoomAt[2, 0] = 1;
            level.RoomAt[2, 1] = 1;
            level.RoomAt[2, 2] = 1;
            level.RoomAt[3, 0] = 3;
            level.RoomAt[3, 1] = 3;
            level.RoomAt[3, 2] = 3;
        }

        public static InteriorWallView AddWall(LevelView level, float x, float z, bool alongX, int roomA,
            int roomB, bool doorway)
        {
            var wall = new InteriorWallView
            {
                X = x,
                Z = z,
                RotY = alongX ? 0f : 90f,
                AlongX = alongX,
                RoomA = roomA,
                RoomB = roomB,
                SegmentIndex = level.InteriorWalls.Count,
                IsDoorway = doorway
            };

            if (PlanGeometry.TryResolve(wall, out var ax, out var az, out var bx, out var bz))
            {
                wall.GenResolved = true;
                wall.GenAx = ax;
                wall.GenAz = az;
                wall.GenBx = bx;
                wall.GenBz = bz;
            }

            level.InteriorWalls.Add(wall);
            return wall;
        }

        public static void AddRing(LevelView level, IReadOnlyCollection<int> doors,
            IReadOnlyCollection<int> windows)
        {
            var count = 2 * level.Width + 2 * level.Depth;
            for (var i = 0; i < count; i++)
            {
                var (x, z) = PlanGeometry.SegmentPosition(i, level.Width, level.Depth,
                    ModularSingleLevelHouseGeneratorTool.LabWallInset);
                var door = Contains(doors, i);
                level.Perimeter.Add(new PerimeterView
                {
                    SegmentIndex = i,
                    X = x,
                    Z = z,
                    RotY = PlanGeometry.SegmentYaw(i, level.Width, level.Depth),
                    IsDoor = door,
                    IsWindow = !door && Contains(windows, i)
                });
            }
        }

        public static void AddDoorAt(PlanView plan, LevelView level, int segment)
        {
            foreach (var candidate in level.Perimeter)
                candidate.IsDoor = candidate.SegmentIndex == segment;
            plan.GroundDoorIndices.Clear();
            plan.GroundDoorIndices.Add(segment);
            plan.PrimaryDoorSegmentIndex = segment;
            plan.GroundDoorCountRequested = 1;
        }

        public static InteriorWallView CopyWall(InteriorWallView source) => new()
        {
            X = source.X,
            Z = source.Z,
            RotY = source.RotY,
            AlongX = source.AlongX,
            RoomA = source.RoomA,
            RoomB = source.RoomB,
            SegmentIndex = source.SegmentIndex,
            IsDoorway = source.IsDoorway,
            GenResolved = source.GenResolved,
            GenAx = source.GenAx,
            GenAz = source.GenAz,
            GenBx = source.GenBx,
            GenBz = source.GenBz
        };

        public static InteriorWallView FindWall(LevelView level, float x, float z, bool alongX)
        {
            foreach (var wall in level.InteriorWalls)
                if (Math.Abs(wall.X - x) < 0.001f && Math.Abs(wall.Z - z) < 0.001f && wall.AlongX == alongX)
                    return wall;
            return null;
        }

        private static bool Contains(IReadOnlyCollection<int> values, int value)
        {
            foreach (var item in values)
                if (item == value)
                    return true;
            return false;
        }
    }
}
