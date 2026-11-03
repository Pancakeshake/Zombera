// Scope: per-award skill level-up notifications for local listeners and the global event bus.
using System;
using UnityEngine;
using Zombera.Core;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        /// <summary>
        ///     Raised once when an XP award takes a stat up one or more levels. Never raised by
        ///     <see cref="SetStat" />, <see cref="SetStatProgress" />, a save load or a starting tier.
        /// </summary>
        public event Action<UnitStatKey, int, int> SkillLeveled;

        [NonSerialized] private Unit _levelEventUnit;
        [NonSerialized] private bool _levelEventUnitResolved;

        private void RaiseSkillLeveled(UnitStatKey key, int previousLevel, int newLevel)
        {
            SkillLeveled?.Invoke(key, previousLevel, newLevel);

            if (!_levelEventUnitResolved)
            {
                _levelEventUnit = GetComponent<Unit>();
                _levelEventUnitResolved = true;
            }

            CoreEventBus.PublishGlobal(new SkillLeveledEvent
            {
                UnitId = _levelEventUnit != null ? _levelEventUnit.UnitId : gameObject.name,
                UnitObject = gameObject,
                SkillKey = key,
                PreviousLevel = previousLevel,
                NewLevel = newLevel,
                Position = transform.position
            });

            TryPlayLevelUpVfx();
        }
    }
}
