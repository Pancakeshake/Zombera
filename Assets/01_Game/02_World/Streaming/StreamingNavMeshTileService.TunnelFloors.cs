// StreamingNavMeshTileService.TunnelFloors.cs
// Scope: the bake-time bridge between this service and TunnelRuntimeRegistry's scene fill. It adds no bake,
// scheduling or streaming logic: one gate (never in MainMenu) and one call, placed where the floor sources are
// consumed.
//
// WHY IT LIVES IN THE SERVICE AND NOT IN THE REGISTRY. TunnelRuntimeRegistry is in Zombera.World.City, which
// cannot see GameManager (Zombera.Core through World -> City is the existing dependency direction), so the only
// place that can ask "is this the main menu?" is this side of the boundary.
//
// WHY A NULL GameManager STILL FILLS. A null manager means the editor pipeline or a probe, not a menu. The
// pipeline pass and the c6/c9 probes open World.unity without a player session, and they are exactly the paths
// that must see the same 7 floors a world build registered - otherwise a fresh editor session drops them from
// the manifest and the 14 tiles can never hit their cached bake.

using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        ///     Makes sure the session's tunnel-floor registry reflects the scene before a bake collects floors.
        /// </summary>
        /// <remarks>
        ///     Called from <c>TryAddAllowlistedTunnelFloors</c>, which is the single point where a bake needs the
        ///     floors, so every path (sync, async, region rebake, pipeline) is covered without a per-path hook.
        ///     The registry itself decides whether the scene actually has to be read; after the first call this is
        ///     two int comparisons.
        /// </remarks>
        private static void EnsureSceneTunnelFloorsForBake()
        {
            var gameManager = GameManager.Instance;
            if (gameManager != null && gameManager.CurrentState == GameState.MainMenu)
                return;

            TunnelRuntimeRegistry.EnsureSceneFloorsRegistered();
        }
    }
}
