using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zombera.BuildingGenLab;
using Zombera.World.City;

namespace Zombera.Editor
{
    /// <summary>
    /// Lab-side partial of the real tool. Everything here calls production methods; nothing
    /// re-implements a planner decision.
    /// </summary>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>The generator's own perimeter inset, surfaced to geometry truth without copying the value.</summary>
        public const float LabWallInset = WallInset;

        public static PlanView LabComputePlan(GeneratorSettings settings, string label)
        {
            if (!GeneratorSettingsValidator.TryNormalizeForGeneration(settings, out var normalized,
                    out var validationError))
                return Uncomputed(label, settings, validationError);

            using var scope = new UnityRandomStateScope();
            var context = CreateGenerationContext(normalized);

            // Planning only tests prefab slots for null; none of them is instantiated or inspected.
            FillPlaceholderPrefabs(context.Prefabs);
            HousePlanLedger.ClearNotes();

            var computed = TryComputeGenerationPlan(context, out var planningError);
            var view = ConvertPlan(context, normalized, label);
            view.Computed = computed;
            view.Error = computed ? null : planningError;
            view.Warnings.AddRange(Debug.Warnings);
            AddLedgerNotes(view);
            return view;
        }

        private static void AddLedgerNotes(PlanView view)
        {
            var field = typeof(HousePlanLedger).GetField("_notes",
                BindingFlags.Static | BindingFlags.NonPublic);
            if (field?.GetValue(null) is List<string> notes)
                view.LedgerNotes.AddRange(notes);
        }

        /// <summary>Room colour for a plan viewer, resolved by the real generator's own colour table.</summary>
        public static PlanColor LabRoomColor(string typeName)
        {
            // Every RoomType gets its real colour. The name map only covers the BSP NAME vocabulary
            // ("Lounge", "Dining", …) and maps everything else — Stairwell, SalesFloor, JailCell — to
            // LivingRoom, so parsing the enum name first is what makes the plan viewer honest.
            var type = Enum.TryParse<RoomType>(typeName, out var parsed)
                ? parsed
                : ResolveRoomTypeForName(typeName);
            var color = ResolveRoomTypeColor(type);
            return new PlanColor(color.r, color.g, color.b, color.a);
        }

        private static PlanView Uncomputed(string label, GeneratorSettings settings, string error)
        {
            var view = new PlanView
            {
                Label = label,
                Category = settings != null ? settings.BuildingCategoryOverride.ToString() : string.Empty,
                Seed = settings != null ? settings.RandomSeed : 0,
                Computed = false,
                Error = error
            };
            view.Warnings.AddRange(Debug.Warnings);
            return view;
        }

        private static void FillPlaceholderPrefabs(PrefabDependencies prefabs)
        {
            var fields = prefabs.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (var field in fields)
                if (field.FieldType == typeof(GameObject))
                    field.SetValue(prefabs, new GameObject());
        }

        private static PlanView ConvertPlan(GenerationContext context, GeneratorSettings settings, string label)
        {
            var plan = context.Plan;
            var view = new PlanView
            {
                Label = label,
                Category = context.BuildingCategory.ToString(),
                Template = context.ActiveTemplate?.DisplayName,
                Seed = settings.RandomSeed,
                Width = plan.Width,
                Depth = plan.Depth,
                FloorCount = plan.FloorCount,
                SkyscraperMode = plan.SkyscraperMode,
                GroundDoorCountRequested = settings.GroundDoorCount,
                PrimaryDoorSegmentIndex = plan.PrimaryDoorSegmentIndex,
                CornerStorefront = plan.CornerStorefront,
                CornerSideIsLeft = plan.CornerSideIsLeft,
                IsCommercialSnap = IsCommercialSnapType(context),
                RoomsRequested = RoomsWereRequested(context, settings),
                LegacyRoomPath = context.ActiveTemplate == null,
                EffectiveStairCount = plan.EffectiveStairCount,
                NeedsStairs = plan.NeedsStairs,
                MinExteriorDoors = context.ActiveTemplate?.MinExteriorDoors ?? -1,
                MaxExteriorDoors = context.ActiveTemplate?.MaxExteriorDoors ?? -1,
                RoofStyle = context.ActiveRoofType?.Style.ToString()
            };

            foreach (var index in plan.GroundDoorIndices)
                view.GroundDoorIndices.Add(index);
            view.GroundDoorIndices.Sort();

            FillLevels(view, plan);
            FillStairs(view, plan);
            FillSkipLanding(view, plan);
            FillRoomConfigs(view, settings.RoomSettings);
            FillRequiredRooms(view, context.ActiveTemplate);
            FillAdjacencyRules(view, settings.RoomSettings);
            return view;
        }

