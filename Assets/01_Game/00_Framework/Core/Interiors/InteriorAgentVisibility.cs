// The house-interior implementation of IAgentVisualGate. While the focused unit stands inside a house, an
// outside agent is visible only through one of the openings reachable from the eye's cell without crossing a
// wall: a window or an exterior door. v1.2 adds the entry chain: an opening whose room was entered through
// interior doors is visible only when the eye->agent line also passes through every one of those doorway
// openings, so a window seen through an open interior door cannot be used beside the door. The eye is the
// focused unit's perception eye (not the cutaway camera, which looks over the walls); the portal set is cached
// on focus enter and the door flags are re-read once per evaluation. The room flood fill re-runs only when the
// eye's cell or a door flag changes, and it reuses preallocated buffers. A 0.3 s hysteresis keeps a fast car
// from flickering at a window edge. IsVisible allocates nothing in steady state.

using System;
using UnityEngine;
using Zombera.Visibility;

namespace Zombera.Interiors
{
    /// <summary>Portal-pyramid visibility for every agent visual kind while the player is inside one house.</summary>
    public sealed class InteriorAgentVisibility : IAgentVisualGate
    {
        /// <summary>How long a positive test keeps an agent visible after the last positive test.</summary>
        public const float HysteresisSeconds = 0.3f;

        /// <summary>Perception eye height above the focused unit's feet.</summary>
        public const float EyeHeightMeters = 1.6f;

        private const float BodySampleMeters = 1.0f;
        private const float CarSampleMeters = 0.3f;
        private const int HysteresisCapacity = 2048;
        private const int HysteresisMask = HysteresisCapacity - 1;
        private const byte EmptyKind = byte.MaxValue;
        private const int InitialPyramidCapacity = 16;

        private readonly byte[] _hysteresisKind = new byte[HysteresisCapacity];
        private readonly int[] _hysteresisId = new int[HysteresisCapacity];
        private readonly float[] _hysteresisTime = new float[HysteresisCapacity];

        private PortalPyramid[] _pyramids = new PortalPyramid[InitialPyramidCapacity];
        private int[] _chainOffset = Array.Empty<int>();
        private int[] _chainCount = Array.Empty<int>();
        private int[] _chainBuffer = Array.Empty<int>();
        private PortalPyramid[] _doorwayPyramids = Array.Empty<PortalPyramid>();
        private bool[] _doorwayBuilt = Array.Empty<bool>();
        private InteriorPortalSet _portals;
        private InteriorRoomRegion _region;
        private HouseInstance _house;
        private int _portalCount;
        private Vector3 _eye;
        private float _now;
        private bool _hasEye;

        public InteriorAgentVisibility() => ClearHysteresis();

        public int WindowCount => _portals != null ? _portals.WindowCount : 0;

        /// <summary>Doors that are open and not barricaded as of the last evaluation.</summary>
        public int DoorCount => _portals != null ? _portals.ActiveDoorCount : 0;

        public int PortalCount => _portals != null ? _portals.PortalCount : 0;

        /// <summary>Pyramids that survived the eye/side tests in the last <see cref="SetEye" />.</summary>
        internal int PyramidCount => _portalCount;

        /// <summary>Builds the per-house portal cache; called once on the Entered edge.</summary>
        public void SetHouse(int houseId, HouseInstance house)
        {
            if (house == null)
            {
                Clear();
                return;
            }

            _house = house;
            _portals = new InteriorPortalSet(houseId, house);
            _region = house.Plan != null ? new InteriorRoomRegion(house.Plan) : null;
            _portalCount = 0;
            _hasEye = false;
            ClearHysteresis();
            EnsurePyramidCapacity(_portals.WindowCount + _portals.DoorCount);
            EnsureChainCapacity(_portals.WindowCount + _portals.DoorCount, _portals.DoorCount);
            EnsureDoorwayCapacity(_portals.DoorCount);
        }

        /// <summary>Drops the portal set and every hysteresis entry; called on the Exited edge.</summary>
        public void Clear()
        {
            _portals = null;
            _region = null;
            _house = null;
            _portalCount = 0;
            _hasEye = false;
            ClearHysteresis();
        }

