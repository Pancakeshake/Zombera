// Ground-storey reachability for the prop-blocker pass. A 0.1 m flood answers the one question the per-prop
// rules cannot: would adding this hole cut a door, stair foot or room off from the main door? Pure data and
// arithmetic only, so the same grid runs in the editor and in tools/offline/house-tests.

using System;

namespace Zombera.Interiors
{
    /// <summary>One point the player must still be able to stand on after blockers are marked.</summary>
    public readonly struct PropReachabilityPoint
    {
        public readonly float X;
        public readonly float Z;

        public PropReachabilityPoint(float x, float z)
        {
            X = x;
            Z = z;
        }
    }

    /// <summary>The ground-storey rectangle the flood may walk in, in house-local metres.</summary>
    public readonly struct PropReachabilityBounds
    {
        public readonly float MinX;
        public readonly float MinZ;
        public readonly float MaxX;
        public readonly float MaxZ;

        public PropReachabilityBounds(float minX, float minZ, float maxX, float maxZ)
        {
            MinX = minX;
            MinZ = minZ;
            MaxX = maxX;
            MaxZ = maxZ;
        }
    }

    /// <summary>Per-required-point verdict; required points are reported in the array's own order.</summary>
    public sealed class PropReachabilityResult
    {
        private readonly bool[] _reachable;

        internal PropReachabilityResult(bool[] reachable, int unreachableCount)
        {
            _reachable = reachable;
            UnreachableCount = unreachableCount;
        }

        public int Count => _reachable != null ? _reachable.Length : 0;
        public int UnreachableCount { get; }
        public bool AllReachable => UnreachableCount == 0;
        public bool IsReachable(int index) => _reachable != null && index >= 0 && index < _reachable.Length && _reachable[index];
    }

    /// <summary>
    ///     Floods the ground storey at <see cref="GridStepMeters" />. Solid wall segments and blockers grown by
    ///     <see cref="PropBlockerRules.AgentRadiusMeters" /> are blocked; door openings stay free. The caller
    ///     passes blocker dimensions already thickened by <see cref="PropBlockerRules.BakedSize" />.
    /// </summary>
    public static class PropReachabilityRules
    {
        /// <summary>Flood resolution. A 0.1 m cell is finer than the 0.35 m agent radius.</summary>
        public const float GridStepMeters = 0.1f;

        /// <summary>Upper bound on a single flood, so a bad rectangle cannot hang the editor.</summary>
        private const int MaxCells = 1000000;

        public static PropReachabilityResult Evaluate(
            in PropReachabilityBounds bounds,
            PropBlockerRect[] solidWalls,
            PropBlockerRect[] doorOpenings,
            PropBlockerRect[] blockers,
            in PropReachabilityPoint mainDoor,
            PropReachabilityPoint[] required)
        {
            if (required == null) required = Array.Empty<PropReachabilityPoint>();
            if (!TryCreateGrid(in bounds, out var grid))
                return AllUnreachable(required.Length);

            var blocked = new bool[grid.Width * grid.Height];
            RasterizeWalls(grid, solidWalls, doorOpenings, blocked);
            RasterizeBlockers(grid, blockers, blocked);

            var visited = new bool[blocked.Length];
            var start = grid.IndexOf(mainDoor.X, mainDoor.Z);
            if (start >= 0 && !blocked[start])
                Flood(grid, blocked, visited, start);

            var reachable = new bool[required.Length];
            var unreachable = 0;
            for (var i = 0; i < required.Length; i++)
            {
                var index = grid.IndexOf(required[i].X, required[i].Z);
                reachable[i] = index >= 0 && visited[index];
                if (!reachable[i]) unreachable++;
            }

            return new PropReachabilityResult(reachable, unreachable);
        }

        private static PropReachabilityResult AllUnreachable(int count) =>
            new(new bool[count], count);