        /// <summary>
        ///     Whether this run asked for an interior plan at all. Legacy runs ask with a positive room
        ///     count; template runs ask through their RequiredRooms/OptionalRooms entries.
        /// </summary>
        private static bool RoomsWereRequested(GenerationContext context, GeneratorSettings settings)
        {
            if (context.ActiveTemplate == null)
                return settings != null && settings.MaxRoomsPerFloor > 0;

            var template = context.ActiveTemplate;
            return (template.RequiredRooms != null && template.RequiredRooms.Length > 0)
                   || (template.OptionalRooms != null && template.OptionalRooms.Length > 0);
        }

        /// <summary>
        ///     The rules the planner actually ran against: read AFTER planning, because
        ///     <c>MergeIntendedAdjacencyRules</c> adds the intended rules to the in-memory asset mid-run.
        /// </summary>
        private static void FillAdjacencyRules(PlanView view, RoomSettings roomSettings)
        {
            if (roomSettings?.AdjacencyRules == null)
                return;

            foreach (var rule in roomSettings.AdjacencyRules)
                view.AdjacencyRules.Add(rule.RoomA + "|" + rule.RoomB + "|" + rule.Adjacency);
        }

        private static void FillLevels(PlanView view, GenerationPlan plan)
        {
            for (var level = 0; level < plan.FloorCount; level++)
            {
                var floor = FindFloorPlan(plan, level);
                var wall = FindLevelWallPlan(plan, level);
                var levelView = new LevelView
                {
                    Level = level,
                    Width = LevelWidth(plan, floor, level),
                    Depth = LevelDepth(plan, floor, level),
                    OffsetX = plan.SkyscraperMode && level < plan.FloorOffsets.Length ? plan.FloorOffsets[level].x : 0f,
                    OffsetZ = plan.SkyscraperMode && level < plan.FloorOffsets.Length ? plan.FloorOffsets[level].z : 0f,
                    PerimeterWallY = wall?.WallY ?? 0f,
                    RoomAt = floor != null ? CloneGrid(floor.RoomAt) : null
                };

                if (floor != null)
                {
                    FillRooms(levelView, floor);
                    FillInteriorWalls(levelView, floor);
                    FillArches(levelView, floor);
                }

                if (wall != null)
                    FillPerimeter(levelView, wall);

                view.Levels.Add(levelView);
            }
        }

        private static int LevelWidth(GenerationPlan plan, FloorRoomPlan floor, int level)
        {
            if (floor != null)
                return floor.FloorPlanWidth;
            return plan.SkyscraperMode && level < plan.FloorWidths.Length ? plan.FloorWidths[level] : plan.Width;
        }

        private static int LevelDepth(GenerationPlan plan, FloorRoomPlan floor, int level)
        {
            if (floor != null)
                return floor.FloorPlanDepth;
            return plan.SkyscraperMode && level < plan.FloorDepths.Length ? plan.FloorDepths[level] : plan.Depth;
        }

        private static FloorRoomPlan FindFloorPlan(GenerationPlan plan, int level)
        {
            foreach (var floor in plan.FloorRoomPlans)
                if (floor.Level == level)
                    return floor;
            return null;
        }

        private static LevelWallPlan FindLevelWallPlan(GenerationPlan plan, int level)
        {
            foreach (var wall in plan.PerimeterWallPlans)
                if (wall.Level == level)
                    return wall;
            return null;
        }

