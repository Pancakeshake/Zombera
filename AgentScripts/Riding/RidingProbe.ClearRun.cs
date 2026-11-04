// R2/R2B spawn entries: find a clear 50 m run, then build either the runtime block horse or the real
// placeholder prefab there. Depends on the BlockHorse partial's builder, so run it from the merged probe
// file, never this file alone.
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Interiors;
using Zombera.Riding;
using Zombera.World.Riding;
using Zombera.World.Roads;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private const float ClearRunMinRing = 6f;
        private const float ClearRunMaxRing = 80f;
        private const int ClearRunRingCount = 19;
        private const int ClearRunDirectionCount = 16;
        private const int ClearRunHeadingCount = 8;
        private const int ClearRunBudget = ClearRunRingCount * ClearRunDirectionCount * ClearRunHeadingCount;
        private const float ClearRunAheadMeters = 50f;
        private const float ClearRunHouseStep = 2f;
        private const float ClearRunNavRadius = 1.5f;
        private const float ClearRunLeftOffset = 1.5f;
        private const float ClearRunHalfWidth = 0.45f;
        private const float ClearRunHalfLength = 1.1f;
        // Matches RideableHorse.Terrain.cs IsObstacleAhead, so a kerb the real horse clears is not a wall.
        private const float ClearRunLift = 0.35f;
        private const float ClearRunInset = 0.05f;
        private const int ClearRunHitCapacity = 32;

        // Shares the "RidingProbeHorse" prefix, so Reset (RidingProbe.cs) removes it with the block horse.
        private const string PrefabHorseName = ProbeHorseName + "_Prefab";

        private static readonly Collider[] _clearRunOverlaps = new Collider[ClearRunHitCapacity];
        private static readonly RaycastHit[] _clearRunHits = new RaycastHit[ClearRunHitCapacity];

        /// <summary>
        ///     Searches rings 6-80 m around the controlled unit, 16 directions and 8 headings per point, and
        ///     builds the block horse at the first body-clear, house-free, NavMesh-backed 50 m run. Fails fast
        ///     with the number of candidates tested rather than spawning on a roof or against a wall.
        /// </summary>
        public static string SpawnBlockHorseOnClearRun()
        {
            if (!TryLocateClearRun(out var point, out var yaw, out var tested, out var failure)) return failure;

            RemoveBlockHorses();
            var root = BuildBlockHorse(point, yaw, out var error);
            if (root == null) return "[FAIL] " + error;

            return "spawned '" + BlockHorseName + "' at " + FormatBlock(point) + ", yaw " +
                   yaw.ToString("F1") + ", " + tested + " candidate(s) tested; tack wired, root BoxCollider, " +
                   "no clips/HorseGaitPlayer";
        }

        /// <summary>
        ///     The real placeholder prefab on the same clear run the block horse uses, so the seat numbers come
        ///     from the asset that ships. Loads the prefab before the search, so a missing asset fails in
        ///     milliseconds instead of after 2,400 candidate headings.
        /// </summary>
        public static string SpawnPrefabHorseOnClearRun() => SpawnPrefabOnClearRun(PrefabPath);

        private static string SpawnPrefabOnClearRun(string prefabPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return "[FAIL] prefab missing: " + prefabPath;

            if (!TryLocateClearRun(out var point, out var yaw, out var tested, out var failure)) return failure;

            RemoveProbeHorses();
            var horse = UnityEngine.Object.Instantiate(prefab, point, Quaternion.Euler(0f, yaw, 0f));
            horse.name = PrefabHorseName;

            var rideable = horse.GetComponent<RideableHorse>();
            if (rideable == null || rideable.Saddle == null)
            {
                Destroy(horse);
                return "[FAIL] prefab has no RideableHorse or no wired Saddle: " + prefabPath;
            }

            return "spawned '" + PrefabHorseName + "' (" + prefab.name + ") at "+ FormatBlock(point) + ", yaw " +
                   yaw.ToString("F1") + ", " + tested + " candidate(s) tested; RideableHorse + Saddle wired, " +
                   "HorseGaitPlayer/HorseAudio from the prefab; press E within 2.5 m";
        }

        /// <summary>Shared search + guards for both spawn entries; the failure string is already formatted.</summary>
        private static bool TryLocateClearRun(out Vector3 point, out float yaw, out int tested, out string failure)
        {
            point = Vector3.zero;
            yaw = 0f;
            tested = 0;
            failure = null;

            if (!Application.isPlaying)
            {
                failure = "[FAIL] not in play mode";
                return false;
            }

            var actor = DirectControlRegistry.Current;
            if (actor == null)
            {
                failure = "[FAIL] no directly controlled unit";
                return false;
            }

            var tuning = HorseTuning.Default();
            if (TryFindClearRun(actor.transform.position, tuning, out point, out yaw, out tested)) return true;

            failure = "[FAIL] no clear run found (tested " + tested + ")";
            return false;
        }

        private static bool TryFindClearRun(
            Vector3 origin,
            HorseTuning tuning,
            out Vector3 point,
            out float yaw,
            out int tested)
        {
            point = origin;
            yaw = 0f;
            tested = 0;

            for (var ringIndex = 0; ringIndex < ClearRunRingCount; ringIndex++)
            {
                var radius = Mathf.Lerp(ClearRunMinRing, ClearRunMaxRing, ringIndex / (float)(ClearRunRingCount - 1));
                for (var directionIndex = 0; directionIndex < ClearRunDirectionCount; directionIndex++)
                {
                    var directionYaw = directionIndex * (360f / ClearRunDirectionCount);
                    var candidate = origin + (Quaternion.Euler(0f, directionYaw, 0f) * Vector3.forward * radius);
                    if (TryPointClearRun(candidate, tuning, ref tested, out point, out yaw)) return true;
                    if (tested >= ClearRunBudget) return false;
                }
            }

            return false;
        }

        /// <summary>Tests the eight headings at one point; the budget is charged per heading attempted.</summary>
        private static bool TryPointClearRun(
            Vector3 candidate,
            HorseTuning tuning,
            ref int tested,
            out Vector3 point,
            out float yaw)
        {
            point = candidate;
            yaw = 0f;

            for (var headingIndex = 0; headingIndex < ClearRunHeadingCount; headingIndex++)
            {
                if (tested >= ClearRunBudget) return false;

                tested++;
                var heading = headingIndex * (360f / ClearRunHeadingCount);
                if (!TryClearRunAt(candidate, heading, tuning, out var ground)) continue;

                point = ground;
                yaw = heading;
                return true;
            }

            return false;
        }

        private static bool TryClearRunAt(Vector3 candidate, float heading, HorseTuning tuning, out Vector3 ground)
        {
            ground = candidate;
            if (!TrySampleFlatGround(candidate, heading, out var centre, out var variation, out var surface,
                    out var surfaceNormal))
            {
                return false;
            }

            if (variation > BlockHorseMaxFlatness) return false;
            if (!IsGroundOrRoad(surface)) return false;
            if (Vector3.Angle(surfaceNormal, Vector3.up) > tuning.SlopeLimitDegrees) return false;

            var rotation = Quaternion.Euler(0f, heading, 0f);
            var left = centre - (rotation * Vector3.right * ClearRunLeftOffset);
            if (!NavMesh.SamplePosition(left, out _, ClearRunNavRadius, NavMesh.AllAreas)) return false;
            if (HouseRegistry.TryGetHouseAt(centre, out _)) return false;
            if (!IsSpawnVolumeClear(centre, rotation)) return false;
            if (!IsRunAheadClear(centre, rotation)) return false;
            if (!IsHouseFreeAhead(centre, rotation)) return false;

            ground = centre;
            return true;
        }

        /// <summary>Terrain, or a collider under the road network; a roof or a wall is neither.</summary>
        private static bool IsGroundOrRoad(Collider surface)
        {
            if (surface == null) return false;
            if (surface is TerrainCollider) return true;

            for (var target = surface.transform; target != null; target = target.parent)
            {
                if (IsRoadName(target.name)) return true;
            }

            return false;
        }

        private static bool IsRoadName(string name)
        {
            return name == ProceduralRoadNetworkNames.NetworkRoot
                   || name == ProceduralRoadNetworkNames.Asphalt
                   || name == ProceduralRoadNetworkNames.Junctions
                   || name == ProceduralRoadNetworkNames.Sidewalks
                   || name == ProceduralRoadNetworkNames.Footpaths
                   || name == ProceduralRoadNetworkNames.Driveways
                   || name == ProceduralRoadNetworkNames.LegacyEasyRoadsRoot;
        }

        private static bool IsSpawnVolumeClear(Vector3 ground, Quaternion rotation)
        {
            var halfExtents = new Vector3(
                ClearRunHalfWidth,
                (RideableHorse.BodyHeight * 0.5f) - ClearRunInset,
                ClearRunHalfLength);
            var centre = ground + (Vector3.up * (halfExtents.y + ClearRunLift));
            var count = Physics.OverlapBoxNonAlloc(
                centre,
                halfExtents,
                _clearRunOverlaps,
                rotation,
                ~0,
                QueryTriggerInteraction.Ignore);

            return HasNoStaticBlocker(_clearRunOverlaps, count);
        }

        private static bool IsRunAheadClear(Vector3 ground, Quaternion rotation)
        {
            var halfExtents = new Vector3(
                ClearRunHalfWidth,
                (RideableHorse.BodyHeight * 0.5f) - ClearRunInset,
                ClearRunHalfLength);
            var centre = ground + (Vector3.up * (halfExtents.y + ClearRunLift));
            var count = Physics.BoxCastNonAlloc(
                centre,
                halfExtents,
                rotation * Vector3.forward,
                _clearRunHits,
                rotation,
                ClearRunAheadMeters,
                ~0,
                QueryTriggerInteraction.Ignore);

            for (var i = 0; i < count; i++)
            {
                if (_clearRunHits[i].distance <= 0f) continue;
                if (IsStaticBlocker(_clearRunHits[i].collider)) return false;
            }

            return true;
        }

        private static bool HasNoStaticBlocker(Collider[] colliders, int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (IsStaticBlocker(colliders[i])) return false;
            }

            return true;
        }

        /// <summary>Terrain, units and dynamic bodies are not obstacles for a gallop run; static world is.</summary>
        private static bool IsStaticBlocker(Collider collider)
        {
            if (collider == null) return false;
            if (collider is TerrainCollider) return false;
            if (collider.GetComponentInParent<Unit>() != null) return false;

            var body = collider.attachedRigidbody;
            return body == null || body.isKinematic;
        }

        private static bool IsHouseFreeAhead(Vector3 ground, Quaternion rotation)
        {
            var direction = rotation * Vector3.forward;
            var steps = Mathf.FloorToInt(ClearRunAheadMeters / ClearRunHouseStep);
            for (var i = 0; i <= steps; i++)
            {
                if (HouseRegistry.TryGetHouseAt(ground + (direction * (i * ClearRunHouseStep)), out _)) return false;
            }

            return true;
        }
    }
}
