// Door traversal links: one bidirectional off-mesh link per ground-floor door, owned by the runtime that
// owns that door's obstacle. The link spans the opening the tile bake eroded, so a path can cross a room
// boundary while the door is open. Closed doors keep their persistent obstacle and own no link.
//
// NavMeshLinkInstance is a struct handle: every link for a runtime lives in one reused array allocated at
// Initialize, so opening/closing a door allocates nothing. AddLink/RemoveLink are the engine API — the
// com.unity.ai.navigation NavMeshLink component would need one GameObject per link for the same result.

using UnityEngine;
using UnityEngine.AI;
using Zombera.Interiors;
using Zombera.Systems;

namespace Zombera.World.Interiors
{
    public sealed partial class HouseDoorRuntime
    {
        private static int _activeLinkCount;
        private static int _linkedHouseCount;
        private static bool _loggedLinkSummary;

        private NavMeshLinkInstance[] _links;
        private bool[] _linkSkipLogged;
        private int _linkAgentTypeId;
        private bool _hasLink;

        private void InitializeDoorLinks(int doorCount, int agentTypeId)
        {
            _links = new NavMeshLinkInstance[doorCount];
            _linkSkipLogged = new bool[doorCount];
            _linkAgentTypeId = agentTypeId;
        }

        /// <summary>Idempotent sync of one door's link to its open state; safe before any link array exists.</summary>
        private void ApplyDoorLink(int doorIndex, bool open)
        {
            if (_links == null || doorIndex < 0 || doorIndex >= _links.Length) return;

            if (!open)
            {
                RemoveDoorLink(doorIndex);
                return;
            }

            if (_links[doorIndex].valid) return;
            TryAddDoorLink(doorIndex);
        }

        private bool TryAddDoorLink(int doorIndex)
        {
            if (!TryBuildLinkData(doorIndex, out var data)) return false;

            var handle = NavMesh.AddLink(data);
            if (!handle.valid)
            {
                LogLinkSkipOnce(doorIndex, "AddLink rejected the doorway");
                return false;
            }

            _links[doorIndex] = handle;
            _activeLinkCount++;
            if (!_hasLink)
            {
                _hasLink = true;
                _linkedHouseCount++;
            }

            LogLinkSummaryOnce();
            return true;
        }

        private bool TryBuildLinkData(int doorIndex, out NavMeshLinkData data)
        {
            data = default;
            if (_instance == null || !_instance.TryGetDoorWorld(doorIndex, out var center, out var outward))
                return false;

            HouseDoorLinkRules.Endpoints(center, outward, out var start, out var end);

            var filter = new NavMeshQueryFilter
            {
                agentTypeID = _linkAgentTypeId,
                areaMask = NavMesh.AllAreas,
            };

            var startOnNavMesh = NavMesh.SamplePosition(
                start, out var startHit, HouseDoorLinkRules.SnapRadiusMeters, filter);
            var endOnNavMesh = NavMesh.SamplePosition(
                end, out var endHit, HouseDoorLinkRules.SnapRadiusMeters, filter);

            if (!HouseDoorLinkRules.ShouldLink(true, startOnNavMesh, endOnNavMesh))
            {
                var reason = startOnNavMesh ? "no NavMesh past the far side" : "no NavMesh on the near side";
                LogLinkSkipOnce(doorIndex, reason);
                return false;
            }

            var tileMeters = ResolveBakeTileMeters();
            startHit = MoveOffTileBorder(startHit, -outward.x, -outward.z, tileMeters, filter);
            endHit = MoveOffTileBorder(endHit, outward.x, outward.z, tileMeters, filter);

            data = new NavMeshLinkData
            {
                startPosition = startHit.position,
                endPosition = endHit.position,
                width = HouseDoorLinkRules.WidthMeters,
                costModifier = HouseDoorLinkRules.NeutralCostModifier,
                bidirectional = true,
                area = HouseDoorLinkRules.WalkableAreaIndex,
                agentTypeID = _linkAgentTypeId,
            };
            return true;
        }

        /// <summary>
        ///     A sampled endpoint that landed on an internal bake-tile border can be attached to the wrong tile
        ///     by the engine. Move it a little further along its own side and sample again; when the point is
        ///     not near a border, or the re-sample fails, the original hit is kept unchanged.
        /// </summary>
        private static NavMeshHit MoveOffTileBorder(
            NavMeshHit hit, float awayX, float awayZ, float tileMeters, NavMeshQueryFilter filter)
        {
            var position = hit.position;
            if (!HouseDoorLinkBorderRules.TryAdjust(position.x, position.z, awayX, awayZ,
                    tileMeters, HouseDoorLinkBorderRules.BorderToleranceMeters,
                    HouseDoorLinkBorderRules.NudgeMeters, out var x, out var z))
                return hit;

            var moved = new Vector3(x, position.y, z);
            return NavMesh.SamplePosition(moved, out var movedHit, HouseDoorLinkRules.SnapRadiusMeters, filter)
                ? movedHit
                : hit;
        }

        /// <summary>
        ///     Bake-tile side in metres from the active profile (tile voxels x voxel size). The profile is the
        ///     authority the streaming bake itself reads, so the rule cannot drift from the baked grid; the
        ///     measured default is only the guard for a missing/invalid profile.
        /// </summary>
        private static float ResolveBakeTileMeters()
        {
            var profile = MovementGroundingSettings.Active;
            if (profile == null) return HouseDoorLinkBorderRules.DefaultTileSizeMeters;

            var tileMeters = profile.NavMeshTileSize * profile.NavMeshVoxelSize;
            return tileMeters > 0f ? tileMeters : HouseDoorLinkBorderRules.DefaultTileSizeMeters;
        }

        private void RemoveDoorLink(int doorIndex)
        {
            if (_links == null || doorIndex < 0 || doorIndex >= _links.Length) return;
            if (!_links[doorIndex].valid) return;

            NavMesh.RemoveLink(_links[doorIndex]);
            _links[doorIndex] = default;
            _activeLinkCount--;

            if (_hasLink && !AnyLiveLink())
            {
                _hasLink = false;
                _linkedHouseCount--;
            }
        }

        private bool AnyLiveLink()
        {
            for (var i = 0; i < _links.Length; i++)
                if (_links[i].valid) return true;
            return false;
        }

        private void RemoveAllDoorLinks()
        {
            if (_links == null) return;
            for (var i = 0; i < _links.Length; i++) RemoveDoorLink(i);
        }

        /// <summary>Once per door, so a doorway that is genuinely off the NavMesh cannot spam the console.</summary>
        private void LogLinkSkipOnce(int doorIndex, string reason)
        {
            if (_linkSkipLogged == null || doorIndex < 0 || doorIndex >= _linkSkipLogged.Length) return;
            if (_linkSkipLogged[doorIndex]) return;

            _linkSkipLogged[doorIndex] = true;
            Debug.LogWarning(
                "[HouseDoorRuntime] door link skipped house=" + _houseId + " door=" + doorIndex +
                " reason=" + reason, this);
        }

        /// <summary>Once per session: the live grep line for door-link activation.</summary>
        private static void LogLinkSummaryOnce()
        {
            if (_loggedLinkSummary) return;
            _loggedLinkSummary = true;
            Debug.Log("[HouseDoorRuntime] door links active=" + _activeLinkCount + " houses=" + _linkedHouseCount);
        }

        private void OnDestroy()
        {
            RemoveAllDoorLinks();
        }
    }
}
