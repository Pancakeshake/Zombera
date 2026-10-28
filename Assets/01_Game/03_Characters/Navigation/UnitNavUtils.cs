using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Core;
using Zombera.Debugging;
using Zombera.Systems;

namespace Zombera.Characters
{
    /// <summary>
    /// Shared utility for NavMesh-safe placement and sampling.
    /// Ensures units are grounded and agents are correctly synchronized.
    /// </summary>
    public static class UnitNavUtils
    {
        public const int WalkableAreaMask = 1;

        public static readonly float[] DefaultPlacementTiers = { 2f, 6f, 15f };

        public const float DefaultMaxVerticalDeltaFromReference = 2.5f;

        /// <summary>
        ///     Resolves a terrain-ground reference Y at XZ, even when the unit is floating far above walkable ground.
        /// </summary>
        public static bool TryResolveGroundReferenceY(Vector3 worldPosition, out float referenceY)
        {
            var profile = MovementGroundingSettings.Active;
            if (profile.TryResolveGroundReferenceY(worldPosition, out referenceY))
                return true;

            referenceY = worldPosition.y;
            return false;
        }

        /// <summary>
        ///     Samples NavMesh near an origin but rejects hits that diverge too far vertically from referenceY.
        ///     Prevents snapping to floating or stacked NavMesh above/below the intended ground plane.
        /// </summary>
        public static bool TrySampleTieredNearReferenceY(
            Vector3 origin,
            float referenceY,
            out Vector3 result,
            float maxVerticalDelta = DefaultMaxVerticalDeltaFromReference,
            float[] tiers = null,
            int areaMask = WalkableAreaMask)
        {
            tiers ??= DefaultPlacementTiers;

            if (NavMesh.SamplePosition(origin, out var hit, 2f, WalkableAreaMask)
                && IsVerticalDeltaAcceptable(hit.position.y, referenceY, maxVerticalDelta))
            {
                result = hit.position;
                return true;
            }

            foreach (var radius in tiers)
            {
                // The probe above already asked WalkableAreaMask at exactly 2 m; repeating it is the same query.
                if (areaMask == WalkableAreaMask && Mathf.Approximately(radius, 2f)) continue;

                if (!NavMesh.SamplePosition(origin, out hit, radius, areaMask)) continue;
                if (!IsVerticalDeltaAcceptable(hit.position.y, referenceY, maxVerticalDelta)) continue;

                result = hit.position;
                return true;
            }

            result = origin;
            return false;
        }

        public static bool IsVerticalDeltaAcceptable(float sampleY, float referenceY, float maxVerticalDelta)
        {
            return Mathf.Abs(sampleY - referenceY) <= Mathf.Max(0.05f, maxVerticalDelta);
        }

