// WeaponSystem.Firearm.PlanEdgeBlocker.cs
// Scope: the shot-side glue for the shared plan-edge-blocker rule, split out of WeaponSystem.Firearm.Shot.cs so
// that file - which the weapons session owns and which is close to the 500-line limit - only gains the resolver
// call. The decision itself is PlanEdgeBlockerRules (pure, linked by the offline NUnit host) and the Unity hit
// reduction is PlanEdgeHitResolver.

using UnityEngine;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        /// <summary>
        ///     Compacts the shooter's own colliders out of <see cref="_shotHits" /> in place and returns the kept
        ///     count, so the shared rule never sees a hit on the shooter. Allocation-free.
        /// </summary>
        private int CompactShooterHits(int count)
        {
            var kept = 0;
            for (var i = 0; i < count; i++)
            {
                if (IsShooterCollider(_shotHits[i].collider))
                {
                    continue;
                }

                if (kept != i)
                {
                    _shotHits[kept] = _shotHits[i];
                }

                kept++;
            }

            return kept;
        }
    }
}
