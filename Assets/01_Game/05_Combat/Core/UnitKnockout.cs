// Scope: Melee P2 knockout state. Pure-ish: holds IsOut/Until, ticks on Update, publishes
// KnockoutEnded once at wake. It never kills, never changes faction and raises no UnitCollapsedEvent.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Combat
{
    /// <summary>
    ///     Distinct unconscious state for a takedown KO (PLAN §5.3). A KO'd unit is still alive and
    ///     keeps its faction; callers gate loot/interaction on <see cref="CanLoot"/>.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UnitKnockout : MonoBehaviour
    {
        private Unit _unit;

        /// <summary>True while the unit is unconscious.</summary>
        public bool IsOut { get; private set; }

        /// <summary>Owner, resolved lazily so a runtime AddComponent (no Awake in tests) still works.</summary>
        public Unit Target => _unit != null ? _unit : (_unit = GetComponent<Unit>());

        /// <summary>Scaled-clock time the knockout ends; 0 when not out.</summary>
        public float Until { get; private set; }

        /// <summary>Approved decision 4: a KO'd human can be looted only in v1.</summary>
        public bool CanLoot => IsOut;

        /// <summary>Approved decision 4: no tie interaction in v1.</summary>
        public bool CanTie => false;

        /// <summary>Approved decision 4: no kill interaction in v1.</summary>
        public bool CanKill => false;

        private void Awake()
        {
            _unit = GetComponent<Unit>();
        }

        /// <summary>
        ///     Puts the unit out for <paramref name="seconds"/>. Idempotent: a second call extends the
        ///     wake time to the later of the two instead of restarting a shorter timer.
        /// </summary>
        public void Apply(float seconds)
        {
            if (seconds <= 0f) return;

            var until = Time.time + seconds;
            Until = IsOut && Until > until ? Until : until;
            IsOut = true;
        }

        /// <summary>Wakes the unit immediately and publishes <see cref="KnockoutEnded"/> once.</summary>
        public void Wake()
        {
            if (!IsOut) return;

            IsOut = false;
            Until = 0f;

            CoreEventBus.PublishGlobal(new KnockoutEnded
            {
                Target = Target,
                Position = transform.position
            });
        }

        private void Update()
        {
            if (!IsOut) return;
            if (Time.time < Until) return;

            Wake();
        }
    }
}