        /// <summary>Refreshes the eye and the open-door set once per frame, before any owner asks the gate.</summary>
        public void SetEye(Vector3 eye, float time)
        {
            _eye = eye;
            _now = time;
            _hasEye = true;
            if (_portals == null)
            {
                _portalCount = 0;
                return;
            }

            _portals.RefreshDoors();
            if (_region != null && _house != null)
            {
                var localEye = _house.WorldToLocal(eye);
                _region.Refresh(localEye, _portals.DoorActiveStates, _portals.DoorStatesChanged);
            }

            BuildPyramids();
        }

        /// <inheritdoc />
        public bool IsVisible(AgentVisualKind kind, int agentId, Vector3 worldPos)
        {
            if (_portals == null || !_hasEye) return true;

            if (IsInsideHouse(worldPos))
            {
                Remember(kind, agentId);
                return true;
            }

            var sample = worldPos;
            sample.y += BodySampleMeters;
            if (IsInsideAnyPortal(sample))
            {
                Remember(kind, agentId);
                return true;
            }

            sample.y = worldPos.y + CarSampleMeters;
            if (IsInsideAnyPortal(sample))
            {
                Remember(kind, agentId);
                return true;
            }

            return IsRecentlyVisible(kind, agentId);
        }

        /// <inheritdoc />
        /// <remarks>Expires the slot instead of emptying it, so open-addressing probe chains stay intact.</remarks>
        public void Forget(AgentVisualKind kind, int agentId)
        {
            var index = Find(kind, agentId);
            if (index >= 0) _hysteresisTime[index] = float.NegativeInfinity;
        }

        private bool IsInsideHouse(Vector3 worldPos) =>
            _house != null && _house.ContainsWorld(worldPos, 0f, out _);

        private bool IsInsideAnyPortal(Vector3 sample)
        {
            for (var i = 0; i < _portalCount; i++)
            {
                if (!_pyramids[i].Contains(sample)) continue;
                if (IsThroughDoorwayChain(i, sample)) return true;
            }

            return false;
        }

        /// <summary>Cheap portal hit first, then every doorway quad of that portal's entry chain.</summary>
        private bool IsThroughDoorwayChain(int portal, Vector3 sample)
        {
            var count = _chainCount[portal];
            var offset = _chainOffset[portal];
            for (var i = 0; i < count; i++)
            {
                var door = _chainBuffer[offset + i];
                if (door < 0 || door >= _doorwayBuilt.Length || !_doorwayBuilt[door]) return false;
                if (!_doorwayPyramids[door].Contains(sample)) return false;
            }

            return true;
        }

        private void BuildPyramids()
        {
            BuildDoorwayPyramids();
            var count = 0;
            var chainUsed = 0;
            for (var i = 0; i < _portals.WindowCount; i++)
            {
                if (!_portals.IsWindowActive(i, _region)) continue;
                count = AddPortal(_portals.WindowQuad(i), count, ref chainUsed, i, false);
            }

            for (var i = 0; i < _portals.DoorCount; i++)
            {
                if (!_portals.IsDoorActive(i, _region)) continue;
                count = AddPortal(_portals.DoorQuad(i), count, ref chainUsed, i, true);
            }

            _portalCount = count;
        }

        /// <summary>One eye->opening pyramid per interior doorway on the eye's storey; rebuilt with the eye.</summary>
        private void BuildDoorwayPyramids()
        {
            var storey = _region != null ? _region.Storey : -1;
            for (var i = 0; i < _doorwayBuilt.Length; i++)
            {
                _doorwayBuilt[i] = false;
                if (_portals.DoorStorey(i) != storey || !_portals.IsInteriorDoor(i)) continue;

                var quad = _portals.DoorQuad(i);
                if (!quad.IsValid) continue;
                // An interior doorway is two-sided: face the quad at the eye so the beyond-plane test works.
                if (Vector3.Dot(quad.Normal, _eye - quad.A) <= 0f) quad = quad.FlippedNormal();
                if (!PortalPyramid.TryBuild(quad, _eye, out var pyramid)) continue;
                _doorwayPyramids[i] = pyramid;
                _doorwayBuilt[i] = true;
            }
        }

