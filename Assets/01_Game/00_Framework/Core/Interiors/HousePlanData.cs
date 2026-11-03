// Baked floor plan of one source building: a regular cell grid per storey with walls on cell edges.
// Pure data + index helpers only (no UnityEngine.Object), so the interior core is testable offline.
// Plan space == the building root's local space; the grid is axis-aligned in it.

using System;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>What sits on one cell edge. None = no wall (open between two cells, or nothing at all).</summary>
    public enum HouseEdgeKind : byte
    {
        None = 0,
        Solid = 1,
        Door = 2,
        Window = 3,
        Arch = 4,
    }

    [Serializable]
    public sealed class HouseRoom
    {
        public string name;
        public int storey;
    }

    /// <summary>
    /// A door on a cell edge. <see cref="vertical"/> = the edge lies on x-line <see cref="line"/> beside cell row
    /// <see cref="span"/>; otherwise it lies on z-line <see cref="line"/> beside cell column <see cref="span"/>.
    /// </summary>
    [Serializable]
    public sealed class HouseDoorRecord
    {
        public int storey;
        public bool vertical;
        public int line;
        public int span;
        public bool isFront;
        public string controllerPath;
    }

    [Serializable]
    public sealed class HousePlanData
    {
        public float cellSize = 3f;
        public float storeyHeight = 3f;

        /// <summary>Local position of the (x=0, z=0) cell corner on the storey-0 floor surface.</summary>
        public Vector3 originLocal;

        public int width;
        public int depth;
        public int storeyCount;

        /// <summary>1 = floor cell present. Index: <see cref="CellIndex"/>.</summary>
        public byte[] occupied;

        /// <summary>Room index per cell, -1 = none. Index: <see cref="CellIndex"/>.</summary>
        public short[] roomAt;

        /// <summary><see cref="HouseEdgeKind"/> on x-lines (0..width) per cell row. Index: <see cref="VEdgeIndex"/>.</summary>
        public byte[] vEdges;

        /// <summary><see cref="HouseEdgeKind"/> on z-lines (0..depth) per cell column. Index: <see cref="HEdgeIndex"/>.</summary>
        public byte[] hEdges;

        public HouseRoom[] rooms = Array.Empty<HouseRoom>();
        public HouseDoorRecord[] doors = Array.Empty<HouseDoorRecord>();

        public static HousePlanData Create(int width, int depth, int storeyCount, float cellSize = 3f, float storeyHeight = 3f)
        {
            var plan = new HousePlanData
            {
                width = width,
                depth = depth,
                storeyCount = storeyCount,
                cellSize = cellSize,
                storeyHeight = storeyHeight,
            };
            var cells = storeyCount * width * depth;
            plan.occupied = new byte[cells];
            plan.roomAt = new short[cells];
            for (var i = 0; i < cells; i++) plan.roomAt[i] = -1;
            plan.vEdges = new byte[storeyCount * depth * (width + 1)];
            plan.hEdges = new byte[storeyCount * (depth + 1) * width];
            return plan;
        }

        public int CellIndex(int storey, int x, int z) => (storey * depth + z) * width + x;
        public int VEdgeIndex(int storey, int line, int z) => (storey * depth + z) * (width + 1) + line;
        public int HEdgeIndex(int storey, int line, int x) => (storey * (depth + 1) + line) * width + x;

        public bool InStorey(int storey) => storey >= 0 && storey < storeyCount;
        public bool InCell(int x, int z) => x >= 0 && x < width && z >= 0 && z < depth;

        public bool IsOccupied(int storey, int x, int z) =>
            InStorey(storey) && InCell(x, z) && occupied[CellIndex(storey, x, z)] != 0;

        public int RoomAt(int storey, int x, int z) =>
            IsOccupied(storey, x, z) ? roomAt[CellIndex(storey, x, z)] : -1;

        public HouseEdgeKind GetVEdge(int storey, int line, int z) =>
            InStorey(storey) && line >= 0 && line <= width && z >= 0 && z < depth
                ? (HouseEdgeKind)vEdges[VEdgeIndex(storey, line, z)]
                : HouseEdgeKind.None;

        public HouseEdgeKind GetHEdge(int storey, int line, int x) =>
            InStorey(storey) && line >= 0 && line <= depth && x >= 0 && x < width
                ? (HouseEdgeKind)hEdges[HEdgeIndex(storey, line, x)]
                : HouseEdgeKind.None;

        /// <summary>Exterior = exactly one neighbouring cell is occupied.</summary>
        public bool IsExteriorVEdge(int storey, int line, int z) =>
            IsOccupied(storey, line - 1, z) != IsOccupied(storey, line, z);

        public bool IsExteriorHEdge(int storey, int line, int x) =>
            IsOccupied(storey, x, line - 1) != IsOccupied(storey, x, line);

        public float StoreyBaseLocalY(int storey) => originLocal.y + storey * storeyHeight;

        /// <summary>Storey whose floor band contains <paramref name="localY"/>, clamped to the plan.</summary>
        public int StoreyAtLocalY(float localY)
        {
            if (storeyCount <= 0) return -1;
            // Editor measurement: the quotient uses higher-precision intermediates then rounds to
            // float32, so y=3.1 gives 0.99999994. A 1e-4-storey tolerance keeps points within a
            // few ULP of an exact floor line on the upper storey without moving real 1 mm cases.
            const float StoreyLineTolerance = 1e-4f;
            var s = Mathf.FloorToInt((localY - originLocal.y) / storeyHeight + StoreyLineTolerance);
            return Mathf.Clamp(s, 0, storeyCount - 1);
        }

        /// <summary>Cell under a local-space point (ignores Y). False when outside the grid.</summary>
        public bool TryLocalToCell(Vector3 local, out int x, out int z)
        {
            x = Mathf.FloorToInt((local.x - originLocal.x) / cellSize);
            z = Mathf.FloorToInt((local.z - originLocal.z) / cellSize);
            return InCell(x, z);
        }

        public Vector3 CellCentreLocal(int storey, int x, int z) =>
            new(originLocal.x + (x + 0.5f) * cellSize, StoreyBaseLocalY(storey), originLocal.z + (z + 0.5f) * cellSize);

        /// <summary>Null when consistent; otherwise a short description of the first problem found.</summary>
        public string Validate()
        {
            if (width <= 0 || depth <= 0 || storeyCount <= 0) return $"bad dims {width}x{depth}x{storeyCount}";
            if (cellSize <= 0f || storeyHeight <= 0f) return "non-positive cell size or storey height";
            return ValidateLengths() ?? ValidateRoomIndices();
        }

        private string ValidateLengths()
        {
            var cells = storeyCount * width * depth;
            if (occupied == null || occupied.Length != cells) return "occupied length";
            if (roomAt == null || roomAt.Length != cells) return "roomAt length";
            if (vEdges == null || vEdges.Length != storeyCount * depth * (width + 1)) return "vEdges length";
            if (hEdges == null || hEdges.Length != storeyCount * (depth + 1) * width) return "hEdges length";
            return null;
        }

        private string ValidateRoomIndices()
        {
            var roomCount = rooms?.Length ?? 0;
            foreach (var r in roomAt)
            {
                if (r >= roomCount) return $"roomAt index {r} out of range";
            }

            return null;
        }
    }
}
