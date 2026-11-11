#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal sealed class LayoutPlan
        {
            internal LayoutDocument Document;
            internal float Grid;
            internal float StoreyHeight;
            internal float[] WallWidths;
            internal float[] FloorSizes;
            internal float[] RoofPanelSizes;
            internal float[] TrimLengths;
            internal float TrimMinPiece;
            internal float RoofCutMinPiece;
            internal float RoofThickness;
            internal int WidthCells;
            internal int DepthCells;
            internal float FoundationTop;
            internal float GuardHeight;
            internal float PostSize;
            internal float PorchRailHeight;
            internal float MaxRiser;
            internal float WindowSill;
            internal float WindowHead;
            internal float DoorHead;
            internal float ArchHead;
            internal float StorefrontSill;
            internal float StorefrontHead;
            internal float StorefrontBay;
            internal float CanopyThickness;
            internal float SignBandThickness;
            internal readonly List<LayoutLevelPlan> Levels = new();
            internal readonly List<LayoutStair> Stairs = new();
            internal readonly List<LayoutPorch> Porches = new();
            internal readonly List<LayoutCanopy> Canopies = new();
            internal readonly List<LayoutSignBand> SignBands = new();
            internal readonly List<LayoutRoof> Roofs = new();
            internal readonly List<string> NotPlacedRoofs = new();
            internal readonly List<string> SkippedWallGaps = new();
            internal readonly List<LayoutKitPlacement> ShellPieces = new();

            // The harness reads exact cut clips for the template; Unity ignores this static.
            internal static LayoutPlan CurrentLayoutPlan;
        }

        internal sealed class LayoutLevelPlan
        {
            internal LayoutPlan Plan;
            internal int Level;
            internal float FloorY;
            internal float SurfaceY;
            internal float MinX;
            internal float MinZ;
            internal int CellsX;
            internal int CellsZ;
            internal int[,] Owner;
            internal readonly List<LayoutRoomPlan> Rooms = new();
            internal readonly List<LayoutRunPlan> Runs = new();
            internal readonly List<LayoutTilePlan> FloorTiles = new();
            internal readonly List<LayoutTilePlan> CeilingTiles = new();
        }

        internal sealed class LayoutRoomPlan
        {
            internal LayoutRoom Source;
            internal int CellCount;
        }

        internal sealed class LayoutRunPlan
        {
            internal string Axis;
            internal float Line;
            internal float Start;
            internal float End;
            internal bool Exterior;
            internal string RoomA;
            internal string RoomB;
            internal readonly List<LayoutOpeningPlan> Openings = new();
            internal readonly List<LayoutPiecePlan> Pieces = new();
        }

        internal sealed class LayoutOpeningPlan
        {
            internal string Kind;
            internal string From;
            internal string To;
            internal float Start;
            internal float Width;
            internal float Sill;
            internal float Head;
            internal float? Bay;
            internal readonly List<LayoutStorefrontDoor> Doors = new();
        }

        internal sealed class LayoutPiecePlan
        {
            internal bool IsOpening;
            internal string Prefix;
            internal float Start;
            internal float Width;
            internal float Bottom;
            internal float Height;
            internal string Suffix;
            internal string Key;
        }

        internal sealed class LayoutTilePlan
        {
            internal float X;
            internal float Y;
            internal float Z;
            internal float Width;
            internal float Depth;
            internal string Key;
        }

        /// <summary>
        ///     Layout path entry. Runs only when LayoutJsonPath is set; it draws no random numbers and
        ///     does not touch any of the 3 m planner structures.
        /// </summary>
        private static bool TryComputeLayoutGenerationPlan(GenerationContext context, out string errorMessage)
        {
            errorMessage = null;
            var settings = context.Settings;
            if (!TryReadLayout(settings.LayoutJsonPath, out var document, out errorMessage))
                return false;
            if (!TryNormalizeLayoutSizes(settings.LayoutWallWidths, document.Grid, "LayoutWallWidths",
                    out var wallWidths, out errorMessage) ||
                !TryNormalizeLayoutSizes(settings.LayoutFloorSizes, document.Grid, "LayoutFloorSizes",
                    out var floorSizes, out errorMessage) ||
                !TryNormalizeLayoutSizes(settings.LayoutRoofPanelSizes, document.Grid,
                    "LayoutRoofPanelSizes", out var roofPanelSizes, out errorMessage) ||
                !TryNormalizeLayoutLengths(settings.LayoutTrimLengths, "LayoutTrimLengths",
                    out var trimLengths, out errorMessage))
                return false;

            var plan = new LayoutPlan
            {
                Document = document,
                Grid = document.Grid,
                StoreyHeight = document.StoreyHeight,
                WallWidths = wallWidths,
                FloorSizes = floorSizes,
                RoofPanelSizes = roofPanelSizes,
                TrimLengths = trimLengths,
                TrimMinPiece = settings.LayoutTrimMinPiece,
                RoofCutMinPiece = settings.LayoutRoofCutMinPiece,
                RoofThickness = settings.LayoutRoofThickness,
                FoundationTop = ResolveLayoutFoundationTop(document, settings),
                GuardHeight = settings.LayoutGuardHeight,
                PostSize = settings.LayoutPostSize,
                PorchRailHeight = settings.LayoutPorchRailHeight,
                MaxRiser = settings.LayoutMaxRiser,
                WindowSill = settings.LayoutWindowSill,
                WindowHead = settings.LayoutWindowHead,
                DoorHead = settings.LayoutDoorHead,
                ArchHead = settings.LayoutArchHead,
                StorefrontSill = settings.LayoutStorefrontSill,
                StorefrontHead = settings.LayoutStorefrontHead,
                StorefrontBay = settings.LayoutStorefrontBay,
                CanopyThickness = settings.LayoutCanopyThickness,
                SignBandThickness = settings.LayoutSignBandThickness
            };
            if (!TryReadLayoutShell(document, plan, out errorMessage))
                return false;
            foreach (var level in document.Levels)
                if (!TryBuildLayoutLevel(level, plan, out errorMessage))
                    return false;
            if (!TryBuildLayoutFoundation(plan, out errorMessage) ||
                !TryBuildLayoutStairs(plan, out errorMessage) ||
                !TryBuildLayoutPorches(plan, out errorMessage) ||
                !TryBuildLayoutCanopies(plan, out errorMessage) ||
                !TryBuildLayoutRoofs(plan, out errorMessage) ||
                !TryBuildSignBands(plan, out errorMessage))
                return false;

            settings.LayoutPlan = plan;
            LayoutPlan.CurrentLayoutPlan = plan;
            context.Plan.FloorCount = plan.Levels.Count;
            context.Plan.Width = plan.WidthCells;
            context.Plan.Depth = plan.DepthCells;
            context.Plan.MinFootprintWidth = plan.WidthCells;
            context.Plan.MinFootprintDepth = plan.DepthCells;
            context.Plan.NeedsStairs = false;
            context.Plan.EffectiveStairCount = 0;
            context.Plan.StairTransitions = Array.Empty<StairTransition>();
            context.Plan.SkipUpperLandingFloors.Clear();

            context.OutputFolder = ResolveOutputFolder(settings);
            var folder = context.OutputFolder.TrimEnd('/', '\\') + "/Layout";
            EnsureFolderExists(folder);
            context.AssetFileName = SafeLayoutName(document.Id);
            context.AssetPath = CombinePrefabPath(folder, context.AssetFileName + ".prefab");
            return true;
        }


        private static string SafeLayoutName(string id)
        {
            var text = string.IsNullOrWhiteSpace(id) ? "Layout" : id.Trim();
            var safe = new char[text.Length];
            for (var i = 0; i < text.Length; i++)
                safe[i] = char.IsLetterOrDigit(text[i]) || text[i] == '_' || text[i] == '-'
                    ? text[i]
                    : '_';
            return new string(safe);
        }

        private static bool TryBuildLayoutLevel(LayoutLevel level, LayoutPlan plan, out string error)
        {
            error = null;
            var levelPlan = new LayoutLevelPlan
            {
                Plan = plan,
                Level = level.Level,
                FloorY = level.FloorY,
                SurfaceY = plan.FoundationTop + level.FloorY
            };
            if (!TrySetBounds(levelPlan, level, plan.Grid, out error))
                return false;
            if (!TryBuildOwnerGrid(levelPlan, level, plan.Grid, out error))
                return false;

            if (!BuildExteriorRuns(levelPlan, level, plan.Grid, out error))
                return false;
            BuildInteriorRuns(levelPlan, level, plan.Grid);
            if (!TryAttachOpenings(levelPlan, level, plan.Grid, out error))
                return false;
            if (!TrySplitRuns(levelPlan, plan, out error))
                return false;
            if (!TryBuildTiles(levelPlan, plan, out error))
                return false;

            plan.Levels.Add(levelPlan);
            plan.WidthCells = Mathf.Max(plan.WidthCells, levelPlan.CellsX);
            plan.DepthCells = Mathf.Max(plan.DepthCells, levelPlan.CellsZ);
            return true;
        }

        private static bool TrySetBounds(LayoutLevelPlan levelPlan, LayoutLevel level, float grid, out string error)
        {
            var minX = float.MaxValue;
            var minZ = float.MaxValue;
            var maxX = float.MinValue;
            var maxZ = float.MinValue;
            foreach (var point in level.Outline)
            {
                minX = Mathf.Min(minX, point.X);
                minZ = Mathf.Min(minZ, point.Z);
                maxX = Mathf.Max(maxX, point.X);
                maxZ = Mathf.Max(maxZ, point.Z);
            }

            levelPlan.MinX = minX;
            levelPlan.MinZ = minZ;
            levelPlan.CellsX = Mathf.RoundToInt((maxX - minX) / grid);
            levelPlan.CellsZ = Mathf.RoundToInt((maxZ - minZ) / grid);
            error = null;
            if (levelPlan.CellsX <= 0 || levelPlan.CellsZ <= 0)
            {
                error = "levels[" + level.Level + "].outline: empty bounds";
                return false;
            }

            return true;
        }

        private static bool TryBuildOwnerGrid(
            LayoutLevelPlan levelPlan, LayoutLevel level, float grid, out string error)
        {
            error = null;
            levelPlan.Owner = new int[levelPlan.CellsX, levelPlan.CellsZ];
            for (var ix = 0; ix < levelPlan.CellsX; ix++)
            for (var iz = 0; iz < levelPlan.CellsZ; iz++)
            {
                var x = levelPlan.MinX + (ix + 0.5f) * grid;
                var z = levelPlan.MinZ + (iz + 0.5f) * grid;
                if (!PointInPolygon(level.Outline, x, z) || InHole(level.Holes, x, z))
                {
                    levelPlan.Owner[ix, iz] = -1;
                    continue;
                }

                var owner = RoomIndexAt(level.Rooms, x, z);
                if (owner == -2)
                {
                    error = "levels[" + level.Level + "].rooms: overlapping room rects at (" + x + ", " + z + ")";
                    return false;
                }

                if (owner < 0)
                {
                    error = "levels[" + level.Level + "].rooms: (" + x + ", " + z +
                            ") is inside the outline but owned by no room rect";
                    return false;
                }

                levelPlan.Owner[ix, iz] = owner;
            }

            levelPlan.Rooms.Clear();
            for (var i = 0; i < level.Rooms.Count; i++)
                levelPlan.Rooms.Add(new LayoutRoomPlan { Source = level.Rooms[i] });
            for (var ix = 0; ix < levelPlan.CellsX; ix++)
            for (var iz = 0; iz < levelPlan.CellsZ; iz++)
                if (levelPlan.Owner[ix, iz] >= 0)
                    levelPlan.Rooms[levelPlan.Owner[ix, iz]].CellCount++;
            return true;
        }

        private static bool InHole(List<LayoutRect> holes, float x, float z)
        {
            foreach (var hole in holes)
                if (x >= hole.X0 && x <= hole.X1 && z >= hole.Z0 && z <= hole.Z1)
                    return true;
            return false;
        }

        private static int RoomIndexAt(List<LayoutRoom> rooms, float x, float z)
        {
            var found = -1;
            for (var i = 0; i < rooms.Count; i++)
            foreach (var rect in rooms[i].Rects)
                if (x > rect.X0 && x < rect.X1 && z > rect.Z0 && z < rect.Z1)
                {
                    if (found >= 0)
                        return -2;
                    found = i;
                }

            return found;
        }

        private static bool BuildExteriorRuns(
            LayoutLevelPlan levelPlan, LayoutLevel level, float grid, out string error)
        {
            error = null;
            for (var i = 0; i < level.Outline.Count; i++)
            {
                var a = level.Outline[i];
                var b = level.Outline[(i + 1) % level.Outline.Count];
                var alongX = Math.Abs(a.Z - b.Z) < 1e-5f;
                var alongZ = Math.Abs(a.X - b.X) < 1e-5f;
                if (!alongX && !alongZ)
                {
                    // shortcut: only axis-aligned outlines are walled; a chamfered outline needs a
                    // general segment run, add it when a layout with a chamfer must build.
                    error = "levels[" + level.Level + "].outline[" + i +
                            "]: only axis-aligned edges are supported";
                    return false;
                }

                var start = alongX ? Mathf.Min(a.X, b.X) : Mathf.Min(a.Z, b.Z);
                var end = alongX ? Mathf.Max(a.X, b.X) : Mathf.Max(a.Z, b.Z);
                if (end - start < 1e-5f)
                    continue;
                levelPlan.Runs.Add(new LayoutRunPlan
                {
                    Axis = alongX ? "x" : "z",
                    Line = alongX ? a.Z : a.X,
                    Start = start,
                    End = end,
                    Exterior = true
                });
            }

            return true;
        }

        private static void BuildInteriorRuns(LayoutLevelPlan levelPlan, LayoutLevel level, float grid)
        {
            var edges = new Dictionary<(string Axis, int Line, int RoomA, int RoomB), List<(int A, int B)>>();
            for (var ix = 0; ix < levelPlan.CellsX; ix++)
            for (var iz = 0; iz < levelPlan.CellsZ; iz++)
            {
                var owner = levelPlan.Owner[ix, iz];
                if (owner < 0)
                    continue;
                if (ix + 1 < levelPlan.CellsX)
                    AddBoundary(edges, "z", ix + 1, owner, levelPlan.Owner[ix + 1, iz], iz, iz + 1);
                if (iz + 1 < levelPlan.CellsZ)
                    AddBoundary(edges, "x", iz + 1, owner, levelPlan.Owner[ix, iz + 1], ix, ix + 1);
            }

            foreach (var pair in edges)
            {
                var intervals = pair.Value;
                intervals.Sort((a, b) => a.A.CompareTo(b.A));
                var start = intervals[0].A;
                var end = intervals[0].B;
                for (var i = 1; i < intervals.Count; i++)
                {
                    if (intervals[i].A <= end + 1)
                        end = Mathf.Max(end, intervals[i].B);
                    else
                    {
                        AddInteriorRun(levelPlan, level, pair.Key, start, end, grid);
                        start = intervals[i].A;
                        end = intervals[i].B;
                    }
                }

                AddInteriorRun(levelPlan, level, pair.Key, start, end, grid);
            }
        }

        private static void AddBoundary(
            Dictionary<(string Axis, int Line, int RoomA, int RoomB), List<(int A, int B)>> edges,
            string axis, int line, int roomA, int roomB, int start, int end)
        {
            if (roomB < 0 || roomA == roomB)
                return;
            var key = roomA < roomB ? (axis, line, roomA, roomB) : (axis, line, roomB, roomA);
            if (!edges.TryGetValue(key, out var list))
            {
                list = new List<(int A, int B)>();
                edges[key] = list;
            }

            list.Add((start, end));
        }

        private static void AddInteriorRun(
            LayoutLevelPlan levelPlan, LayoutLevel level,
            (string Axis, int Line, int RoomA, int RoomB) key, int start, int end, float grid)
        {
            levelPlan.Runs.Add(new LayoutRunPlan
            {
                Axis = key.Axis,
                Line = key.Axis == "x"
                    ? levelPlan.MinZ + key.Line * grid
                    : levelPlan.MinX + key.Line * grid,
                Start = key.Axis == "x"
                    ? levelPlan.MinX + start * grid
                    : levelPlan.MinZ + start * grid,
                End = key.Axis == "x"
                    ? levelPlan.MinX + end * grid
                    : levelPlan.MinZ + end * grid,
                Exterior = false,
                RoomA = level.Rooms[key.RoomA].Id,
                RoomB = level.Rooms[key.RoomB].Id
            });
        }

    }

}
#endif
