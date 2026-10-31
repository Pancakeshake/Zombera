// R3 probe entries: face a slope, face water, gallop into a wall, place a zombie on the horse, read health.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Riding;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Ocean;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private const int RingDirections = 32;
        private const float WallProbeDistance = 40f;
        private const float WallProbeHeight = 0.8f;

        private static readonly List<Unit> _probeZombies = new List<Unit>(16);

        /// <summary>Points the seated horse uphill, so W rides it into the slope limiter.</summary>
        public static string FaceSlope()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse";

            var terrain = TerrainResolver.ResolveTerrainForPosition(horse.transform.position, null);
            if (terrain == null || terrain.terrainData == null) return "[FAIL] no terrain under the horse";

            var data = terrain.terrainData;
            var origin = terrain.GetPosition();
            var size = data.size;
            var position = horse.transform.position;
            var u = Mathf.Clamp01((position.x - origin.x) / Mathf.Max(1e-4f, size.x));
            var v = Mathf.Clamp01((position.z - origin.z) / Mathf.Max(1e-4f, size.z));
            var normal = data.GetInterpolatedNormal(u, v);
            var flat = new Vector2(-normal.x, -normal.z);
            if (flat.sqrMagnitude < 1e-6f) return "[FAIL] ground here is flat; no uphill heading";

            var yaw = Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg;
            horse.FaceHeading(yaw);
            var slope = HeadingSlope.Degrees(normal.x, normal.y, normal.z, yaw);
            return "facing uphill yaw=" + yaw.ToString("F1") + " slope=" + slope.ToString("F1") + " degrees";
        }

        /// <summary>Points the seated horse at the deepest water found in a ring up to 50 m away.</summary>
        public static string FaceWater()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse";

            var query = WorldWaterQueryRegistry.ResolveActive();
            if (query == null) return "[FAIL] no active water query";

            var origin = horse.transform.position;
            var bestDepth = 0f;
            var bestDistance = 0f;
            var bestYaw = 0f;
            for (var i = 0; i < RingDirections; i++)
            {
                var degrees = (360f / RingDirections) * i;
                var radians = degrees * Mathf.Deg2Rad;
                var direction = new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians));
                for (var step = 1; step <= 5; step++)
                {
                    var distance = step * 10f;
                    if (!query.TrySample(origin + (direction * distance), out var sample)) continue;
                    if (sample.WaterDepth <= bestDepth) continue;

                    bestDepth = sample.WaterDepth;
                    bestDistance = distance;
                    bestYaw = degrees;
                }
            }

            if (bestDepth <= 0f) return "[FAIL] no water within 50 m";

            horse.FaceHeading(bestYaw);
            return "facing water depth=" + bestDepth.ToString("F2") + " m at " +
                   bestDistance.ToString("F0") + " m, yaw=" + bestYaw.ToString("F1");
        }

        /// <summary>Faces the nearest solid collider and queues four gait-ups, so the horse reaches gallop.</summary>
        public static string GallopIntoWall()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse";

            var origin = horse.transform.position + (Vector3.up * WallProbeHeight);
            var bestDistance = float.PositiveInfinity;
            var bestYaw = 0f;
            for (var i = 0; i < RingDirections; i++)
            {
                var degrees = (360f / RingDirections) * i;
                var radians = degrees * Mathf.Deg2Rad;
                var direction = new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians));
                if (!Physics.Raycast(origin, direction, out var hit, WallProbeDistance, ~0,
                        QueryTriggerInteraction.Ignore))
                {
                    continue;
                }

                if (hit.collider is TerrainCollider) continue;
                if (hit.collider.transform.IsChildOf(horse.transform)) continue;
                if (hit.collider.GetComponentInParent<Unit>() != null) continue;
                if (hit.distance >= bestDistance) continue;

                bestDistance = hit.distance;
                bestYaw = degrees;
            }

            if (float.IsPositiveInfinity(bestDistance)) return "[FAIL] no wall within 40 m";

            horse.FaceHeading(bestYaw);
            RidingSyntheticInput.Clear();
            RidingSyntheticInput.Enabled = true;
            RidingSyntheticInput.GaitUpPresses = 4;
            return "facing wall at " + bestDistance.ToString("F1") + " m, yaw=" + bestYaw.ToString("F1") +
                   "; queued 4 gait-ups to gallop";
        }

        /// <summary>Teleports one active zombie against the horse's flank so the contact tick can act.</summary>
        public static string PlaceZombieTouchingHorse()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse";

            var manager = UnitManager.Instance;
            if (manager == null) return "[FAIL] no UnitManager";

            _probeZombies.Clear();
            manager.GetUnitsByRole(UnitRole.Zombie, _probeZombies);
            Unit zombie = null;
            for (var i = 0; i < _probeZombies.Count; i++)
            {
                if (_probeZombies[i] == null || !_probeZombies[i].IsAlive) continue;
                zombie = _probeZombies[i];
                break;
            }

            if (zombie == null) return "[FAIL] no active zombie in the world";

            var radians = horse.State.YawDegrees * Mathf.Deg2Rad;
            var right = new Vector3(Mathf.Cos(radians), 0f, -Mathf.Sin(radians));
            var point = horse.transform.position + (right * (horse.HalfWidth + 0.1f));
            var agent = zombie.GetComponent<NavMeshAgent>();
            if (agent != null && agent.enabled)
            {
                agent.Warp(point);
            }
            else
            {
                zombie.transform.position = point;
            }

            return "moved zombie '" + zombie.name + "' to " + Format(point) + ", beside the horse";
        }

        /// <summary>Reports horse and rider health plus the contact-tick numbers the next damage uses.</summary>
        public static string Health()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var rider = horse.Rider;
            var riderHealth = rider != null && rider.Health != null
                ? rider.Health.CurrentHealth.ToString("F0") + "/" + rider.Health.MaxHealth.ToString("F0")
                : "<none>";
            var tuning = horse.Tuning;
            return "[health] horse=" + horse.Health.Current.ToString("F0") + "/" +
                   horse.Health.Max.ToString("F0") + " dead=" + horse.IsDead +
                   " rider=" + riderHealth +
                   " contact=" + tuning.ContactDamagePerZombiePerSecond.ToString("F1") + "/zombie/s tick=" +
                   tuning.ContactTickSeconds.ToString("F2") + "s padding=" +
                   tuning.ContactPadding.ToString("F2") + "m";
        }

        private static RideableHorse SeatedHorse()
        {
            var service = RidingService.Instance;
            return service != null ? service.SeatedHorse : null;
        }
    }
}
