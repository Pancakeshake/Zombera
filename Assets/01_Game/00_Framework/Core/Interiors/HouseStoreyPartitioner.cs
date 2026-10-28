// Splits one source-building hierarchy into storey chunks: the direct children of the generator's level and
// group folders are the move units, each assigned to a storey, to the whole Roof subtree, or to Ignore.
// Pure: record paths and root-local positions only, the same inputs the offline plan extractor consumes.

using System;
using System.Collections.Generic;

namespace Zombera.Interiors
{
    public enum HouseChunkKind : byte
    {
        Storey = 0,
        Roof = 1,
        Ignore = 2,
    }

    /// <summary>One move unit (a GameObject a bake would re-parent) with its whole-subtree weight.</summary>
    public struct HouseChunkPart
    {
        /// <summary>'/'-separated path relative to the building root; the unit root, not a descendant.</summary>
        public string path;

        public HouseChunkKind kind;

        /// <summary>Storey index for <see cref="HouseChunkKind.Storey"/>; 0 otherwise.</summary>
        public int storey;

        /// <summary>The unit plus all of its descendants.</summary>
        public int transformCount;

        /// <summary>DoorControllers on the unit and all of its descendants.</summary>
        public int doorControllers;
    }

    /// <summary>
    /// Chooses the move units of a building and assigns them to storey chunks (design §9). Input records must be in
    /// hierarchy order (a depth-first walk), which is how both the editor walker and the probe dumps produce them.
    /// </summary>
    public static class HouseStoreyPartitioner
    {
        private const int MaxStoreyIndex = 10000;
        private const string WallPrefix = "Wall_L";
        private const string FloorSuffix = "Floor";

        private enum RootFolder : byte
        {
            Unknown,
            Floors,
            Ceilings,
            Walls,
            Stairs,
            Rooms,
            RoomVisuals,
            RoomLayouts,
            Roof,
        }

        /// <summary>
        /// Clears <paramref name="results"/>, appends one entry per move unit and returns the count. Container
        /// folders are not units; their children are.
        /// </summary>
        public static int Partition(IReadOnlyList<HousePartRecord> parts, HousePlanData plan, List<HouseChunkPart> results)
        {
            if (results == null) throw new ArgumentNullException(nameof(results));
            results.Clear();
            if (parts == null) return 0;

            var open = -1;
            for (var i = 0; i < parts.Count; i++)
            {
                var path = parts[i].path;
                if (string.IsNullOrEmpty(path))
                {
                    open = -1;
                    continue;
                }

                var depth = Depth(path);
                var root = ClassifyRoot(path);
                var unitDepth = ResolveUnitDepth(path, depth, root);
                if (unitDepth < 0 || depth < unitDepth)
                {
                    open = -1;
                    continue;
                }

                open = depth == unitDepth
                    ? AddUnit(parts[i], path, root, plan, results)
                    : AttachToUnit(path, parts[i].hasDoorController, results, open);
            }

            return results.Count;
        }

        /// <summary>
        /// Per-chunk totals: index 0..storeyCount-1 = storeys, index storeyCount = roof. Clears the
        /// first storeyCount+1 slots of both arrays; Ignore units are excluded.
        /// </summary>
        public static void Totals(IReadOnlyList<HouseChunkPart> chunkParts, int storeyCount, int[] transforms, int[] doors)
        {
            if (transforms == null || doors == null) return;

            var storeys = storeyCount > 0 ? storeyCount : 0;
            var slots = storeys + 1;
            var clear = Math.Min(slots, Math.Min(transforms.Length, doors.Length));
            for (var i = 0; i < clear; i++)
            {
                transforms[i] = 0;
                doors[i] = 0;
            }

            if (chunkParts == null) return;
            for (var i = 0; i < chunkParts.Count; i++)
            {
                var part = chunkParts[i];
                if (part.kind == HouseChunkKind.Ignore) continue;

                var slot = part.kind == HouseChunkKind.Roof ? storeys : part.storey;
                if (slot < 0 || slot >= slots || slot >= transforms.Length || slot >= doors.Length) continue;
                transforms[slot] += part.transformCount;
                doors[slot] += part.doorControllers;
            }
        }

        // ── Unit selection ────────────────────────────────────────────────────

        private static int AddUnit(
            in HousePartRecord part,
            string path,
            RootFolder root,
            HousePlanData plan,
            List<HouseChunkPart> results)
        {
            var kind = KindOf(path, root);
            results.Add(new HouseChunkPart
            {
                path = path,
                kind = kind,
                storey = kind == HouseChunkKind.Storey ? StoreyOf(part, path, root, plan) : 0,
                transformCount = 1,
                doorControllers = part.hasDoorController ? 1 : 0,
            });
            return results.Count - 1;
        }