        /// <summary>
        /// Strict local NavMesh readiness: sample must succeed within a tight radius and lie near ground height.
        /// </summary>
        /// <remarks>
        ///     THE TOLERANCE HAS TO COVER THE LIFT IT IS MEASURED FROM.
        ///     <para>
        ///         The query origin is deliberately raised by <c>NavSampleUpOffset</c> so the sample finds the ground
        ///         UNDER a unit rather than the inside of a hill, and <c>NavMeshHit.distance</c> is measured from
        ///         that RAISED point. For a unit standing on flat ground the reported distance is therefore at least
        ///         the lift, never less.
        ///     </para>
        ///     <para>
        ///         With the shipped profile (<c>navSampleUpMeters = 2</c>) and this method's default tolerance
        ///         (1.5 m) the comparison was unsatisfiable by construction - 2.0 &gt; 1.5 for every grounded unit on
        ///         any terrain, at any position, in any world. Both callers read that permanent false as "the NavMesh
        ///         is not ready yet":
        ///     </para>
        ///     <list type="bullet">
        ///         <item>
        ///             <c>WorldManager.IsNavMeshStageReady</c> - the spawn-dependency navmesh stage waited out its
        ///             whole target (measured: "Ordered spawn stage skipped: 'navmesh' after 20.03s") while the
        ///             world was demonstrably ready; the relaxed <c>TryHasNearbyNavMesh</c> returned TRUE at the
        ///             same position in the same frame, which is exactly the 2.0-between-1.5-and-2.5 boundary this
        ///             predicts.
        ///         </item>
        ///         <item>
        ///             <c>UnitController.IsLocalNavMeshReadyForAgentBinding</c> - agents were never bound, so units
        ///             fell back to transform movement ("MoveTo: agent not on NavMesh ... using transform fallback
        ///             movement") even though the spawn had been snapped onto the NavMesh.
        ///         </item>
        ///     </list>
        ///     <para>
        ///         Adding the lift to the requested slack is what the number always meant: it is now the allowance
        ///         measured FROM THE UNIT'S FEET. It cannot mask a missing bake - a world with no NavMesh under the
        ///         unit still fails <c>NavMesh.SamplePosition</c> outright and returns false.
        ///     </para>
        /// </remarks>
        public static bool IsNavMeshReadyAt(
            Vector3 worldPosition,
            float sampleRadius = 4f,
            float maxSampleDistance = 1.5f,
            float maxVerticalDelta = 2f,
            int areaMask = WalkableAreaMask)
        {
            if (!IsFiniteVector3(worldPosition)) return false;

            var profile = MovementGroundingSettings.Active;
            var allowedDistance = Mathf.Max(0f, maxSampleDistance) + Mathf.Max(0f, profile.NavSampleUpOffset);
            var sampleOrigin = new Vector3(worldPosition.x, worldPosition.y + profile.NavSampleUpOffset, worldPosition.z);

            if (!profile.PreferTerrainHeightOverNavMeshAt(worldPosition))
            {
                if (!NavMesh.SamplePosition(sampleOrigin, out var directHit, sampleRadius, areaMask)
                    && !NavMesh.SamplePosition(sampleOrigin, out directHit, sampleRadius, NavMesh.AllAreas))
                    return false;

                return directHit.distance <= allowedDistance;
            }

            TryResolveGroundReferenceY(worldPosition, out var referenceY);

            sampleOrigin = new Vector3(worldPosition.x, referenceY + profile.NavSampleUpOffset, worldPosition.z);
            if (!NavMesh.SamplePosition(sampleOrigin, out var hit, sampleRadius, areaMask)
                && !NavMesh.SamplePosition(sampleOrigin, out hit, sampleRadius, NavMesh.AllAreas))
                return false;

            if (hit.distance > allowedDistance) return false;

            return IsVerticalDeltaAcceptable(hit.position.y, referenceY, maxVerticalDelta);
        }

        /// <summary>
        /// Legacy broad check used when streaming service is unavailable.
        /// </summary>
        public static bool TryHasNearbyNavMesh(Vector3 origin)
        {
            return IsNavMeshReadyAt(origin, 6f, 2.5f, 4f, WalkableAreaMask)
                   || IsNavMeshReadyAt(origin, 8f, 3f, 6f, NavMesh.AllAreas);
        }

        /// <summary>
        /// Attempts to find a valid NavMesh point near the origin using tiered search radii.
        /// </summary>
        public static bool TrySampleTiered(Vector3 origin, out Vector3 result, float[] tiers = null, int areaMask = NavMesh.AllAreas)
        {
            tiers ??= DefaultPlacementTiers;

            if (NavMesh.SamplePosition(origin, out var walkHit, 2f, WalkableAreaMask))
            {
                result = walkHit.position;
                return true;
            }

            foreach (var radius in tiers)
            {
                // Same 2 m / WalkableAreaMask query as the probe above; only repeat it for a different mask.
                if (areaMask == WalkableAreaMask && Mathf.Approximately(radius, 2f)) continue;

                if (NavMesh.SamplePosition(origin, out var hit, radius, areaMask))
                {
                    result = hit.position;
                    return true;
                }
            }

            result = origin;
            return false;
        }

