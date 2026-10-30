// Per-house portal cache for the agent visibility gate. Window quads come from HouseWindowSightPortals' plan span
// cache (built once per house, on focus enter); door quads are built once from HouseInstance.TryGetDoorWorld and
// their open/barricaded flags are re-read on every evaluation, so opening a door reveals without a rebuild.
// Each quad carries the plan edge it came from: a window's edge is read back from the quad's local centre with the
// plan math (so HouseWindowSightPortals stays untouched), a door's edge comes from its plan record. The room-region
// filter then keeps only the portals whose inside cell is reachable from the eye, and its entry chain (the interior
// doorways crossed to reach that cell) is exposed per portal for the chained doorway test and the probe.
// Everything here is allocated on focus enter only; RefreshDoors allocates nothing.

using System;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>One focused house's window and door openings as world quads, with the plan edge behind each.</summary>
    public sealed class InteriorPortalSet
    {
        private const float EdgeLineTolerance = 0.2f;

        /// <summary>
        /// Half the measured clear opening of the SM_Doorway frame. Live 2026-10-30: clear at ±0.40 m and blocked
        /// at ±0.45 m, for all six doors of Residential_1_Bedroom_6x6_2. The 1.2 m cell rule
        /// (<see cref="HouseWindowSightPortals.DoorHalfWidthMeters" />) describes the wall opening, not the frame's
        /// clear width, so the gate must not count a line through the frame trim.
        /// </summary>
        public const float DoorClearHalfWidthMeters = 0.40f;

        private readonly int _houseId;
        private readonly HouseInstance _house;
        private readonly PortalQuad[] _windowQuads;
        private readonly PortalQuad[] _doorQuads;
        private readonly PortalEdge[] _windowEdges;
        private readonly PortalEdge[] _doorEdges;
        private readonly bool[] _doorActive;
        private readonly int _windowCount;
        private readonly int _doorCount;
        private int _activeDoorCount;
        private bool _doorStatesInitialized;
        private bool _doorStatesChanged;

        public InteriorPortalSet(int houseId, HouseInstance house)
        {
            _houseId = houseId;
            _house = house;

            _windowCount = house != null ? HouseWindowSightPortals.GetWindowQuadCount(house) : 0;
            _windowQuads = _windowCount > 0 ? new PortalQuad[_windowCount] : Array.Empty<PortalQuad>();
            _windowEdges = _windowCount > 0 ? new PortalEdge[_windowCount] : Array.Empty<PortalEdge>();
            if (_windowCount > 0)
            {
                _windowCount = HouseWindowSightPortals.GetWindowWorldQuads(house, _windowQuads);
                for (var i = 0; i < _windowCount; i++) _windowEdges[i] = ResolveWindowEdge(_windowQuads[i]);
            }

            var doors = house?.Plan?.doors;
            _doorCount = doors != null ? doors.Length : 0;
            _doorQuads = _doorCount > 0 ? new PortalQuad[_doorCount] : Array.Empty<PortalQuad>();
            _doorEdges = _doorCount > 0 ? new PortalEdge[_doorCount] : Array.Empty<PortalEdge>();
            _doorActive = _doorCount > 0 ? new bool[_doorCount] : Array.Empty<bool>();
            BuildDoorQuads();
            RefreshDoors();
        }

        /// <summary>Number of window openings baked into the plan (all storeys).</summary>
        public int WindowCount => _windowCount;

        /// <summary>Number of door openings in the plan, open or not.</summary>
        public int DoorCount => _doorCount;

        /// <summary>Doors that are open AND not barricaded as of the last <see cref="RefreshDoors" />.</summary>
        public int ActiveDoorCount => _activeDoorCount;

        /// <summary>Windows plus currently active doors: how many pyramids an evaluation can test.</summary>
        public int PortalCount => _windowCount + _activeDoorCount;

        /// <summary>True when the last <see cref="RefreshDoors" /> changed any door's open/barricaded state.</summary>
        public bool DoorStatesChanged => _doorStatesChanged;

        /// <summary>The per-door active flags the room flood fill reads; owned by this set, never rebuilt per frame.</summary>
        internal bool[] DoorActiveStates => _doorActive;

        public PortalQuad WindowQuad(int index) => _windowQuads[index];

        public PortalQuad DoorQuad(int index) => _doorQuads[index];

        public bool IsDoorActive(int index) => index >= 0 && index < _doorCount && _doorActive[index];

        /// <summary>Window portal whose inside cell is in the eye's room region.</summary>
        public bool IsWindowActive(int index, InteriorRoomRegion region)
        {
            if (region == null || index < 0 || index >= _windowCount) return false;

            var edge = _windowEdges[index];
            return edge.HasInside && region.Contains(edge.Storey, edge.InsideX, edge.InsideZ);
        }

        /// <summary>Exterior-door portal whose inside cell is in the eye's room region.</summary>
        public bool IsDoorActive(int index, InteriorRoomRegion region)
        {
            if (region == null || !IsDoorActive(index)) return false;

            var edge = _doorEdges[index];
            return edge.Exterior && edge.HasInside && region.Contains(edge.Storey, edge.InsideX, edge.InsideZ);
        }

        /// <summary>True when both cells beside the door are occupied, i.e. it is an interior doorway.</summary>
        public bool IsInteriorDoor(int index)
        {
            if (index < 0 || index >= _doorCount) return false;
            var edge = _doorEdges[index];
            return edge.HasInside && !edge.Exterior;
        }

        /// <summary>Storey of a plan door, or -1 when the record is missing.</summary>
        public int DoorStorey(int index)
        {
            var doors = _house?.Plan?.doors;
            if (doors == null || index < 0 || index >= doors.Length || doors[index] == null) return -1;
            return doors[index].storey;
        }

        /// <summary>
        /// Copies the interior-door chain between the eye's room and a window's inside cell, most recent door first.
        /// Empty for a window in the eye's own room; the caller owns the destination buffer.
        /// </summary>
        public int CopyWindowDoorChain(int index, InteriorRoomRegion region, int[] destination, int offset)
        {
            if (region == null || index < 0 || index >= _windowCount) return 0;
            var edge = _windowEdges[index];
            return edge.HasInside ? region.CopyDoorChain(edge.Storey, edge.InsideX, edge.InsideZ, destination, offset) : 0;
        }

        /// <summary>Same chain for an active exterior-door portal's inside cell.</summary>
        public int CopyExteriorDoorChain(int index, InteriorRoomRegion region, int[] destination, int offset)
        {
            if (region == null || index < 0 || index >= _doorCount) return 0;
            var edge = _doorEdges[index];
            if (!edge.Exterior || !edge.HasInside) return 0;
            return region.CopyDoorChain(edge.Storey, edge.InsideX, edge.InsideZ, destination, offset);
        }

        /// <summary>Re-reads both door flags for every opening; cached quads are untouched.</summary>
        public void RefreshDoors()
        {
            var changed = !_doorStatesInitialized;
            var active = 0;
            for (var i = 0; i < _doorCount; i++)
            {
                var open = HouseRegistry.IsDoorOpen(_houseId, i) &&
                           !HouseRegistry.IsDoorBarricaded(_houseId, i);
                if (open != _doorActive[i]) changed = true;
                _doorActive[i] = open;
                if (open) active++;
            }

            _activeDoorCount = active;
            _doorStatesInitialized = true;
            _doorStatesChanged = changed;
        }

        private void BuildDoorQuads()
        {
            if (_doorCount == 0 || _house == null || _house.Plan == null) return;

            for (var i = 0; i < _doorCount; i++)
            {
                if (!_house.TryGetDoorWorld(i, out var centre, out var outward)) continue;
                _doorQuads[i] = BuildDoorQuad(centre, outward);
                _doorEdges[i] = ResolveDoorEdge(i);
            }
        }

        /// <summary>
        /// 0.80 m clear - twice <see cref="DoorClearHalfWidthMeters" />, the measured SM_Doorway frame opening, not
        /// the builder's 1.2 m cell rule - and floor to 2.1 m (HouseWindowSightPortals.HeadMeters,
        /// HouseDoorSightRules.cs:38). The normal faces the house interior.
        /// </summary>
        private static PortalQuad BuildDoorQuad(Vector3 centre, Vector3 outward)
        {
            var x = outward.x;
            var z = outward.z;
            var lengthSquared = x * x + z * z;
            if (lengthSquared <= 1e-8f)
            {
                x = 0f;
                z = 1f;
            }
            else
            {
                var inverse = 1f / Mathf.Sqrt(lengthSquared);
                x *= inverse;
                z *= inverse;
            }

            // Along the wall = outward rotated 90 degrees in XZ.
            var alongX = -z;
            var alongZ = x;
            var half = DoorClearHalfWidthMeters;
            var top = centre.y + HouseWindowSightPortals.HeadMeters;

            var a = new Vector3(centre.x - alongX * half, centre.y, centre.z - alongZ * half);
            var b = new Vector3(centre.x + alongX * half, centre.y, centre.z + alongZ * half);
            var c = new Vector3(b.x, top, b.z);
            var d = new Vector3(a.x, top, a.z);
            var normal = new Vector3(-x, 0f, -z);
            return new PortalQuad(a, b, c, d, normal);
        }

        private PortalEdge ResolveDoorEdge(int index)
        {
            var plan = _house.Plan;
            var doors = plan?.doors;
            if (doors == null || index < 0 || index >= doors.Length) return default;

            var door = doors[index];
            var quad = _doorQuads[index];
            if (door == null || !quad.IsValid) return default;

            var local = _house.WorldToLocal(quad.Centre);
            var normalLocal = _house.WorldToLocal(quad.Centre + quad.Normal) - local;
            return BuildEdge(plan, door.storey, door.vertical, door.line, door.span, normalLocal);
        }

        /// <summary>
        /// Reads a window's plan edge back from its quad: the quad centre sits at the middle of the opening's span,
        /// so the across-wall coordinate is on a cell line (an integer) and the along-wall one is at span + 0.5.
        /// </summary>
        private PortalEdge ResolveWindowEdge(in PortalQuad quad)
        {
            var plan = _house.Plan;
            if (plan == null || !quad.IsValid) return default;

            var local = _house.WorldToLocal(quad.Centre);
            var acrossX = (local.x - plan.originLocal.x) / plan.cellSize;
            var acrossZ = (local.z - plan.originLocal.z) / plan.cellSize;
            var lineX = Mathf.RoundToInt(acrossX);
            var lineZ = Mathf.RoundToInt(acrossZ);
            var offX = Mathf.Abs(acrossX - lineX);
            var offZ = Mathf.Abs(acrossZ - lineZ);
            var storey = plan.StoreyAtLocalY(local.y);
            var normalLocal = _house.WorldToLocal(quad.Centre + quad.Normal) - local;

            if (offX <= EdgeLineTolerance && offZ > EdgeLineTolerance)
                return BuildEdge(plan, storey, true, lineX, Mathf.FloorToInt(acrossZ), normalLocal);
            if (offZ <= EdgeLineTolerance && offX > EdgeLineTolerance)
                return BuildEdge(plan, storey, false, lineZ, Mathf.FloorToInt(acrossX), normalLocal);
            return default;
        }

        /// <summary>
        /// Resolves the edge's two adjacent cells and picks the inside one: the normal faces the interior, so the
        /// occupied side it points at wins. <see cref="PortalEdge.Exterior" /> is set only for a one-sided edge.
        /// </summary>
        private static PortalEdge BuildEdge(HousePlanData plan, int storey, bool vertical, int line, int span,
            Vector3 normalLocal)
        {
            if (!plan.InStorey(storey)) return default;

            var negative = TryAdjacentCell(plan, storey, vertical, line, span, false,
                out var negativeX, out var negativeZ);
            var positive = TryAdjacentCell(plan, storey, vertical, line, span, true,
                out var positiveX, out var positiveZ);
            if (!negative && !positive) return default;

            var insidePositive = vertical ? normalLocal.x > 0f : normalLocal.z > 0f;
            if (negative && !positive) insidePositive = false;
            else if (positive && !negative) insidePositive = true;

            return new PortalEdge(storey, vertical, line, span,
                insidePositive ? positiveX : negativeX,
                insidePositive ? positiveZ : negativeZ,
                true, negative != positive);
        }

        /// <summary>Cell on the negative or positive side of an edge; false when it is outside the occupied plan.</summary>
        private static bool TryAdjacentCell(HousePlanData plan, int storey, bool vertical, int line, int span,
            bool positive, out int x, out int z)
        {
            var offset = positive ? 0 : -1;
            x = vertical ? line + offset : span;
            z = vertical ? span : line + offset;
            return plan.IsOccupied(storey, x, z);
        }

        /// <summary>A window/door opening's plan edge (storey, vertical, line, span) and the cell on its inside.</summary>
        private readonly struct PortalEdge
        {
            public readonly int Storey;
            public readonly bool Vertical;
            public readonly int Line;
            public readonly int Span;
            public readonly int InsideX;
            public readonly int InsideZ;
            public readonly bool HasInside;
            public readonly bool Exterior;

            public PortalEdge(int storey, bool vertical, int line, int span, int insideX, int insideZ,
                bool hasInside, bool exterior)
            {
                Storey = storey;
                Vertical = vertical;
                Line = line;
                Span = span;
                InsideX = insideX;
                InsideZ = insideZ;
                HasInside = hasInside;
                Exterior = exterior;
            }
        }
    }
}
