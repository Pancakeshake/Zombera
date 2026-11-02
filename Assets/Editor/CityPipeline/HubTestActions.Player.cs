// HubTestActions.Player.cs
// Player health actions and the door teleport. Heal/Kill use UnitHealth's own API; teleport uses the
// public HouseRegistry door positions plus WorldManager.TeleportPlayer, the same movement API the
// debug menu already calls.
#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.World;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        private const float DoorSearchRadius = 1000f;
        private const float DoorApproachDistance = 1.5f;
        private const float DoorNavMeshSampleRadius = 4f;

        public static string HealPlayer()
        {
            try
            {
                return HealPlayerCore();
            }
            catch (Exception exception)
            {
                return Failure(ActionHealPlayer,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        public static string KillPlayer()
        {
            try
            {
                return KillPlayerCore();
            }
            catch (Exception exception)
            {
                return Failure(ActionKillPlayer,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        public static string TeleportToNearestHouseDoor()
        {
            try
            {
                return TeleportToNearestHouseDoorCore();
            }
            catch (Exception exception)
            {
                return Failure(ActionTeleportDoor,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static string HealPlayerCore()
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionHealPlayer, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionHealPlayer, "no player unit");

            var health = player.Health;
            if (health == null)
                return Failure(ActionHealPlayer, "player has no UnitHealth");

            var before = health.CurrentHealth;
            var wasDead = health.IsDead;
            if (wasDead)
            {
                // Revive starts its 1.5 s invulnerability coroutine, which begins with IsDead = true
                // until the first yield. SetHealth immediately after clears that latch so the healed
                // unit is observably alive in the same frame (the coroutine still ends with IsDead = false).
                health.Revive(1f);
                health.SetHealth(health.MaxHealth);
            }
            else
            {
                health.SetHealth(health.MaxHealth);
            }

            return HubTestActionRules.FormatResult(
                ActionHealPlayer,
                ("before", FormatFloat(before)),
                ("after", FormatFloat(health.CurrentHealth)),
                ("max", FormatFloat(health.MaxHealth)),
                ("revived", HubTestActionRules.Bool(wasDead)));
        }

        private static string KillPlayerCore()
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionKillPlayer, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionKillPlayer, "no player unit");

            var health = player.Health;
            if (health == null)
                return Failure(ActionKillPlayer, "player has no UnitHealth");

            var wasDead = health.IsDead;
            health.Kill();

            return HubTestActionRules.FormatResult(
                ActionKillPlayer,
                ("wasDead", HubTestActionRules.Bool(wasDead)),
                ("health", FormatFloat(health.CurrentHealth)),
                ("dead", HubTestActionRules.Bool(health.IsDead)));
        }

        private static string TeleportToNearestHouseDoorCore()
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionTeleportDoor, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionTeleportDoor, "no player unit");

            var worldManager = UnityEngine.Object.FindFirstObjectByType<WorldManager>();
            if (worldManager == null)
                return Failure(ActionTeleportDoor, "WorldManager missing");

            if (HouseRegistry.HouseCount == 0)
                return Failure(ActionTeleportDoor, "no registered houses");

            var houses = new HouseHandle[HouseRegistry.HouseCount];
            var count = HouseRegistry.FindHousesNear(
                player.transform.position,
                DoorSearchRadius,
                houses);
            if (count == 0)
                return Failure(ActionTeleportDoor, "no registered house within 1000 m");

            var playerPosition = player.transform.position;
            var bestDistanceSqr = float.MaxValue;
            var bestPoint = Vector3.zero;
            var found = false;

            for (var i = 0; i < count; i++)
            {
                var house = houses[i].Instance;
                if (house == null)
                    continue;

                if (TryFindNearestDoor(house, playerPosition, ref bestDistanceSqr, ref bestPoint))
                    found = true;
            }

            if (!found)
                return Failure(ActionTeleportDoor, "no door approach point on the NavMesh");

            worldManager.TeleportPlayer(player.transform, bestPoint);

            var warp = false;
            var agent = player.GetComponent<NavMeshAgent>();
            if (agent == null)
                agent = player.GetComponentInChildren<NavMeshAgent>(true);
            if (agent != null && agent.enabled && agent.isOnNavMesh)
                warp = agent.Warp(bestPoint);

            return HubTestActionRules.FormatResult(
                ActionTeleportDoor,
                ("at", FormatVector(bestPoint)),
                ("distance", FormatFloat(Mathf.Sqrt(bestDistanceSqr))),
                ("warp", HubTestActionRules.Bool(warp)));
        }

        private static bool TryFindNearestDoor(
            HouseInstance house,
            Vector3 playerPosition,
            ref float bestDistanceSqr,
            ref Vector3 bestPoint)
        {
            if (!HouseRegistry.TryGetDoorCount(house.Id, out var doorCount))
                return false;

            var found = false;
            for (var doorIndex = 0; doorIndex < doorCount; doorIndex++)
            {
                if (!house.TryGetDoorWorld(doorIndex, out var center, out var outward))
                    continue;

                var candidate = center + outward * DoorApproachDistance;
                if (!NavMesh.SamplePosition(
                        candidate, out var navHit, DoorNavMeshSampleRadius, NavMesh.AllAreas))
                    continue;

                var distanceSqr = (navHit.position - playerPosition).sqrMagnitude;
                if (distanceSqr >= bestDistanceSqr)
                    continue;

                bestDistanceSqr = distanceSqr;
                bestPoint = navHit.position;
                found = true;
            }

            return found;
        }
    }
}
#endif
