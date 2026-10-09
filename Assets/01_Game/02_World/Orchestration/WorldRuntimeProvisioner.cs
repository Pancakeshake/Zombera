using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Simulation;

namespace Zombera.Core
{
    /// <summary>
    ///     Find-or-create provisioning of the world runtime systems for a world scene.
    ///     Extracted from GameManager so it stays a thin state machine. Idempotent: existing
    ///     scene-wired components are always preferred over runtime-created ones.
    /// </summary>
    internal static class WorldRuntimeProvisioner
    {
        private const string RuntimeRootName = "RuntimeWorldSystems";

        /// <summary>Ensures all world runtime systems exist in the given (already validated) world scene.</summary>
        public static void EnsureWorldRuntimeComponentsPresent(Scene activeScene)
        {
            GameObject runtimeRoot = null;

            _ = FindOrCreateWorldComponent<WorldManager>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<RegionSystem>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<ChunkLoader>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<ChunkGenerator>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<ChunkCache>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<MapSpawner>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<LootSpawner>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<WorldEventSystem>(ref runtimeRoot);
            _ = FindOrCreateWorldComponent<WorldSimulationManager>(ref runtimeRoot);

            // AITickManager is what ZombieController hunts for on a one-second timer and, before this line
            // existed, could never find: it was in no scene and nothing created it. Every zombie therefore
            // paid a failed scene-wide FindFirstObjectByType over the 1.78 GB World scene ONCE PER SECOND for
            // the whole session, and separately re-paid it on every spawn - measured at 8.2 ms per
            // ZombieController.OnEnable. Creating it both removes that search and turns on the frame-spreading
            // AI tick budget (ticksPerFrame) that ZombieController was already written to defer to.
            //
            // Unlike RegionManager, this component is safe to create blind: 'ticksPerFrame' is its only field
            // and it has no serialized references that an AddComponent would leave null.
            _ = FindOrCreateWorldComponent<AITickManager>(ref runtimeRoot);

            // Fence proxying is one component for the whole world rather than a marker on every
            // piece, because 51,510 pieces carrying a script to discover themselves would cost
            // exactly what the system exists to save. Safe to create blind for the same reason
            // AITickManager is: every field is a primitive or discovered at runtime, so
            // AddComponent cannot leave a serialized reference null.
            _ = FindOrCreateWorldComponent<FenceProxyManager>(ref runtimeRoot);

            _ = FindOrCreateWorldComponent<ZombieManager>(ref runtimeRoot);

            EnsureSceneLevelPlayerSpawner(activeScene, ref runtimeRoot);
        }

        public static bool IsSpawnerAttachedToUnit(PlayerSpawner spawner)
        {
            return spawner != null
                   && (spawner.GetComponent<Unit>() != null
                       || spawner.GetComponentInParent<Unit>() != null
                       || spawner.GetComponentInChildren<Unit>(true) != null);
        }

        private static T FindOrCreateWorldComponent<T>(ref GameObject runtimeRoot) where T : Component
        {
            var existing = Object.FindFirstObjectByType<T>();

            if (existing != null) return existing;

            EnsureRuntimeRoot(ref runtimeRoot);

            return runtimeRoot.AddComponent<T>();
        }

        private static void EnsureSceneLevelPlayerSpawner(Scene activeScene, ref GameObject runtimeRoot)
        {
            var spawners = Object.FindObjectsByType<PlayerSpawner>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            // If this scene already has any spawner, keep it instead of adding a duplicate runtime spawner.
            if (spawners.Any(spawner =>
                    spawner != null
                    && spawner.gameObject.scene == activeScene))
            {
                return;
            }

            if (spawners.Any(spawner =>
                    spawner != null
                    && spawner.gameObject.scene == activeScene
                    && IsSpawnerAttachedToUnit(spawner)))
                return;

            EnsureRuntimeRoot(ref runtimeRoot);

            runtimeRoot.AddComponent<PlayerSpawner>();
        }

        private static void EnsureRuntimeRoot(ref GameObject runtimeRoot)
        {
            if (runtimeRoot != null) return;

            runtimeRoot = GameObject.Find(RuntimeRootName);

            if (runtimeRoot == null) runtimeRoot = new GameObject(RuntimeRootName);
        }
    }
}
