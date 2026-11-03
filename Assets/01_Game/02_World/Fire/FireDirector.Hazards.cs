// Scope: F1a world fire - the queryable hazard circles and the squad step-out they drive.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Fire;
using Zombera.Systems;

namespace Zombera.World.Fire
{
    public sealed partial class FireDirector
    {
        private const float StepOutCooldownSeconds = 2f;

        private readonly FireHazardSet _hazards = new(64);
        private readonly List<int> _hazardIds = new(64);
        private readonly Dictionary<int, float> _stepOutReadyAt = new();

        /// <summary>True when the point lies inside any lit fire's damage zone.</summary>
        public bool IsInsideFire(Vector3 pos)
        {
            return _hazards.IsInside(pos.x, pos.z, out _);
        }

        /// <summary>Pushes a point radially out of every overlapping zone, keeping its height.</summary>
        public Vector3 NearestSafePoint(Vector3 from, float margin = 1f)
        {
            _hazards.NearestSafePoint(from.x, from.z, margin, out var x, out var z);
            return new Vector3(x, from.y, z);
        }

        private void SyncHazardSet()
        {
            for (var i = 0; i < _hazardIds.Count; i++) _hazards.Remove(_hazardIds[i]);
            _hazardIds.Clear();

            for (var i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                if (source == null || !source.IsLit) continue;

                var tuning = source.Tuning;
                if (tuning == null || tuning.ZoneRadius <= 0f) continue;

                var position = source.transform.position;
                var id = source.gameObject.GetInstanceID();
                if (!_hazards.Set(id, position.x, position.z, tuning.ZoneRadius)) continue;

                _hazardIds.Add(id);
            }
        }

        /// <summary>
        ///     One step-out move per unit per two seconds. The directly controlled unit is never moved
        ///     for the player, and an encounter is disengaged before the move.
        /// </summary>
        private void TryStepOut(IDamageable victim, Transform root)
        {
            if (root == null) return;
            if (victim == null || victim.IsDead) return;

            var member = root.GetComponentInParent<SquadMember>();
            if (member == null) return;

            var unit = member.Unit;
            if (unit == null) return;
            if (DirectControlRegistry.IsDirectlyControlled(unit)) return;

            var unitId = root.gameObject.GetInstanceID();
            if (_stepOutReadyAt.TryGetValue(unitId, out var readyAt) && _elapsedRealSeconds < readyAt) return;

            _stepOutReadyAt[unitId] = _elapsedRealSeconds + StepOutCooldownSeconds;

            var encounter = CombatEncounterManager.Instance;
            if (encounter != null) encounter.TryDisengageUnit(unit, "fire");

            var controller = member.UnitController;
            if (controller != null) controller.MoveTo(NearestSafePoint(root.position));
        }
    }
}