        private static int AttachToUnit(
            string path,
            bool hasDoorController,
            List<HouseChunkPart> results,
            int open)
        {
            var owner = open;
            if (owner < 0 || owner >= results.Count || !IsUnder(path, results[owner].path))
                owner = FindAncestorUnit(path, results);
            if (owner < 0) return -1;

            var unit = results[owner];
            unit.transformCount++;
            if (hasDoorController) unit.doorControllers++;
            results[owner] = unit;
            return owner;
        }

        private static int FindAncestorUnit(string path, List<HouseChunkPart> results)
        {
            for (var i = results.Count - 1; i >= 0; i--)
                if (IsUnder(path, results[i].path)) return i;
            return -1;
        }

        /// <summary>True when <paramref name="path"/> is a strict descendant of <paramref name="unitPath"/>.</summary>
        private static bool IsUnder(string path, string unitPath)
        {
            if (string.IsNullOrEmpty(unitPath) || path.Length <= unitPath.Length) return false;
            return path[unitPath.Length] == '/' && path.StartsWith(unitPath, StringComparison.Ordinal);
        }

        private static HouseChunkKind KindOf(string path, RootFolder root)
        {
            if (root == RootFolder.Roof) return HouseChunkKind.Roof;
            if (root == RootFolder.Unknown) return HouseChunkKind.Ignore;
            if (root == RootFolder.Walls && !IsKnownWallGroup(path)) return HouseChunkKind.Ignore;
            return HouseChunkKind.Storey;
        }

        private static bool IsKnownWallGroup(string path) =>
            SegmentEquals(path, 1, "External") || SegmentEquals(path, 1, "Internal");

        /// <summary>Depth of a unit root in this path, or -1 for a container folder that is not a unit.</summary>
        private static int ResolveUnitDepth(string path, int depth, RootFolder root)
        {
            switch (root)
            {
                case RootFolder.Floors:
                case RootFolder.Ceilings:
                    return depth >= 3 ? 3 : -1;
                case RootFolder.Walls:
                    return WallUnitDepth(path, depth);
                case RootFolder.Stairs:
                case RootFolder.RoomVisuals:
                    return depth >= 2 ? 2 : -1;
                case RootFolder.Rooms:
                    return RoomUnitDepth(path, depth);
                case RootFolder.RoomLayouts:
                    return depth >= 3 ? 3 : -1;
                default:
                    return 1;
            }
        }

        private static int WallUnitDepth(string path, int depth)
        {
            if (depth < 2) return -1;
            if (!IsKnownWallGroup(path)) return 2;
            return depth >= 3 ? 3 : -1;
        }

        private static int RoomUnitDepth(string path, int depth)
        {
            if (depth < 2) return -1;
            if (!IsLevelSegment(path, 1)) return 2;
            return depth >= 3 ? 3 : -1;
        }

        private static RootFolder ClassifyRoot(string path)
        {
            if (SegmentEquals(path, 0, "Floors")) return RootFolder.Floors;
            if (SegmentEquals(path, 0, "Ceilings")) return RootFolder.Ceilings;
            if (SegmentEquals(path, 0, "Walls")) return RootFolder.Walls;
            if (SegmentEquals(path, 0, "Stairs")) return RootFolder.Stairs;
            if (SegmentEquals(path, 0, "Rooms")) return RootFolder.Rooms;
            if (SegmentEquals(path, 0, "RoomVisuals")) return RootFolder.RoomVisuals;
            if (SegmentEquals(path, 0, "RoomLayouts")) return RootFolder.RoomLayouts;
            if (SegmentEquals(path, 0, "Roof")) return RootFolder.Roof;
            return RootFolder.Unknown;
        }

        // ── Storey assignment ─────────────────────────────────────────────────

        private static int StoreyOf(in HousePartRecord part, string path, RootFolder root, HousePlanData plan)
        {
            var storey = -1;
            switch (root)
            {
                case RootFolder.Floors:
                case RootFolder.Ceilings:
                    if (!TryParseLevelFolder(path, SegmentStart(path, 1), out storey)) storey = StoreyAtY(part, plan);
                    break;
                case RootFolder.Walls:
                    if (!TryParseWallStorey(path, out storey)) storey = StoreyAtY(part, plan);
                    break;
                case RootFolder.Rooms:
                    if (!TryParseRoomStorey(path, out storey)) storey = StoreyAtY(part, plan);
                    break;
                default:
                    storey = StoreyAtY(part, plan);
                    break;
            }

            return ClampStorey(storey, plan);
        }

        private static int StoreyAtY(in HousePartRecord part, HousePlanData plan) =>
            plan == null || plan.storeyCount <= 0 ? 0 : plan.StoreyAtLocalY(part.localPosition.y);

        private static int ClampStorey(int storey, HousePlanData plan)
        {
            if (plan == null || plan.storeyCount <= 0 || storey < 0) return 0;
            return storey < plan.storeyCount ? storey : plan.storeyCount - 1;
        }

