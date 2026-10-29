// PerceptionService — the content-bug fix: Stealth XP is awarded only for crouched/crawling Player or squad
// time spent near a zombie while that unit's worst awareness state is still Unaware.
using UnityEngine;
using Zombera.Characters;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private void TickStealthExperience(float now, float delta)
        {
            _stealthSeconds += delta;
            if (now < _nextStealthXpAt) return;
            _nextStealthXpAt = now + Mathf.Max(0.25f, _stealthXpIntervalSeconds);

            var seconds = _stealthSeconds;
            _stealthSeconds = 0f;
            if (seconds <= 0f || Tuning == null) return;

            var manager = UnitManager.Instance;
            if (manager == null) return;

            manager.GetAllActiveUnits(_stealthUnitBuffer);
            for (var i = 0; i < _stealthUnitBuffer.Count; i++)
            {
                AwardUndetectedTime(_stealthUnitBuffer[i], seconds);
            }
        }

        private void AwardUndetectedTime(Unit unit, float seconds)
        {
            if (!IsStealthMover(unit)) return;

            var stats = unit.Stats;
            if (stats == null || stats.CurrentPosture == PostureState.Upright) return;
            if (!HasObserverInRange(unit)) return;

            var worst = Awareness.WorstStateForTarget(TargetIdOf(unit));
            if (StealthSkillModel.UndetectedXp(seconds, true, worst, Tuning) <= 0f) return;

            stats.RecordUndetectedTime(seconds);
        }

        private bool HasObserverInRange(Unit unit)
        {
            var position = unit.transform.position;
            for (var i = 0; i < _observers.Count; i++)
            {
                var zombie = _observers[i];
                if (zombie == null) continue;

                var range = zombie.DetectionRange;
                if ((zombie.transform.position - position).sqrMagnitude <= range * range) return true;
            }

            return false;
        }
    }
}
