// WeaponSystem.Firearm.PlanEdgeBlocker.cs
// Scope: the shot-side glue for the shared plan-edge-blocker rule, split out of WeaponSystem.Firearm.Shot.cs so
// that file - which the weapons session owns and which is close to the 500-line limit - only gains the resolver
// call. The decision itself is PlanEdgeBlockerRules (pure, linked by the offline NUnit host) and the Unity hit
// reduction is PlanEdgeHitResolver. The pane break is BuildingSystem's BreakableWindow.BreakFromShot and runs only
// when the resolver reported a window the shot actually passed.

using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Characters;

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

        /// <summary>
        ///     One pellet (and the launcher's single hitscan): the shared rule picks the hit, a passed window's pane
        ///     is broken, and the chosen hit is returned exactly as HEAD returned the nearest one. A window with
        ///     nothing behind it is a clean miss, not a glass impact: the shot runs on to <paramref name="range" />,
        ///     <paramref name="point" /> stays <c>origin + direction * range</c> and the return is false. The
        ///     launcher therefore detonates at range with <c>hasWorldHit=false</c>, exactly as when firing at the
        ///     sky (WeaponSystem.Firearm.Explosive.cs:88-95), and the ordinary pellet path emits no world impact
        ///     (WeaponSystem.Firearm.Shot.cs:85-90). If the pane broke, hits whose collider it just disabled are
        ///     dropped and the rule selects once more, so the shot does not stop on the glass behind the blocker.
        /// </summary>
        private bool ResolvePelletHit(
            Vector3 origin,
            Vector3 direction,
            float range,
            out float hitDistance,
            out IDamageable victim,
            out GameObject victimRoot,
            out Vector3 point,
            out Vector3 normal)
        {
            hitDistance = range;
            victim = null;
            victimRoot = null;
            point = origin + (direction * range);
            normal = -direction;

            var count = Physics.RaycastNonAlloc(origin, direction, _shotHits, range,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var kept = CompactShooterHits(count);
            var selected = PlanEdgeHitResolver.Select(_shotHits, kept, _shotPlanHits, range, origin, direction,
                out var passedWindow);
            if (BreakPassedWindow(passedWindow))
            {
                // The break disabled the pane's aperture MeshCollider, which this cast may already have recorded
                // behind the blocker. Drop it and let the rule choose again; only a first pane break pays this.
                kept = PlanEdgeHitResolver.CompactEnabled(_shotHits, kept);
                selected = PlanEdgeHitResolver.Select(_shotHits, kept, _shotPlanHits, range, origin, direction,
                    out _);
            }

            if (selected < 0) return false;

            var nearestHit = _shotHits[selected];
            hitDistance = nearestHit.distance;
            point = nearestHit.point;
            normal = nearestHit.normal;
            victim = nearestHit.collider.GetComponentInParent<IDamageable>();
            if (victim != null && victim is Component component)
            {
                victimRoot = component.gameObject;
            }

            return true;
        }

        /// <summary>
        ///     Best-effort glass: no pane (a proxy-only house or a chunk without BreakableWindow) means the shot
        ///     still passes and nothing throws. Runs only for a window the ray crossed, never for an ordinary shot.
        ///     Returns true only when this call broke a pane, i.e. when the caller must re-select past its collider.
        /// </summary>
        private bool BreakPassedWindow(in PassedWindow passedWindow)
        {
            if (!passedWindow.IsValid) return false;

            var pane = BreakableWindow.FindForOpening(passedWindow.EdgeIndex, passedWindow.Point);
            return pane != null && pane.BreakFromShot();
        }
    }
}
