// Scope: the tie state. Separate from UnitKnockout (a tie does not set IsOut and never publishes
// KnockoutEnded). Tied until freed: there is no timer, no serialized state and no save field.
// Exactly one UnitTied on a successful tie and one UnitFreed when another unit frees it.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Combat
{
    /// <summary>
    ///     Physical restraint on a living, non-zombie unit. The KO suspension asks this component
    ///     (<see cref="UnitKnockout.NotifyIncapacitationChanged" />), so a tie outlives the KO timer and
    ///     freeing resumes only when the unit is no longer out.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UnitRestraint : MonoBehaviour
    {
        private Unit _unit;
        private UnitKnockout _knockout;
        private UnitHealth _health;
        private bool _healthHooked;
        private bool _tied;

        /// <summary>True while this unit is tied.</summary>
        public bool IsTied => _tied;

        /// <summary>Owner, resolved lazily so a runtime AddComponent still works.</summary>
        public Unit Target => _unit != null ? _unit : (_unit = GetComponent<Unit>());

        /// <summary>Idempotent: returns the existing component or adds exactly one.</summary>
        public static UnitRestraint GetOrAdd(Unit unit)
        {
            if (unit == null) return null;

            var existing = unit.GetComponent<UnitRestraint>();
            return existing != null ? existing : unit.gameObject.AddComponent<UnitRestraint>();
        }

        /// <summary>
        ///     Ties an unconscious living non-zombie. A repeat tie is a no-op, so a second press cannot
        ///     publish a second <see cref="UnitTied" />.
        /// </summary>
        public bool TryTie(Unit restrainer)
        {
            if (_tied) return false;
            if (!AllowsRestraint(Target)) return false;
            if (UnitIncapacitation.CannotAct(restrainer)) return false;
            // UnitKnockout is added by the first KO, so a never-knocked-out unit has none: it is
            // conscious and not a legal tie target. Return false instead of dereferencing null.
            var knockout = ResolveKnockout();
            if (knockout == null || !knockout.IsOut) return false;

            _tied = true;
            HookHealth();
            NotifyKnockout();
            CoreEventBus.PublishGlobal(new UnitTied
            {
                Target = Target,
                Position = transform.position
            });
            return true;
        }

        /// <summary>
        ///     Frees a tied unit. Any living unit that is not itself downed may free it; freeing an
        ///     untied unit is a no-op. The KO suspension resumes only when the unit is no longer out.
        /// </summary>
        public bool TryFree(Unit freer)
        {
            if (!_tied) return false;
            if (UnitIncapacitation.CannotAct(freer)) return false;

            ClearTied();
            CoreEventBus.PublishGlobal(new UnitFreed
            {
                Target = Target,
                Freer = freer,
                Position = transform.position
            });
            return true;
        }

        /// <summary>Clears the tie without publishing: death, pooling and the kill path use this.</summary>
        public void ClearSilently()
        {
            if (!_tied) return;
            ClearTied();
        }

        private static bool AllowsRestraint(Unit unit)
        {
            return unit != null && unit.IsAlive && !UnitIncapacitation.IsZombie(unit);
        }

        private UnitKnockout ResolveKnockout()
        {
            if (_knockout == null) _knockout = GetComponent<UnitKnockout>();
            return _knockout;
        }

        private void HookHealth()
        {
            if (_healthHooked) return;

            _health = GetComponent<UnitHealth>();
            if (_health == null) return;

            _health.Died += OnDied;
            _healthHooked = true;
        }

        private void OnDied()
        {
            // A corpse is not a prisoner: end the tie silently, so no UnitFreed is raised for a death.
            ClearSilently();
        }

        private void ClearTied()
        {
            _tied = false;
            UnhookHealth();
            NotifyKnockout();
        }

        private void NotifyKnockout()
        {
            var knockout = ResolveKnockout();
            if (knockout != null) knockout.NotifyIncapacitationChanged();
        }

        private void UnhookHealth()
        {
            if (!_healthHooked) return;

            if (_health != null) _health.Died -= OnDied;
            _healthHooked = false;
        }

        /// <summary>
        ///     A pooled body is deactivated while its object is reused. Clear the tie and its hook
        ///     silently, exactly as <see cref="UnitKnockout" /> does: the next activation is a different
        ///     person and no stale free may fire.
        /// </summary>
        private void OnDisable()
        {
            if (!_tied) return;
            ClearTied();
        }
    }
}
