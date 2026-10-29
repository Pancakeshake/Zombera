#region

using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Interiors;

#endregion

namespace Zombera.Systems
{
    public struct MovementDestinationResolveRequest
    {
        public Camera Camera;
        public Vector2 PointerScreenPosition;
        public LayerMask GroundMask;
        public float RayDistance;
        public bool LogDiagnostics;
    }

    public struct MovementDestinationResolveResult
    {
        public bool Success;
        public Vector3 RequestedPoint;
        public Vector3 RayHitPoint;
        public Vector3 GroundProjectedPoint;
        public Vector3 NavMeshSampledPoint;
        public Vector3 FinalPoint;
        public string FailureReason;
    }

    /// <summary>
    ///     Shared grounding pipeline for click/command movement destinations.
    /// </summary>
    public static class MovementDestinationResolver
    {
        private const int HitBufferSize = 32;
        private const float MaxFocusSnapDistance = 1.5f;

        private static readonly RaycastHit[] _pointerHits = new RaycastHit[HitBufferSize];
        private static readonly int[] _pointerHitIds = new int[HitBufferSize];
        private static readonly float[] _pointerHitDistances = new float[HitBufferSize];

        public static MovementDestinationResolveResult LastResolveResult { get; private set; }

        public static bool TryResolveFromPointer(
            in MovementDestinationResolveRequest request,
            out Vector3 destination)
        {
            destination = default;
            var result = new MovementDestinationResolveResult();
            var profile = MovementGroundingSettings.Active;

            if (request.Camera == null)
            {
                result.FailureReason = "missing-camera";
                LastResolveResult = result;
                return false;
            }

            var mask = profile.ResolveGroundMask(request.GroundMask);
            var ray = request.Camera.ScreenPointToRay(request.PointerScreenPosition);

            if (!TryRaycastIgnoringCutaway(ray, Mathf.Max(1f, request.RayDistance), mask, out var hit))
            {
                result.FailureReason = "raycast-miss";
                LastResolveResult = result;
                return false;
            }

            result.RayHitPoint = hit.point;
            result.RequestedPoint = hit.point;

            var candidate = ResolveFocusFloor(hit.point);
            if (!TryValidateMovementPoint(candidate, profile, out destination, ref result))
            {
                LastResolveResult = result;
                return false;
            }

            result.Success = true;
            result.FinalPoint = destination;
            LastResolveResult = result;

            if (request.LogDiagnostics || profile.LogMovementDestinationResolution)
                LogResolveResult("pointer", result);

            return true;
        }

        /// <summary>
        ///     Non-alloc multi-hit raycast shared by the move destination and the command marker. Colliders the
        ///     house cutaway has hidden are skipped, so a click passes through the invisible ceiling/shell.
        /// </summary>
        public static bool TryRaycastIgnoringCutaway(Ray ray, float distance, LayerMask mask, out RaycastHit hit)
        {
            hit = default;
            var count = Physics.RaycastNonAlloc(ray, _pointerHits, Mathf.Max(1f, distance), mask,
                QueryTriggerInteraction.Ignore);
            if (count <= 0) return false;

            var limit = Mathf.Min(count, _pointerHits.Length);
            for (var i = 0; i < limit; i++)
            {
                var collider = _pointerHits[i].collider;
                _pointerHitIds[i] = collider != null ? collider.GetInstanceID() : 0;
                _pointerHitDistances[i] = _pointerHits[i].distance;
            }

            if (!HouseCutawayRaycastFilter.TrySelectNearest(_pointerHitIds, _pointerHitDistances, limit, out var index))
                return false;

            hit = _pointerHits[index];
            return true;
        }

        /// <summary>
        ///     Snaps a point over the focused house to the focus storey's floor height before NavMesh sampling,
        ///     so a click that would land on a hidden ceiling reaches the ground-floor point instead.
        /// </summary>
        private static Vector3 ResolveFocusFloor(Vector3 point)
        {
            if (!HouseCutawayRaycastFilter.TryGetFocusFloor(point.x, point.z, point.y, out var floorY))
                return point;

            var floorPoint = new Vector3(point.x, floorY, point.z);
            return NavMesh.SamplePosition(floorPoint, out var navHit, MaxFocusSnapDistance, NavMesh.AllAreas)
                ? navHit.position
                : floorPoint;
        }

        public static bool TryValidateSlotPosition(
            Vector3 candidate,
            Vector3 fallbackDestination,
            out Vector3 groundedSlot)
        {
            return TryValidateSlotPosition(candidate, fallbackDestination, out groundedSlot, MovementGroundingSettings.Active);
        }

        internal static bool TryValidateSlotPosition(
            Vector3 candidate,
            Vector3 fallbackDestination,
            out Vector3 groundedSlot,
            MovementGroundingProfile profile)
        {
            groundedSlot = candidate;
            var result = new MovementDestinationResolveResult { RequestedPoint = candidate };

            if (profile.TryResolveGroundedPoint(candidate, out groundedSlot, ref result))
                return true;

            if (profile.TryResolveGroundedPoint(fallbackDestination, out groundedSlot, ref result))
                return true;

            groundedSlot = fallbackDestination;
            return false;
        }

        public static bool TryProjectToGround(
            Vector3 position,
            LayerMask groundMask,
            out Vector3 groundPoint,
            float? upOffset = null,
            float? downDistance = null)
        {
            var profile = MovementGroundingSettings.Active;

            if (upOffset == null && downDistance == null && groundMask.value == 0)
                return profile.TryProjectGround(position, out groundPoint);

            groundPoint = position;
            var mask = profile.ResolveGroundMask(groundMask);
            var up = upOffset ?? profile.GroundProjectUpOffset;
            var down = downDistance ?? profile.GroundProjectDownDistance;
            var origin = position + Vector3.up * up;

            if (!Physics.Raycast(
                    origin,
                    Vector3.down,
                    out var hit,
                    up + down,
                    mask,
                    QueryTriggerInteraction.Ignore))
                return false;

            groundPoint = profile.ApplyFootOffset(hit.point);
            return true;
        }

        private static bool TryValidateMovementPoint(
            Vector3 candidate,
            MovementGroundingProfile profile,
            out Vector3 finalPoint,
            ref MovementDestinationResolveResult result)
        {
            return profile.TryResolveGroundedPoint(candidate, out finalPoint, ref result);
        }

        private static void LogResolveResult(string source, in MovementDestinationResolveResult result)
        {
            Debug.Log(
                $"[MovementDestinationResolver][{source}] success={result.Success} reason={result.FailureReason}\n" +
                $"  ray={result.RayHitPoint:F2} ground={result.GroundProjectedPoint:F2} nav={result.NavMeshSampledPoint:F2} final={result.FinalPoint:F2}");
        }
    }
}