        private static bool TryCreateGrid(in PropReachabilityBounds bounds, out Grid grid)
        {
            grid = default;
            var width = (int)Math.Ceiling((bounds.MaxX - bounds.MinX) / GridStepMeters) + 1;
            var height = (int)Math.Ceiling((bounds.MaxZ - bounds.MinZ) / GridStepMeters) + 1;
            if (width < 2 || height < 2 || (long)width * height > MaxCells) return false;

            grid = new Grid(bounds.MinX, bounds.MinZ, width, height);
            return true;
        }

        private static void RasterizeWalls(
            in Grid grid, PropBlockerRect[] walls, PropBlockerRect[] doors, bool[] blocked)
        {
            if (walls == null) return;
            for (var i = 0; i < walls.Length; i++)
            {
                var wall = walls[i].Grow(GridStepMeters * 0.5f);
                for (var index = 0; index < blocked.Length; index++)
                {
                    if (blocked[index]) continue;

                    var px = grid.X(index % grid.Width);
                    var pz = grid.Z(index / grid.Width);
                    if (wall.ContainsPoint(px, pz) && !InsideAny(doors, px, pz))
                        blocked[index] = true;
                }
            }
        }

        private static void RasterizeBlockers(in Grid grid, PropBlockerRect[] blockers, bool[] blocked)
        {
            if (blockers == null) return;
            for (var i = 0; i < blockers.Length; i++)
            {
                var grown = blockers[i].Grow(PropBlockerRules.AgentRadiusMeters);
                for (var z = 0; z < grid.Height; z++)
                for (var x = 0; x < grid.Width; x++)
                {
                    var index = z * grid.Width + x;
                    if (!blocked[index] && grown.ContainsPoint(grid.X(x), grid.Z(z)))
                        blocked[index] = true;
                }
            }
        }

        private static bool InsideAny(PropBlockerRect[] rects, float x, float z)
        {
            if (rects == null) return false;
            for (var i = 0; i < rects.Length; i++)
                if (rects[i].ContainsPoint(x, z))
                    return true;
            return false;
        }

        private static void Flood(in Grid grid, bool[] blocked, bool[] visited, int start)
        {
            var queue = new int[blocked.Length];
            var head = 0;
            var tail = 0;
            visited[start] = true;
            queue[tail++] = start;

            while (head < tail)
            {
                var index = queue[head++];
                var x = index % grid.Width;
                var z = index / grid.Width;
                TryVisit(grid, blocked, visited, queue, ref tail, x - 1, z);
                TryVisit(grid, blocked, visited, queue, ref tail, x + 1, z);
                TryVisit(grid, blocked, visited, queue, ref tail, x, z - 1);
                TryVisit(grid, blocked, visited, queue, ref tail, x, z + 1);
            }
        }

        private static void TryVisit(
            in Grid grid, bool[] blocked, bool[] visited, int[] queue, ref int tail, int x, int z)
        {
            if (x < 0 || z < 0 || x >= grid.Width || z >= grid.Height) return;
            var index = z * grid.Width + x;
            if (blocked[index] || visited[index]) return;

            visited[index] = true;
            queue[tail++] = index;
        }

        private readonly struct Grid
        {
            private readonly float _minX;
            private readonly float _minZ;

            internal readonly int Width;
            internal readonly int Height;

            internal Grid(float minX, float minZ, int width, int height)
            {
                _minX = minX;
                _minZ = minZ;
                Width = width;
                Height = height;
            }

            internal float X(int x) => _minX + (x + 0.5f) * GridStepMeters;
            internal float Z(int z) => _minZ + (z + 0.5f) * GridStepMeters;

            internal int IndexOf(float x, float z)
            {
                var ix = (int)Math.Floor((x - _minX) / GridStepMeters);
                var iz = (int)Math.Floor((z - _minZ) / GridStepMeters);
                return ix < 0 || iz < 0 || ix >= Width || iz >= Height ? -1 : iz * Width + ix;
            }
        }
    }
}
