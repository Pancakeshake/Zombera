// FenceProxyManager.Lod.cs
// Scope: the LOD collider bookkeeping the NavMesh blocker registry reads, split out so
// FenceProxyManager.cs stays under the repo's 500-line limit.
//
// WHY THIS EXISTS. FenceProxyGroup.SetFar disables a far group's colliders, and the NavMesh blocker registry has to
// include a collider disabled THAT way while still excluding one disabled by a breach (StructureNavMeshHost
// TrackBroken sets the same `collider.enabled = false`). `enabled` alone cannot tell them apart, so the manager
// remembers exactly which colliders it disabled for distance and answers one narrow question about them.
//
// COST. A HashSet membership test at bake time; the set only changes when a group crosses the 90/130 m hysteresis
// band, not every tick. `Collider` references do not allocate on add, and the set is cleared when the component is
// disabled, so it never describes an unobservable state.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World
{
    public sealed partial class FenceProxyManager
    {
        /// <summary>
        ///     Every collider a far group disabled, and only that. Cleared as groups return near and when this
        ///     component is disabled.
        /// </summary>
        private readonly HashSet<Collider> _lodDisabledColliders = new();

        /// <summary>Managers currently enabled, so the static LOD query is scoped to live components.</summary>
        private static readonly List<FenceProxyManager> _liveManagers = new(2);

        /// <summary>
        ///     Records that a group's piece colliders are now disabled (far) or enabled (near) for distance LOD.
        ///     Called by <see cref="FenceProxyGroup.SetFar" />, never per frame.
        /// </summary>
        internal void ApplyColliderLodState(Collider[] colliders, bool lodDisabled)
        {
            if (colliders == null) return;

            for (var i = 0; i < colliders.Length; i++)
            {
                var collider = colliders[i];
                if (collider == null) continue;

                if (lodDisabled) _lodDisabledColliders.Add(collider);
                else _lodDisabledColliders.Remove(collider);
            }
        }

        /// <summary>
        ///     True when a LIVE fence group disabled this collider for distance LOD, i.e. it is still a NavMesh
        ///     blocker the bake must see. Deliberately narrow: it answers nothing about a collider no group owns,
        ///     and nothing about a breach (which also sets <c>enabled = false</c> but is not in this set).
        /// </summary>
        internal static bool IsLodDisabled(Collider collider)
        {
            if (collider == null || _liveManagers.Count == 0) return false;

            for (var i = 0; i < _liveManagers.Count; i++)
            {
                var manager = _liveManagers[i];
                if (manager != null && manager._lodDisabledColliders.Contains(collider)) return true;
            }

            return false;
        }

        /// <summary>Colliders currently known to be LOD-disabled, across every live manager.</summary>
        internal static int LodDisabledColliderCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _liveManagers.Count; i++)
                {
                    var manager = _liveManagers[i];
                    if (manager != null) count += manager._lodDisabledColliders.Count;
                }

                return count;
            }
        }
    }
}