        private int AddPortal(in PortalQuad quad, int count, ref int chainUsed, int index, bool doorPortal)
        {
            if (!PortalPyramid.TryBuild(quad, _eye, out var pyramid)) return count;

            _pyramids[count] = pyramid;
            _chainOffset[count] = chainUsed;
            var chain = doorPortal
                ? _portals.CopyExteriorDoorChain(index, _region, _chainBuffer, chainUsed)
                : _portals.CopyWindowDoorChain(index, _region, _chainBuffer, chainUsed);
            _chainCount[count] = chain;
            chainUsed += chain;
            return count + 1;
        }

        private void EnsurePyramidCapacity(int needed)
        {
            if (needed <= _pyramids.Length) return;

            var capacity = _pyramids.Length;
            while (capacity < needed) capacity *= 2;
            _pyramids = new PortalPyramid[capacity];
        }

        /// <summary>Reserves the per-portal chain offset/count and one buffer slot per portal per plan door.</summary>
        private void EnsureChainCapacity(int portalCapacity, int doorCount)
        {
            if (portalCapacity <= 0) portalCapacity = 1;
            if (_chainOffset.Length < portalCapacity)
            {
                _chainOffset = new int[portalCapacity];
                _chainCount = new int[portalCapacity];
            }

            var bufferCapacity = doorCount > 0 ? portalCapacity * doorCount : 0;
            if (bufferCapacity > _chainBuffer.Length) _chainBuffer = new int[bufferCapacity];
        }

        private void EnsureDoorwayCapacity(int doorCount)
        {
            if (doorCount <= _doorwayBuilt.Length) return;

            _doorwayPyramids = new PortalPyramid[doorCount];
            _doorwayBuilt = new bool[doorCount];
        }

        private void Remember(AgentVisualKind kind, int agentId)
        {
            var start = Hash(kind, agentId);
            for (var probe = 0; probe < HysteresisCapacity; probe++)
            {
                var index = (start + probe) & HysteresisMask;
                var slotKind = _hysteresisKind[index];
                if (slotKind == EmptyKind || IsSameAgent(slotKind, index, kind, agentId) ||
                    _now - _hysteresisTime[index] > HysteresisSeconds)
                {
                    _hysteresisKind[index] = (byte)kind;
                    _hysteresisId[index] = agentId;
                    _hysteresisTime[index] = _now;
                    return;
                }
            }
        }

        private bool IsRecentlyVisible(AgentVisualKind kind, int agentId)
        {
            var index = Find(kind, agentId);
            return index >= 0 && _now - _hysteresisTime[index] <= HysteresisSeconds;
        }

        private bool IsSameAgent(byte slotKind, int index, AgentVisualKind kind, int agentId) =>
            slotKind == (byte)kind && _hysteresisId[index] == agentId;

        private int Find(AgentVisualKind kind, int agentId)
        {
            var start = Hash(kind, agentId);
            for (var probe = 0; probe < HysteresisCapacity; probe++)
            {
                var index = (start + probe) & HysteresisMask;
                var slotKind = _hysteresisKind[index];
                if (slotKind == EmptyKind) return -1;
                if (IsSameAgent(slotKind, index, kind, agentId)) return index;
            }

            return -1;
        }

        private static int Hash(AgentVisualKind kind, int agentId)
        {
            unchecked
            {
                var hash = (uint)(agentId * 397) ^ (byte)kind;
                hash ^= hash >> 16;
                return (int)(hash & HysteresisMask);
            }
        }

        private void ClearHysteresis()
        {
            for (var i = 0; i < HysteresisCapacity; i++)
            {
                _hysteresisKind[i] = EmptyKind;
                _hysteresisId[i] = 0;
                _hysteresisTime[i] = 0f;
            }
        }
    }
}