        /// <summary>
        /// Forcefully places a unit on the NavMesh. Handles the agent enable/warp cycle.
        /// Returns true only when the agent ends on the NavMesh.
        /// </summary>
        public static bool PlaceUnitOnNavMesh(
            GameObject unit,
            Vector3 targetPosition,
            float sampleRadius = 5f,
            bool allowWideFallback = true)
        {
            if (unit == null) return false;

            var agent = unit.GetComponent<NavMeshAgent>();
            var controller = unit.GetComponent<UnitController>();

            // A pooled clone is inactive until its spawner activates it; enabling/Warping its agent now
            // creates nothing, then activation loads it against a NavMesh that does not exist yet.
            if (!RuntimeNavMeshReadiness.Ready && !unit.activeInHierarchy)
            {
                if (agent != null && agent.enabled) agent.enabled = false;
                controller?.LogGroundingState("PlaceUnitOnNavMesh.HeldInactive");
                return false;
            }

            // An ACTIVE unit (squad/player placed through the transform fallback) would otherwise enable its
            // agent and Warp against a NavMesh that does not exist yet, which is the "Failed to create agent"
            // warning. Hold it only when no local/baked NavMesh is reachable, so normal scenes still place.
            if (TryHoldForMissingRuntimeNavMesh(unit, agent, controller, targetPosition, sampleRadius, allowWideFallback))
                return false;

            if (controller != null)
            {
                controller.Stop();
                controller.LogGroundingState("PlaceUnitOnNavMesh.Start");
            }

            var profile = MovementGroundingSettings.Active;
            var preferTerrain = profile.PreferTerrainHeightOverNavMeshAt(targetPosition);

            Vector3 navPos;
            bool hasNavSample;
            using (PerfTrace.Measure("Unit: hold place sample navmesh", unit, log: false))
            {
                if (preferTerrain)
                {
                    TryResolveGroundReferenceY(targetPosition, out var groundReferenceY);

                    var sampleOrigin = new Vector3(
                        targetPosition.x,
                        groundReferenceY + profile.NavSampleUpOffset,
                        targetPosition.z);

                    hasNavSample = TrySampleTieredNearReferenceY(
                        sampleOrigin,
                        groundReferenceY,
                        out navPos,
                        profile.MaxNavMeshVerticalDeltaFromGround,
                        profile.NavSampleRadii);
                }
                else
                {
                    var sampleOrigin = new Vector3(
                        targetPosition.x,
                        targetPosition.y + profile.NavSampleUpOffset,
                        targetPosition.z);

                    hasNavSample = TrySampleTiered(
                        sampleOrigin,
                        out navPos,
                        profile.NavSampleRadii,
                        WalkableAreaMask);
                }
            }

            if (!hasNavSample)
            {
                if (preferTerrain
                    && profile.TryResolveGroundReferenceY(targetPosition, out var groundedY)
                    && groundedY <= targetPosition.y + 0.05f)
                {
                    unit.transform.position = new Vector3(targetPosition.x, groundedY, targetPosition.z);
                }

                if (agent != null && agent.enabled) agent.enabled = false;

                controller?.LogGroundingState("PlaceUnitOnNavMesh.NoNavMeshSample");
                return false;
            }

            using (PerfTrace.Measure("Unit: hold place disable agent", unit, log: false))
                if (agent != null && agent.enabled) agent.enabled = false;

            if (preferTerrain
                && profile.TryProjectGround(navPos, out var footPoint))
                navPos = profile.BlendNavMeshWithTerrain(navPos, footPoint);

            unit.transform.position = navPos;

            if (agent == null)
            {
                controller?.LogGroundingState("PlaceUnitOnNavMesh.Complete.NoAgent");
                return true;
            }

            bool verified;
            using (PerfTrace.Measure("Unit: hold place verify navmesh", unit, log: false))
                verified = IsNavMeshReadyAt(navPos, Mathf.Max(sampleRadius, 4f), 2f, 4f);

            if (!verified)
            {
                agent.enabled = false;
                controller?.LogGroundingState("PlaceUnitOnNavMesh.NavNotReadyAtSample");
                return false;
            }

            using (PerfTrace.Measure("Unit: hold place enable agent", unit, log: false))
                agent.enabled = true;

            if (!agent.enabled)
            {
                controller?.LogGroundingState("PlaceUnitOnNavMesh.AgentEnableFailed");
                return false;
            }

            using (PerfTrace.Measure("Unit: hold place warp agent", unit, log: false))
            {
                agent.Warp(navPos);
                agent.nextPosition = navPos;
                agent.velocity = Vector3.zero;
            }

            if (agent.isOnNavMesh)
            {
                agent.isStopped = true;
                agent.ResetPath();
            }
            else
            {
                agent.enabled = false;
                controller?.LogGroundingState("PlaceUnitOnNavMesh.WarpFailed");
                return false;
            }

            controller?.LogGroundingState("PlaceUnitOnNavMesh.Complete");
            return true;
        }

