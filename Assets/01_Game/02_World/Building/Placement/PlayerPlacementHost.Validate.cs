// Per-frame ghost tick and the single validator call. Header: PlayerPlacementHost.cs.
using UnityEngine;
using Zombera.Building;

namespace Zombera.World.Placement
{
    public sealed partial class PlayerPlacementHost
    {
        /// <summary>
        /// The ghost update. Only reached from Update while build mode is active, so a closed mode does no
        /// raycast, overlap or NavMesh work at all.
        /// </summary>
        private void TickGhost()
        {
            EnsureWorldCamera();
            if (_selectedDef == null || !TryResolvePointerGroundPoint(out var groundPoint, out var groundCollider))
            {
                HideGhost();
                return;
            }

            var pose = ResolvePose(groundPoint);
            ApplyGhostPose(pose);

            var result = ValidatePose(pose, groundCollider);
            ApplyGhostTint(result.Ok);
            PublishPoseResult(pose, result);
        }

        /// <summary>The ONE place the pure pipeline runs; the host only feeds it live data and shows the result.</summary>
        private PlacementResult ValidatePose(in PiecePose pose, Collider groundCollider)
        {
            _placementWorld.SetPlacementRoot(_ghostInstance != null ? _ghostInstance.transform : null);
            _placementWorld.Bind(pose, _selectedDef.FootprintMeters.Y, groundCollider);
            return PlacementValidator.Validate(_selectedDef, _selectedTier, pose, _placementWorld, _materials);
        }

        private void PublishPoseResult(in PiecePose pose, in PlacementResult result)
        {
            _currentPose = pose;
            _hasPose = true;
            _warning = result.Warning;
            SetFailure(result.Reason);
        }
    }
}
