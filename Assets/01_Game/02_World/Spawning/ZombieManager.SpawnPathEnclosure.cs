// Accept a PARTIAL zombie spawn path when it ends at the house that contains the target.
//
// MEASURED REASON. A closed ground-floor door is a carving NavMeshObstacle with no off-mesh link
// (HouseDoorRuntime.Links.cs: "Closed doors keep their persistent obstacle and own no link"), so a closed house
// is a sealed NavMesh island. The player spawns inside their home bedroom, so every outdoor spawn candidate gets
// PathPartial from NavMesh.CalculatePath and each wave logged "path=3 ... spawned=0" - no zombie ever spawned
// while the player was indoors. The door design is correct and stays unchanged; this file only teaches the
// spawn validator that "the path stops at the house the player is in" is a reachable target.
//
// The decision is delegated to SpawnPathEnclosureRules (pure, no UnityEngine.AI) so the rotated-footprint case is
// unit-testable offline. The hot path is unchanged: one status read, one house lookup and one corner buffer per
// rejected candidate, with no per-call allocation.

#region

using UnityEngine;
using UnityEngine.AI;
using Zombera.AI;
using Zombera.Debugging;
using Zombera.Debugging.DebugLogging;
using Zombera.Interiors;

#endregion

namespace Zombera.Systems
{
    public sealed partial class ZombieManager
    {
        /// <summary>
        ///     Corner capacity for one spawn path. A path longer than this is rejected rather than trusted:
        ///     <see cref="NavMeshPath.GetCornersNonAlloc" /> reports how many corners it WROTE, not whether the
        ///     buffer was large enough, so a full buffer means the last corner may be missing.
        /// </summary>
        private const int EnclosedPathCornerCapacity = 64;

        /// <summary>
        ///     How far outside a house's footprint the last corner of a partial path may stop and still count as
        ///     ending at that house. The corner sits on the NavMesh outside the walls (agent-radius erosion plus
        ///     the closed door's carve), so a small slack absorbs the threshold offset.
        /// </summary>
        [Tooltip("Margin beyond a house footprint, in metres, that accepts a partial zombie spawn path ending at that house.")]
        [SerializeField] private float _zombieSpawnEnclosedTargetMarginMeters = 2f;

        /// <summary>Reused by every corner read; the spawn loop must not allocate per candidate.</summary>
        private readonly Vector3[] _spawnPathCorners = new Vector3[EnclosedPathCornerCapacity];

        /// <summary>One acceptance line per session; a sealed house would otherwise log it on every wave.</summary>
        private bool _loggedEnclosedSpawnAcceptance;

        /// <summary>
        ///     NavMesh path acceptance: a complete path keeps the old contract, and a partial one is accepted only
        ///     when the target is sealed inside a registered house and the path stops at that same house.
        /// </summary>
        private bool IsSpawnPathAcceptable(NavMeshPath path, Vector3 target)
        {
            if (path == null) return false;

            var status = path.status;
            var complete = status == NavMeshPathStatus.PathComplete;
            var partial = status == NavMeshPathStatus.PathPartial;

            HouseHandle house = default;
            var targetInHouse = false;
            var lastCornerInFootprint = false;

            if (partial)
            {
                // Any owner, not only the player's home: a squad member can be sealed in another house.
                targetInHouse = HouseRegistry.TryGetHouseAt(target, out house);

                lastCornerInFootprint = targetInHouse
                    && TryResolveLastPathCorner(path, out var lastCorner)
                    && IsLastCornerAtHouse(house, lastCorner, _zombieSpawnEnclosedTargetMarginMeters);
            }

            var accepted = SpawnPathEnclosureRules.IsAcceptable(
                complete, partial, targetInHouse, lastCornerInFootprint);

            if (accepted && partial) LogEnclosedSpawnAcceptedOnce(house.Id);

            return accepted;
        }

        /// <summary>Reads the path's final corner into the reused buffer; false when it cannot be trusted.</summary>
        private bool TryResolveLastPathCorner(NavMeshPath path, out Vector3 lastCorner)
        {
            lastCorner = default;

            var cornerCount = path.GetCornersNonAlloc(_spawnPathCorners);
            if (cornerCount <= 0) return false;

            // No truncation flag exists: a buffer that filled up may not hold the real last corner.
            if (cornerCount >= _spawnPathCorners.Length) return false;

            lastCorner = _spawnPathCorners[cornerCount - 1];
            return true;
        }

        /// <summary>
        ///     True when the path's last corner is inside the house's footprint grown by
        ///     <paramref name="margin" /> metres, tested in the house's own frame so a rotated house is exact.
        /// </summary>
        private static bool IsLastCornerAtHouse(HouseHandle house, Vector3 lastCorner, float margin)
        {
            if (!house.IsValid) return false;

            if (TryResolvePlanFootprint(house.Instance, out var centre, out var halfExtents, out var yawDegrees))
                return SpawnPathEnclosureRules.ContainsInFootprint(
                    lastCorner, centre, halfExtents, yawDegrees, margin);

            // A proxy house has no baked plan, so its world AABB is the only footprint available: reuse the
            // existing bounds-plus-margin test rather than keep a second copy of that math here.
            return HomeSpawnExclusion.IsWithinExpandedBounds(house.WorldBounds, lastCorner, margin);
        }

        /// <summary>
        ///     Resolves a house's plan footprint as an XZ centre, half extents and yaw. False when the house has no
        ///     usable plan and the caller must fall back to <see cref="HouseHandle.WorldBounds" />.
        /// </summary>
        private static bool TryResolvePlanFootprint(HouseInstance instance, out Vector2 centre,
            out Vector2 halfExtents, out float yawDegrees)
        {
            centre = default;
            halfExtents = default;
            yawDegrees = 0f;

            if (instance == null) return false;

            var plan = instance.Plan;
            if (plan == null || plan.width <= 0 || plan.depth <= 0 || plan.cellSize <= 0f) return false;

            var halfWidth = plan.width * plan.cellSize * 0.5f;
            var halfDepth = plan.depth * plan.cellSize * 0.5f;

            // Plan space is the building root's local space, so the grid centre goes through the house's own
            // local-to-world transform. Houses are placed by yaw only, which is why a yaw is enough here.
            var localCentre = new Vector3(plan.originLocal.x + halfWidth, 0f, plan.originLocal.z + halfDepth);
            var worldCentre = instance.LocalToWorld(localCentre);

            centre = new Vector2(worldCentre.x, worldCentre.z);
            halfExtents = new Vector2(halfWidth, halfDepth);
            yawDegrees = instance.Rotation.eulerAngles.y;
            return true;
        }

        private void LogEnclosedSpawnAcceptedOnce(int houseId)
        {
            if (_loggedEnclosedSpawnAcceptance) return;

            _loggedEnclosedSpawnAcceptance = true;
            DebugLogger.Log(LogCategory.World,
                "[ZombieManager] accepted a partial spawn path ending at house " + houseId
                + " (target enclosed by closed doors); further logs suppressed.",
                this);
        }
    }
}
