// R8 probe entries: stray spawner diagnostics and teleporting the controlled unit to the nearest stray.
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters.DirectControl;
using Zombera.Systems;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        /// <summary>One short read of the stray spawner: live count, queue, tiles, prefab and known save ids.</summary>
        public static string StrayStatus()
        {
            var service = RidingService.Instance;
            var spawner = service != null ? service.Strays : null;
            var sb = new StringBuilder(512);
            sb.AppendLine($"[strays] spawner={(spawner != null ? "present" : "absent")} " +
                          $"enabled={(spawner != null && spawner.enabled)}");
            if (spawner != null)
            {
                sb.AppendLine($"[strays] live={spawner.LiveUnownedCount}/{HorseStraySpawner.MaxLiveUnowned} " +
                              $"queued={spawner.QueuedCount} tiles={spawner.SpawnedTileCount} " +
                              $"prefab={spawner.PrefabLoaded} last={spawner.LastSpawnedId ?? "<none>"}");
            }

            sb.AppendLine($"[strays] knownSaveIds={HorseSaveProvider.KnownIdCount} " +
                          $"registry={RideableHorseRegistry.Count} " +
                          $"unownedLiving={RideableHorseRegistry.CountUnownedLiving()}");
            return sb.ToString().TrimEnd();
        }

        /// <summary>Warps the directly controlled unit beside the nearest unowned, living stray.</summary>
        public static string TeleportToNearestStray()
        {
            var actor = DirectControlRegistry.Current;
            if (actor == null) return "[FAIL] no directly controlled unit";

            var position = actor.transform.position;
            if (!RideableHorseRegistry.TryFindNearestUnowned(
                    position.x, position.z, 100000f, out var horse, out var distance))
            {
                return "[FAIL] no unowned living stray in the registry";
            }

            var behind = horse.transform.position - (horse.transform.forward * 2.5f);
            if (NavMesh.SamplePosition(behind, out var hit, 6f, NavMesh.AllAreas)) behind = hit.position;

            var agent = actor.GetComponent<NavMeshAgent>();
            if (agent != null && agent.isOnNavMesh) agent.Warp(behind);
            else actor.transform.position = behind;

            return "[strays] teleported '" + actor.name + "' to stray '" + horse.name + "' id=" +
                   horse.PersistentId + " from " + distance.ToString("F1") + " m at " + Format(behind);
        }
    }
}