        private static int[,] CloneGrid(int[,] source)
        {
            if (source == null)
                return null;

            var width = source.GetLength(0);
            var depth = source.GetLength(1);
            var copy = new int[width, depth];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static void FillRooms(LevelView levelView, FloorRoomPlan floor)
        {
            for (var i = 0; i < floor.Rooms.Count; i++)
            {
                var room = floor.Rooms[i];
                levelView.Rooms.Add(new RoomView
                {
                    Index = i,
                    Name = room.Name,
                    Type = room.RoomType.ToString(),
                    Ix0 = room.Ix0,
                    Iz0 = room.Iz0,
                    Ix1 = room.Ix1,
                    Iz1 = room.Iz1
                });
            }
        }

        private static void FillInteriorWalls(LevelView levelView, FloorRoomPlan floor)
        {
            foreach (var wall in floor.InteriorWalls)
                levelView.InteriorWalls.Add(ToInteriorWall(wall, levelView.Width, levelView.Depth));
            foreach (var wall in floor.ArchRemovedWalls)
                levelView.ArchRemovedWalls.Add(ToInteriorWall(wall, levelView.Width, levelView.Depth));
        }

        private static InteriorWallView ToInteriorWall(PlannedInteriorWallSegment wall, int width, int depth)
        {
            var view = new InteriorWallView
            {
                X = wall.Segment.Position.x,
                Z = wall.Segment.Position.z,
                RotY = wall.Segment.Rotation.eulerAngles.y,
                AlongX = AxisOf(wall.Segment.Rotation) == WallRunAxis.AlongX,
                RoomA = wall.RoomA,
                RoomB = wall.RoomB,
                SegmentIndex = wall.SegmentIndex,
                IsDoorway = wall.IsDoorway
            };

            // The REAL private lookup, at the level's own dimensions. This is the lookup the flood
            // repair depends on, so its result is recorded verbatim rather than re-derived here.
            if (TryWallCellPair(width, depth, wall, out var a, out var b))
            {
                view.GenResolved = true;
                view.GenAx = a.x;
                view.GenAz = a.z;
                view.GenBx = b.x;
                view.GenBz = b.z;
            }

            return view;
        }

        private static void FillArches(LevelView levelView, FloorRoomPlan floor)
        {
            foreach (var arch in floor.ArchSpans)
            {
                levelView.Arches.Add(new ArchView
                {
                    X = arch.Position.x,
                    Z = arch.Position.z,
                    RotY = arch.Rotation.eulerAngles.y,
                    AlongX = AxisOf(arch.Rotation) == WallRunAxis.AlongX,
                    TowardX = arch.Toward.x,
                    TowardZ = arch.Toward.z,
                    Tiles = arch.Tiles,
                    RoomA = arch.RoomA,
                    RoomB = arch.RoomB,
                    Ordinal = arch.Ordinal,
                    IsRegrouped = arch.IsRegrouped
                });
            }

            // The REAL private edge set the restore/drop passes use.
            foreach (var edge in CoveredCellEdges(floor.ArchSpans))
                levelView.GenArchCovered.Add((edge.a.x, edge.a.z, edge.b.x, edge.b.z));
        }

        private static void FillPerimeter(LevelView levelView, LevelWallPlan wall)
        {
            foreach (var segment in wall.Segments)
            {
                levelView.Perimeter.Add(new PerimeterView
                {
                    SegmentIndex = segment.SegmentIndex,
                    X = segment.Segment.Position.x,
                    Z = segment.Segment.Position.z,
                    RotY = segment.Segment.Rotation.eulerAngles.y,
                    IsDoor = segment.IsDoor,
                    IsWindow = segment.IsWindow
                });
            }
        }

        private static void FillStairs(PlanView view, GenerationPlan plan)
        {
            foreach (var stair in plan.StairTransitions)
            {
                view.Stairs.Add(new StairView
                {
                    LowerLevel = stair.LowerLevel,
                    Ix = stair.Ix,
                    Iz = stair.Iz,
                    RotationY = stair.RotationY
                });
            }
        }

        private static void FillSkipLanding(PlanView view, GenerationPlan plan)
        {
            foreach (var cell in plan.SkipUpperLandingFloors)
                view.SkipUpperLanding.Add((cell.Level, cell.Ix, cell.Iz));
            view.SkipUpperLanding.Sort((a, b) =>
            {
                var byLevel = a.Level.CompareTo(b.Level);
                if (byLevel != 0) return byLevel;
                var byX = a.Ix.CompareTo(b.Ix);
                return byX != 0 ? byX : a.Iz.CompareTo(b.Iz);
            });
        }

        private static void FillRoomConfigs(PlanView view, RoomSettings roomSettings)
        {
            foreach (RoomType type in Enum.GetValues(typeof(RoomType)))
            {
                var config = roomSettings != null ? roomSettings.GetConfig(type) : RoomTypeConfig.DefaultFor(type);
                view.RoomConfigs[type.ToString()] = new RoomConfigView
                {
                    AllowOpenPlan = config.AllowOpenPlan,
                    BlockFrontDoor = config.BlockFrontDoor,
                    HostsFrontDoor = config.HostsFrontDoor,
                    MinTiles = config.MinTiles,
                    MinTileSide = config.MinTileSide,
                    MinExternalWallCells = config.MinExternalWallCells,
                    FloorPercentageMin = config.FloorPercentageMin,
                    FloorPercentageMax = config.FloorPercentageMax
                };
            }
        }

        private static void FillRequiredRooms(PlanView view, ResidentialHouseTemplate template)
        {
            if (template == null || template.RequiredRooms == null)
                return;

            foreach (var entry in template.RequiredRooms)
            {
                view.RequiredRooms.Add(new RequiredRoomView
                {
                    Type = entry.RoomType.ToString(),
                    MinCount = entry.MinCount,
                    MaxCount = entry.MaxCount
                });
            }
        }
    }
}
