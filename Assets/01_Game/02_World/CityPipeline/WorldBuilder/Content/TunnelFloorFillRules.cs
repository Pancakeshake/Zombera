// Pure once-per-session decision for rebuilding TunnelRuntimeRegistry from the scene's TunnelNavFloor markers.
//
// WHY THIS EXISTS. TunnelRuntimeRegistry is filled only by TunnelMeshPlacer while a world is built, and
// TunnelNavFloor is a plain marker with no registration of its own. So a bake in ANY other session - a player
// join, a fresh editor session running the NavMesh stage alone, or a runtime region rebake - started with
// FloorCount == 0, and TryAddAllowlistedTunnelFloors returned before emitting a single floor. Measured: the 14
// tiles that lost exactly 17 sources against the 13:14 build are the tiles the 7 scene floors overlap, so the
// missing input is those floors and nothing else.
//
// WHY THE DECISION IS PURE. No UnityEngine, no UnityEditor: versions, a scene handle and a live count in, a bool
// out. The offline NUnitLite host in artifacts/navmesh-fix/stage-bd/tests pins the four rules that matter -
// fill once, fill again only after a Clear or a scene change, never duplicate a world build's own registrations,
// and never treat a registry that still holds live floors as empty.

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The "may this bake read the scene's TunnelNavFloor markers?" rules, kept free of Unity types so they
    ///     can be tested without a scene, a NavMesh or an editor.
    /// </summary>
    public static class TunnelFloorFillRules
    {
        /// <summary>
        ///     Sentinel for "never filled". <c>int.MinValue</c> rather than 0 because a registry version and a
        ///     scene handle can both legitimately be 0 on the first frame of a session.
        /// </summary>
        public const int NeverFilled = int.MinValue;

        /// <summary>
        ///     True when the scene has not been read for the registry's current generation. The registry version
        ///     is bumped by <c>TunnelRuntimeRegistry.Clear()</c>; the handle changes when another scene loads.
        /// </summary>
        /// <param name="filledRegistryVersion">Registry version the last fill was stamped with.</param>
        /// <param name="registryVersion">The registry's current version.</param>
        /// <param name="filledSceneHandle">Scene handle the last fill was stamped with.</param>
        /// <param name="sceneHandle">The handle of the scene asking now.</param>
        public static bool ShouldFill(
            int filledRegistryVersion,
            int registryVersion,
            int filledSceneHandle,
            int sceneHandle)
        {
            return filledRegistryVersion != registryVersion || filledSceneHandle != sceneHandle;
        }

        /// <summary>
        ///     True when the fill must actually scan the scene. A registry that still holds live floors was filled
        ///     by this session's world build (<c>TunnelMeshPlacer</c> registers the same colliders the scan would
        ///     find), so scanning again could only double-register them.
        /// </summary>
        public static bool NeedsSceneScan(int liveFloorCount) => liveFloorCount == 0;
    }
}
