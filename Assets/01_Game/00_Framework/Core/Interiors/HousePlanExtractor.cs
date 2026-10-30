// Maps a building-root-relative part list to a HousePlanData grid: floors -> occupied cells, walls -> edges,
// open-cell components -> rooms (named by their dominant RoomVolume), and Door edges -> door records (with the
// controlling DoorController). Pure math only; unparseable parts are counted and described, never thrown.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>Turns generator-named parts into the baked floor plan the interior runtime consumes.</summary>
    public static partial class HousePlanExtractor
    {
        private const int MaxWarnings = 20;

        /// <summary>
        /// Builds a plan. <paramref name="parts"/> may be null (empty); every malformed record is reported through
        /// <see cref="HousePlanExtractResult.unmatchedParts"/> and at most <see cref="MaxWarnings"/> warnings.
        /// </summary>
        public static HousePlanExtractResult Extract(
            IReadOnlyList<HousePartRecord> parts,
            IReadOnlyList<HouseRoomRecord> rooms,
            float cellSize = 3f,
            float storeyHeight = 3f) =>
            Extract(parts, rooms, null, cellSize, storeyHeight);

        /// <summary>
        ///     Same extraction, also recording which ground-storey plan edge each wall part resolved to. Pass a
        ///     list to receive <see cref="HousePartEdge"/> entries; an entry with EdgeIndex -1 means the part was
        ///     recognised as a wall but mapped to no edge (a door frame, for example).
        /// </summary>
        public static HousePlanExtractResult Extract(
            IReadOnlyList<HousePartRecord> parts,
            IReadOnlyList<HouseRoomRecord> rooms,
            List<HousePartEdge> partEdges,
            float cellSize = 3f,
            float storeyHeight = 3f)
        {
            partEdges?.Clear();
            var result = new HousePlanExtractResult { warnings = new List<string>(4) };
            var cell = cellSize > 0f ? cellSize : 3f;
            var storey = storeyHeight > 0f ? storeyHeight : 3f;
            if (cell != cellSize) AddWarning(result, "cellSize must be positive; using 3");
            if (storey != storeyHeight) AddWarning(result, "storeyHeight must be positive; using 3");

            var floors = new List<FloorCell>(16);
            CollectFloors(parts, cell, result, floors);
            var grid = BuildGrid(floors, cell, storey, result);
            MapWallParts(parts, grid, result, partEdges);
            BuildRooms(rooms, grid, result);
            BuildDoors(grid, CollectControllers(parts), parts);
            result.plan = grid.Plan;
            return result;
        }

        private struct FloorCell
        {
            public int Level;
            public int Ix;
            public int Iz;
            public Vector3 Position;
        }

        private struct GridInfo
        {
            public HousePlanData Plan;
            public Vector3 Origin;
            public float Cell;
            public float StoreyHeight;
        }

        private struct ControllerRef
        {
            public Vector3 Position;
            public string Path;
        }

        // ── Floors and grid ───────────────────────────────────────────────────

        private static void CollectFloors(
            IReadOnlyList<HousePartRecord> parts,
            float cell,
            HousePlanExtractResult result,
            List<FloorCell> floors)
        {
            if (parts == null) return;

            for (var i = 0; i < parts.Count; i++)
            {
                if (ClassifyStructuralParent(parts[i].path) != StructuralContainer.FloorLevel) continue;

                var name = FileName(parts[i].path);
                if (!TryParseFloorName(name, out var level, out var ix, out var iz)) continue;
                if (level < 0 || ix < 0 || iz < 0)
                {
                    NoteUnmatched(result, parts[i].path, "negative floor index");
                    continue;
                }

                floors.Add(new FloorCell
                {
                    Level = level,
                    Ix = ix,
                    Iz = iz,
                    Position = parts[i].localPosition,
                });
            }
        }

        private static GridInfo BuildGrid(
            List<FloorCell> floors,
            float cell,
            float storeyHeight,
            HousePlanExtractResult result)
        {
            if (floors.Count == 0)
            {
                var empty = HousePlanData.Create(1, 1, 1, cell, storeyHeight);
                empty.originLocal = new Vector3(-cell * 0.5f, 0f, -cell * 0.5f);
                AddWarning(result, "no Floor_L* parts; emitted an empty 1x1 plan");
                return new GridInfo { Plan = empty, Origin = empty.originLocal, Cell = cell, StoreyHeight = storeyHeight };
            }

            var baseLevel = int.MaxValue;
            var maxLevel = int.MinValue;
            for (var i = 0; i < floors.Count; i++)
            {
                baseLevel = Mathf.Min(baseLevel, floors[i].Level);
                maxLevel = Mathf.Max(maxLevel, floors[i].Level);
            }

            var offsets = new Vector3[maxLevel + 1];
            var chosenScore = new int[maxLevel + 1];
            for (var l = 0; l <= maxLevel; l++) chosenScore[l] = int.MaxValue;
            for (var i = 0; i < floors.Count; i++)
                RememberLevelOffset(floors[i], cell, offsets, chosenScore);

            // The generator's floor formula is Floor_L<l>_<ix>_<iz> at (ix*Cell, floorY + l*WallHeight, iz*Cell)
            // plus a per-level origin offset (skyscraper shrink). Cell (ix, iz) spans 3ix +- Cell/2, so the
            // (0,0) cell's low corner — the plan origin — is the level offset minus half a cell.
            var origin = new Vector3(
                offsets[baseLevel].x - cell * 0.5f,
                offsets[baseLevel].y - baseLevel * storeyHeight,
                offsets[baseLevel].z - cell * 0.5f);

            var width = 1;
            var depth = 1;
            for (var i = 0; i < floors.Count; i++)
            {
                var cx = floors[i].Ix + CellShift(offsets, baseLevel, floors[i].Level, cell, true);
                var cz = floors[i].Iz + CellShift(offsets, baseLevel, floors[i].Level, cell, false);
                if (cx < 0 || cz < 0)
                {
                    AddWarning(result, "floor cell maps outside the plan: " + DescribeFloor(floors[i]));
                    continue;
                }

                width = Mathf.Max(width, cx + 1);
                depth = Mathf.Max(depth, cz + 1);
            }

            var plan = HousePlanData.Create(width, depth, maxLevel + 1, cell, storeyHeight);
            plan.originLocal = origin;
            for (var i = 0; i < floors.Count; i++) MarkOccupied(plan, floors[i], offsets, baseLevel, cell, result);

            return new GridInfo { Plan = plan, Origin = origin, Cell = cell, StoreyHeight = storeyHeight };
        }

        private static void RememberLevelOffset(
            in FloorCell floor,
            float cell,
            Vector3[] offsets,
            int[] chosenScore)
        {
            var score = floor.Ix + floor.Iz;
            if (score >= chosenScore[floor.Level]) return;

            chosenScore[floor.Level] = score;
            offsets[floor.Level] = new Vector3(
                floor.Position.x - floor.Ix * cell,
                floor.Position.y,
                floor.Position.z - floor.Iz * cell);
        }

        private static int CellShift(Vector3[] offsets, int baseLevel, int level, float cell, bool xAxis)
        {
            var delta = xAxis ? offsets[level].x - offsets[baseLevel].x : offsets[level].z - offsets[baseLevel].z;
            return Mathf.RoundToInt(delta / cell);
        }

        private static void MarkOccupied(
            HousePlanData plan,
            in FloorCell floor,
            Vector3[] offsets,
            int baseLevel,
            float cell,
            HousePlanExtractResult result)
        {
            var x = floor.Ix + CellShift(offsets, baseLevel, floor.Level, cell, true);
            var z = floor.Iz + CellShift(offsets, baseLevel, floor.Level, cell, false);
            if (!plan.InStorey(floor.Level) || !plan.InCell(x, z))
            {
                AddWarning(result, "floor cell outside the plan: " + DescribeFloor(floor));
                return;
            }

            plan.occupied[plan.CellIndex(floor.Level, x, z)] = 1;
        }

        private static string DescribeFloor(in FloorCell floor) =>
            $"Floor_L{floor.Level}_{floor.Ix}_{floor.Iz}";

        // ── Doors ─────────────────────────────────────────────────────────────

        private static List<ControllerRef> CollectControllers(IReadOnlyList<HousePartRecord> parts)
        {
            var controllers = new List<ControllerRef>(4);
            if (parts == null) return controllers;

            for (var i = 0; i < parts.Count; i++)
            {
                if (!parts[i].hasDoorController) continue;
                controllers.Add(new ControllerRef { Position = parts[i].localPosition, Path = parts[i].path });
            }

            return controllers;
        }

        private static void BuildDoors(
            GridInfo grid,
            List<ControllerRef> controllers,
            IReadOnlyList<HousePartRecord> parts)
        {
            var doors = new List<HouseDoorRecord>(8);
            AddEdgeDoors(grid, controllers, vertical: true, doors);
            AddEdgeDoors(grid, controllers, vertical: false, doors);
            MarkFrontDoor(grid, doors, parts);
            grid.Plan.doors = doors.Count == 0 ? Array.Empty<HouseDoorRecord>() : doors.ToArray();
        }

        private static void AddEdgeDoors(
            GridInfo grid,
            List<ControllerRef> controllers,
            bool vertical,
            List<HouseDoorRecord> doors)
        {
            var plan = grid.Plan;
            var lineCount = vertical ? plan.width + 1 : plan.depth + 1;
            var spanCount = vertical ? plan.depth : plan.width;
            for (var storey = 0; storey < plan.storeyCount; storey++)
            for (var line = 0; line < lineCount; line++)
            for (var span = 0; span < spanCount; span++)
                AddEdgeDoor(grid, controllers, vertical, storey, line, span, doors);
        }

        private static void AddEdgeDoor(
            GridInfo grid,
            List<ControllerRef> controllers,
            bool vertical,
            int storey,
            int line,
            int span,
            List<HouseDoorRecord> doors)
        {
            var plan = grid.Plan;
            var kind = vertical
                ? plan.GetVEdge(storey, line, span)
                : plan.GetHEdge(storey, line, span);
            if (kind != HouseEdgeKind.Door) return;

            var midpoint = EdgeMidpoint(grid, storey, vertical, line, span);
            doors.Add(new HouseDoorRecord
            {
                storey = storey,
                vertical = vertical,
                line = line,
                span = span,
                isFront = false,
                controllerPath = NearestController(controllers, midpoint),
            });
        }

        private static Vector3 EdgeMidpoint(GridInfo grid, int storey, bool vertical, int line, int span)
        {
            var plan = grid.Plan;
            var x = grid.Origin.x + (vertical ? line : span + 0.5f) * grid.Cell;
            var z = grid.Origin.z + (vertical ? span + 0.5f : line) * grid.Cell;
            return new Vector3(x, plan.StoreyBaseLocalY(storey), z);
        }

        private static string NearestController(List<ControllerRef> controllers, Vector3 target)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < controllers.Count; i++)
            {
                var distance = (controllers[i].Position - target).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = i;
            }

            return best >= 0 ? controllers[best].Path : null;
        }

        private static void MarkFrontDoor(
            GridInfo grid,
            List<HouseDoorRecord> doors,
            IReadOnlyList<HousePartRecord> parts)
        {
            if (doors.Count == 0) return;

            var sockets = CollectSockets(parts);
            var bestDoor = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < doors.Count; i++)
            {
                if (doors[i].storey != 0 || !IsExterior(grid.Plan, doors[i])) continue;

                var midpoint = EdgeMidpoint(grid, doors[i].storey, doors[i].vertical, doors[i].line, doors[i].span);
                var distance = NearestSocketDistance(sockets, midpoint);
                if (bestDoor >= 0 && distance >= bestDistance) continue;
                bestDistance = distance;
                bestDoor = i;
            }

            if (bestDoor < 0) bestDoor = FindFirstExteriorDoor(grid.Plan, doors);
            if (bestDoor >= 0) doors[bestDoor].isFront = true;
        }

        private static List<Vector3> CollectSockets(IReadOnlyList<HousePartRecord> parts)
        {
            var sockets = new List<Vector3>(2);
            if (parts == null) return sockets;

            for (var i = 0; i < parts.Count; i++)
            {
                if (FileName(parts[i].path).StartsWith("StairSocket", StringComparison.Ordinal))
                    sockets.Add(parts[i].localPosition);
            }

            return sockets;
        }

        private static float NearestSocketDistance(List<Vector3> sockets, Vector3 target)
        {
            var best = float.MaxValue;
            for (var i = 0; i < sockets.Count; i++)
            {
                var dx = sockets[i].x - target.x;
                var dz = sockets[i].z - target.z;
                var distance = dx * dx + dz * dz;
                if (distance < best) best = distance;
            }

            return best;
        }

        private static int FindFirstExteriorDoor(HousePlanData plan, List<HouseDoorRecord> doors)
        {
            for (var i = 0; i < doors.Count; i++)
            {
                if (doors[i].storey == 0 && IsExterior(plan, doors[i])) return i;
            }

            return -1;
        }

        private static bool IsExterior(HousePlanData plan, in HouseDoorRecord door) =>
            door.vertical
                ? plan.IsExteriorVEdge(door.storey, door.line, door.span)
                : plan.IsExteriorHEdge(door.storey, door.line, door.span);

        // ── Shared helpers ────────────────────────────────────────────────────

        private static string FileName(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            var slash = path.LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }

        private static void AddWarning(HousePlanExtractResult result, string message)
        {
            if (result.warnings.Count >= MaxWarnings) return;
            result.warnings.Add(message);
        }

        private static void NoteUnmatched(HousePlanExtractResult result, string path, string why)
        {
            result.unmatchedParts++;
            AddWarning(result, why + ": " + (path ?? "<null>"));
        }

        private static bool TryReadInt(string text, ref int index, out int value)
        {
            value = 0;
            var start = index;
            while (index < text.Length && text[index] >= '0' && text[index] <= '9')
            {
                if (value > 10000) return false;
                value = value * 10 + (text[index] - '0');
                index++;
            }

            return index > start;
        }

        private static bool TryExpect(string text, ref int index, char expected)
        {
            if (index >= text.Length || text[index] != expected) return false;
            index++;
            return true;
        }

        private static bool TryParseFloorName(string name, out int level, out int ix, out int iz)
        {
            level = ix = iz = 0;
            const string floorPrefix = "Floor_L";
            const string upperPrefix = "UpperFloor_L";
            string tail;
            if (name.StartsWith(upperPrefix, StringComparison.Ordinal))
                tail = name.Substring(upperPrefix.Length);
            else if (name.StartsWith(floorPrefix, StringComparison.Ordinal))
                tail = name.Substring(floorPrefix.Length);
            else
                return false;

            var i = 0;
            return TryReadInt(tail, ref i, out level)
                   && TryExpect(tail, ref i, '_')
                   && TryReadInt(tail, ref i, out ix)
                   && TryExpect(tail, ref i, '_')
                   && TryReadInt(tail, ref i, out iz)
                   && i == tail.Length;
        }
    }
}