        /// <summary>
        ///     Instance ids of units already waiting on <see cref="RunWhenRuntimeNavMeshReady" />; an id is
        ///     removed when its hold runs, so a unit can be held again by a later session.
        /// </summary>
        private static readonly HashSet<int> s_heldForRuntimeNavMesh = new();

        /// <summary>
        ///     Returns true when placement must stop because the runtime NavMesh is not ready and no local or
        ///     baked NavMesh is reachable at <paramref name="targetPosition" />. Leaves the agent disabled and
        ///     the transform on the requested position (ground-projected when possible) while it waits.
        /// </summary>
        private static bool TryHoldForMissingRuntimeNavMesh(
            GameObject unit,
            NavMeshAgent agent,
            UnitController controller,
            Vector3 targetPosition,
            float sampleRadius,
            bool allowWideFallback)
        {
            if (RuntimeNavMeshReadiness.Ready) return false;

            // Inactive clones are covered by the existing early return; only active units need the hold.
            if (!unit.activeInHierarchy) return false;

            var maxSearchRadius = ResolveMaxSearchRadius(sampleRadius, allowWideFallback);
            if (NavMesh.SamplePosition(targetPosition, out _, maxSearchRadius, NavMesh.AllAreas)) return false;

            if (agent != null && agent.enabled) agent.enabled = false;

            unit.transform.position = ResolveTransformFallbackPosition(targetPosition);
            controller?.LogGroundingState("PlaceUnitOnNavMesh.HeldNoNavMesh");
            SchedulePlacementWhenRuntimeNavMeshReady(unit, sampleRadius);
            return true;
        }

        /// <summary>Largest radius the caller's own placement tiers search, so the hold cannot reject a hit.</summary>
        private static float ResolveMaxSearchRadius(float sampleRadius, bool allowWideFallback)
        {
            return allowWideFallback
                ? Mathf.Max(50f, sampleRadius * 3f)
                : Mathf.Max(sampleRadius * 2f, sampleRadius + 1f);
        }

        /// <summary>Requested XZ with the resolved ground Y when available, otherwise the requested position.</summary>
        private static Vector3 ResolveTransformFallbackPosition(Vector3 targetPosition)
        {
            var profile = MovementGroundingSettings.Active;
            if (profile.PreferTerrainHeightOverNavMeshAt(targetPosition)
                && profile.TryResolveGroundReferenceY(targetPosition, out var groundedY)
                && groundedY <= targetPosition.y + 0.05f)
                return new Vector3(targetPosition.x, groundedY, targetPosition.z);

            return targetPosition;
        }

        private static void SchedulePlacementWhenRuntimeNavMeshReady(GameObject unit, float sampleRadius)
        {
            var instanceId = unit.GetInstanceID();
            if (!s_heldForRuntimeNavMesh.Add(instanceId)) return;

            RunWhenRuntimeNavMeshReady(() =>
            {
                s_heldForRuntimeNavMesh.Remove(instanceId);

                // A pooled unit can be destroyed while the hold is pending; a re-parented one may be inactive.
                if (unit == null || !unit.activeInHierarchy) return;

                PlaceUnitOnNavMesh(unit, unit.transform.position, sampleRadius);
            });
        }

        /// <summary>
        ///     Disables an agent that does not belong to a <see cref="UnitController" /> while the session
        ///     NavMesh is still loading. Returns true when the caller must defer placement to
        ///     <see cref="RunWhenRuntimeNavMeshReady" />.
        /// </summary>
        public static bool HoldAgentUntilRuntimeNavMeshReady(NavMeshAgent agent)
        {
            if (agent == null) return false;
            if (agent.enabled) agent.enabled = false;
            return !RuntimeNavMeshReadiness.Ready;
        }

        /// <summary>
        ///     Runs <paramref name="place" /> once the runtime NavMesh is ready. Checks the flag before and
        ///     after subscribing, so a spawn that races the readiness edge is still placed.
        /// </summary>
        public static void RunWhenRuntimeNavMeshReady(Action place)
        {
            if (place == null) return;

            Action handler = null;
            handler = () =>
            {
                RuntimeNavMeshReadiness.ReadyChanged -= handler;
                place();
            };

            RuntimeNavMeshReadiness.ReadyChanged += handler;
            if (!RuntimeNavMeshReadiness.Ready) return;

            RuntimeNavMeshReadiness.ReadyChanged -= handler;
            place();
        }

        private static bool IsFiniteVector3(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
