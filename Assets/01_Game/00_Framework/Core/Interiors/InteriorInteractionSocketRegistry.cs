// Zero-alloc runtime registry for typed interior NPC interaction sockets plus built-in geometric
// validation (prop overlaps, door clearances, tabletop overhangs) matching interior-oracles.js.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>Global runtime registry of typed interior interaction sockets across loaded buildings.</summary>
    public static class InteriorInteractionSocketRegistry
    {
        private static readonly List<InteriorInteractionSocket> AllSockets = new(256);
        private static readonly Dictionary<string, InteriorInteractionSocket> ById = new(256, StringComparer.Ordinal);
        private static readonly HashSet<int> RegisteredBuildings = new();

        public static int TotalSocketCount => AllSockets.Count;
        public static int RegisteredBuildingCount => RegisteredBuildings.Count;

        public static int ClaimedSocketCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < AllSockets.Count; i++)
                    if (AllSockets[i].IsClaimed) count++;
                return count;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void Clear()
        {
            AllSockets.Clear();
            ById.Clear();
            RegisteredBuildings.Clear();
        }

        public static void RegisterBuilding(int buildingInstanceId, IReadOnlyList<InteriorInteractionSocket> sockets)
        {
            UnregisterBuilding(buildingInstanceId);
            if (sockets == null || sockets.Count == 0) return;

            RegisteredBuildings.Add(buildingInstanceId);
            for (var i = 0; i < sockets.Count; i++)
            {
                var s = sockets[i];
                if (s == null || string.IsNullOrEmpty(s.SocketId)) continue;
                s.BuildingInstanceId = buildingInstanceId;
                AllSockets.Add(s);
                ById[s.SocketId] = s;
            }
        }

        public static void UnregisterBuilding(int buildingInstanceId)
        {
            if (!RegisteredBuildings.Remove(buildingInstanceId)) return;
            for (var i = AllSockets.Count - 1; i >= 0; i--)
            {
                var s = AllSockets[i];
                if (s.BuildingInstanceId != buildingInstanceId) continue;
                ById.Remove(s.SocketId);
                var last = AllSockets.Count - 1;
                AllSockets[i] = AllSockets[last];
                AllSockets.RemoveAt(last);
            }
        }

        /// <summary>Zero-alloc nearest-socket claim filtered by socket type, distance, floor, and optional building.</summary>
        public static bool TryClaimNearestSocket(
            Vector3 worldPos,
            InteriorSocketType socketType,
            int agentId,
            float maxDistance,
            out InteriorInteractionSocket claimed,
            int floorFilter = -1,
            int buildingInstanceId = 0)
        {
            claimed = null;
            if (agentId == 0 || maxDistance <= 0f) return false;
            var bestSq = maxDistance * maxDistance;
            InteriorInteractionSocket best = null;

            for (var i = 0; i < AllSockets.Count; i++)
            {
                var s = AllSockets[i];
                if (!MatchesQuery(s, socketType, floorFilter, buildingInstanceId, agentId)) continue;
                var sq = (s.Position - worldPos).sqrMagnitude;
                if (sq >= bestSq) continue;
                bestSq = sq;
                best = s;
            }

            if (best == null) return false;
            best.ClaimedByAgentId = agentId;
            claimed = best;
            return true;
        }

        public static bool ReleaseSocket(string socketId, int agentId = 0)
        {
            if (string.IsNullOrEmpty(socketId) || !ById.TryGetValue(socketId, out var socket)) return false;
            if (agentId != 0 && socket.ClaimedByAgentId != agentId) return false;
            socket.ClaimedByAgentId = 0;
            return true;
        }

        public static int ReleaseAllForAgent(int agentId)
        {
            if (agentId == 0) return 0;
            var released = 0;
            for (var i = 0; i < AllSockets.Count; i++)
            {
                if (AllSockets[i].ClaimedByAgentId != agentId) continue;
                AllSockets[i].ClaimedByAgentId = 0;
                released++;
            }

            return released;
        }

        public static int GetSocketsInBuilding(
            int buildingInstanceId,
            List<InteriorInteractionSocket> buffer,
            InteriorSocketType filter = InteriorSocketType.Unknown)
        {
            if (buffer == null) return 0;
            buffer.Clear();
            for (var i = 0; i < AllSockets.Count; i++)
            {
                var s = AllSockets[i];
                if (s.BuildingInstanceId != buildingInstanceId) continue;
                if (filter != InteriorSocketType.Unknown && s.SocketType != filter) continue;
                buffer.Add(s);
            }

            return buffer.Count;
        }

        private static bool MatchesQuery(
            InteriorInteractionSocket s,
            InteriorSocketType socketType,
            int floorFilter,
            int buildingInstanceId,
            int agentId)
        {
            if (s.IsClaimed && s.ClaimedByAgentId != agentId) return false;
            if (socketType != InteriorSocketType.Unknown && s.SocketType != socketType) return false;
            if (floorFilter >= 0 && s.FloorLevel != floorFilter) return false;
            if (buildingInstanceId != 0 && s.BuildingInstanceId != buildingInstanceId) return false;
            return true;
        }
    }

    /// <summary>Built-in geometric oracle checks matching scripts/orch/world-viewer/interior-lab/interior-oracles.js.</summary>
    public static class InteriorLayoutValidator
    {
        private const float OverlapTolerance = 0.03f;
        private const float DoorTolerance = 0.04f;
        private const float OverhangTolerance = 0.04f;

        public static int Validate(
            IReadOnlyList<InteriorResolvedProp> props,
            IReadOnlyList<InteriorDoorExclusion> doorExclusions,
            List<InteriorLayoutViolation> outViolations)
        {
            if (props == null || outViolations == null) return 0;
            var startCount = outViolations.Count;
            var byId = BuildPropLookup(props);

            CheckTabletopOverhangs(props, byId, outViolations);
            CheckDoorClearances(props, doorExclusions, outViolations);
            CheckPropOverlaps(props, outViolations);
            return outViolations.Count - startCount;
        }

        private static Dictionary<string, InteriorResolvedProp> BuildPropLookup(IReadOnlyList<InteriorResolvedProp> props)
        {
            var byId = new Dictionary<string, InteriorResolvedProp>(props.Count, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < props.Count; i++) byId[props[i].Id] = props[i];
            return byId;
        }

        private static void CheckTabletopOverhangs(
            IReadOnlyList<InteriorResolvedProp> props,
            Dictionary<string, InteriorResolvedProp> byId,
            List<InteriorLayoutViolation> violations)
        {
            for (var i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (string.IsNullOrEmpty(p.ParentId) || !byId.TryGetValue(p.ParentId, out var host)) continue;
                var over = Mathf.Max(
                    Mathf.Max(host.LocalBoundsXZ.MinX - p.LocalBoundsXZ.MinX, p.LocalBoundsXZ.MaxX - host.LocalBoundsXZ.MaxX),
                    Mathf.Max(host.LocalBoundsXZ.MinZ - p.LocalBoundsXZ.MinZ, p.LocalBoundsXZ.MaxZ - host.LocalBoundsXZ.MaxZ));
                if (over > OverhangTolerance)
                {
                    violations.Add(new InteriorLayoutViolation
                    {
                        Kind = InteriorViolationKind.TabletopOverhang,
                        PropId = p.Id,
                        OtherId = host.Id,
                        Magnitude = over
                    });
                }
            }
        }

        private static void CheckDoorClearances(
            IReadOnlyList<InteriorResolvedProp> props,
            IReadOnlyList<InteriorDoorExclusion> doorExclusions,
            List<InteriorLayoutViolation> violations)
        {
            if (doorExclusions == null || doorExclusions.Count == 0) return;
            for (var i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (!IsSolidFloorProp(p)) continue;
                for (var j = 0; j < doorExclusions.Count; j++)
                {
                    var ex = doorExclusions[j];
                    if (ex.FloorLevel != p.FloorLevel) continue;
                    var ox = Mathf.Min(p.LocalBoundsXZ.MaxX, ex.BoundsXZ.MaxX) - Mathf.Max(p.LocalBoundsXZ.MinX, ex.BoundsXZ.MinX);
                    var oz = Mathf.Min(p.LocalBoundsXZ.MaxZ, ex.BoundsXZ.MaxZ) - Mathf.Max(p.LocalBoundsXZ.MinZ, ex.BoundsXZ.MinZ);
                    if (ox > DoorTolerance && oz > DoorTolerance)
                    {
                        violations.Add(new InteriorLayoutViolation
                        {
                            Kind = InteriorViolationKind.DoorClearance,
                            PropId = p.Id,
                            OtherId = ex.Label ?? "door",
                            Magnitude = Mathf.Min(ox, oz)
                        });
                        break;
                    }
                }
            }
        }

        private static void CheckPropOverlaps(IReadOnlyList<InteriorResolvedProp> props, List<InteriorLayoutViolation> violations)
        {
            for (var i = 0; i < props.Count; i++)
            {
                var a = props[i];
                if (!IsSolidFloorProp(a)) continue;
                for (var j = i + 1; j < props.Count; j++)
                {
                    var b = props[j];
                    if (!IsSolidFloorProp(b) || a.FloorLevel != b.FloorLevel) continue;
                    var ox = Mathf.Min(a.LocalBoundsXZ.MaxX, b.LocalBoundsXZ.MaxX) - Mathf.Max(a.LocalBoundsXZ.MinX, b.LocalBoundsXZ.MinX);
                    var oz = Mathf.Min(a.LocalBoundsXZ.MaxZ, b.LocalBoundsXZ.MaxZ) - Mathf.Max(a.LocalBoundsXZ.MinZ, b.LocalBoundsXZ.MinZ);
                    if (ox > OverlapTolerance && oz > OverlapTolerance)
                    {
                        violations.Add(new InteriorLayoutViolation
                        {
                            Kind = InteriorViolationKind.PropOverlap,
                            PropId = a.Id,
                            OtherId = b.Id,
                            Magnitude = Mathf.Min(ox, oz)
                        });
                    }
                }
            }
        }

        private static bool IsSolidFloorProp(InteriorResolvedProp p) =>
            string.IsNullOrEmpty(p.ParentId) && !string.Equals(p.Role, "rug", StringComparison.OrdinalIgnoreCase);
    }
}