        /// <summary>"Ground Floor" = 0, "1st Floor" = 1, ... (the generator's level-folder names).</summary>
        private static bool TryParseLevelFolder(string path, int start, out int storey)
        {
            storey = 0;
            if (start < 0) return false;

            var end = SegmentEnd(path, start);
            if (EqualsSlice(path, start, end, "Ground Floor") || EqualsSlice(path, start, end, "Ground")) return true;

            var index = start;
            var value = 0;
            var digits = 0;
            while (index < end && IsDigit(path[index]))
            {
                value = value * 10 + (path[index] - '0');
                index++;
                digits++;
                if (value > MaxStoreyIndex) return false;
            }

            if (digits == 0) return false;
            if (index + 1 < end && IsOrdinalPair(path[index], path[index + 1])) index += 2;
            if (index == end)
            {
                storey = value;
                return true;
            }

            if (path[index] == ' ' && EqualsSlice(path, index + 1, end, FloorSuffix))
            {
                storey = value;
                return true;
            }

            if (!EqualsSlice(path, index, end, FloorSuffix)) return false;
            storey = value;
            return true;
        }

        /// <summary>"Wall_L&lt;n&gt;_..." carries its storey in the name.</summary>
        private static bool TryParseWallStorey(string path, out int storey)
        {
            storey = 0;
            var start = LastSegmentStart(path);
            if (path.Length - start <= WallPrefix.Length) return false;
            if (!EqualsSlice(path, start, start + WallPrefix.Length, WallPrefix)) return false;

            var index = start + WallPrefix.Length;
            var value = 0;
            var digits = 0;
            while (index < path.Length && IsDigit(path[index]))
            {
                value = value * 10 + (path[index] - '0');
                index++;
                digits++;
                if (value > MaxStoreyIndex) return false;
            }

            if (digits == 0) return false;
            if (index < path.Length && path[index] != '_') return false;
            storey = value;
            return true;
        }

        /// <summary>The trailing "_L&lt;k&gt;" of a room name, e.g. "Stairwell_L0_to_L1_L0" = storey 0.</summary>
        private static bool TryParseRoomStorey(string path, out int storey)
        {
            storey = 0;
            var start = LastSegmentStart(path);
            for (var i = path.Length - 2; i > start; i--)
            {
                if (path[i] != '_' || path[i + 1] != 'L') continue;

                var value = 0;
                var digits = 0;
                var end = i + 2;
                while (end < path.Length && IsDigit(path[end]))
                {
                    value = value * 10 + (path[end] - '0');
                    end++;
                    digits++;
                    if (value > MaxStoreyIndex) return false;
                }

                if (digits > 0 && end == path.Length)
                {
                    storey = value;
                    return true;
                }
            }

            return false;
        }

        // ── Path helpers (allocation-free) ────────────────────────────────────

        /// <summary>Number of '/'-separated segments: "Roof" = 1, "Floors/Ground Floor/Floor_L0_0_0" = 3.</summary>
        private static int Depth(string path)
        {
            var depth = 1;
            for (var i = 0; i < path.Length; i++)
                if (path[i] == '/') depth++;
            return depth;
        }

        private static int SegmentStart(string path, int index)
        {
            var start = 0;
            for (var s = 0; s < index; s++)
            {
                var slash = path.IndexOf('/', start);
                if (slash < 0) return -1;
                start = slash + 1;
            }

            return start;
        }

        private static int SegmentEnd(string path, int start)
        {
            if (start < 0) return -1;
            var slash = path.IndexOf('/', start);
            return slash < 0 ? path.Length : slash;
        }

        private static int LastSegmentStart(string path)
        {
            var slash = path.LastIndexOf('/');
            return slash < 0 ? 0 : slash + 1;
        }

        private static bool SegmentEquals(string path, int index, string value)
        {
            var start = SegmentStart(path, index);
            if (start < 0) return false;
            return EqualsSlice(path, start, SegmentEnd(path, start), value);
        }

        /// <summary>True for a "Rooms/&lt;L&gt;" level folder: 'L' followed by digits only.</summary>
        private static bool IsLevelSegment(string path, int index)
        {
            var start = SegmentStart(path, index);
            if (start < 0) return false;

            var end = SegmentEnd(path, start);
            if (end - start < 2 || path[start] != 'L') return false;
            for (var i = start + 1; i < end; i++)
                if (!IsDigit(path[i])) return false;
            return true;
        }

        private static bool EqualsSlice(string path, int start, int end, string value) =>
            start >= 0 && end >= start
            && end - start == value.Length
            && string.CompareOrdinal(path, start, value, 0, value.Length) == 0;

        private static bool IsOrdinalPair(char first, char second) =>
            (first == 's' && second == 't')
            || (first == 'n' && second == 'd')
            || (first == 'r' && second == 'd')
            || (first == 't' && second == 'h');

        private static bool IsDigit(char value) => value >= '0' && value <= '9';
    }
}
