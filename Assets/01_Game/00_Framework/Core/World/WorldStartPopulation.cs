using UnityEngine;

namespace Zombera.Core
{
    /// <summary>
    ///     The single world-start population decision, shared by the player spawner (which owns the switch)
    ///     and the survivor graph (which is created at runtime and cannot be wired to it).
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS A STATIC IN CORE. <c>PlayerSpawner</c> owns the serialized setting, but
    ///     <c>SurvivorSpawner</c>, <c>SurvivorManager</c> and <c>RegionManager</c> are AddComponent-created by
    ///     <c>WorldRuntimeProvisioner</c>: Boot's RuntimeWorldSystems is not DontDestroyOnLoad, so those values
    ///     are never read from a prefab or the scene. Core is the one assembly the spawner (Zombera.World) and
    ///     the survivor graph can both see without adding an assembly edge.
    ///     <para>
    ///         PUBLISHED ONCE PER SESSION, BEFORE THE SURVIVOR GRAPH IS PROVISIONED. A fresh session sets it
    ///         from <c>spawnOnlyMainCharacterAtWorldStart</c>; a save load always publishes <c>false</c>, so the
    ///         saved squad and abstract survivor population still restore.
    ///     </para>
    /// </remarks>
    public static class WorldStartPopulation
    {
        /// <summary>
        ///     True while the current world start is limited to the main character: no startup squad, no
        ///     region survivors and no survivor pool prewarm. Runtime recruitment is not affected.
        /// </summary>
        public static bool OnlyMainCharacter { get; set; }

        /// <summary>
        ///     The serialized switch only ever suppresses a FRESH start. A save load restores its own
        ///     population, so it publishes <c>false</c> even when the switch is on.
        /// </summary>
        public static bool ShouldSpawnOnlyMainCharacter(bool configured, bool isLoadingSaveSession)
        {
            return configured && !isLoadingSaveSession;
        }

        /// <summary>
        ///     Whether a region must keep its abstract <c>survivorGroups</c> instead of converting runtime
        ///     survivors back into them.
        /// </summary>
        /// <remarks>
        ///     With world-start spawning suppressed there is nothing materialised to write back, and the
        ///     conversion's first action is to CLEAR <c>survivorGroups</c>. Converting then would silently erase
        ///     abstract population that was never materialised, so the empty conversion is skipped.
        /// </remarks>
        public static bool ShouldPreserveAbstractSurvivors(bool onlyMainCharacter, int runtimeSurvivorCount)
        {
            return onlyMainCharacter && runtimeSurvivorCount <= 0;
        }

        /// <summary>
        ///     Clears the published decision at the start of every play session.
        /// </summary>
        /// <remarks>
        ///     Static state outlives the session when "Enter Play Mode Options" leaves the domain reload enabled but
        ///     a later session is entered without one, or when a play session is stopped and restarted in the same
        ///     domain. A stale <c>true</c> would then suppress the survivors of a session that never published, so
        ///     the decision is reset explicitly rather than relying on the default value.
        /// </remarks>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForSession()
        {
            OnlyMainCharacter = false;
        }
    }
}
