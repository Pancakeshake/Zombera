// Scope: F1a world fire - zone damage, per-tick victim dedupe and the burn table.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    public sealed partial class FireDirector
    {
        private const int VictimCapacity = 64;

        private readonly Collider[] _zoneColliders = new Collider[VictimCapacity];
        private readonly int[] _victimIds = new int[VictimCapacity];
        private readonly BurnTable _burnTable = new(VictimCapacity);
        private readonly BurnDamage[] _burnRows = new BurnDamage[VictimCapacity];
        private readonly Dictionary<int, BurnVictim> _burnVictims = new();

        private int _victimCount;

        private void TickZoneDamage(float realDeltaSeconds)
        {
            _victimCount = 0;

            for (var i = 0; i < _tickedCount; i++)
            {
                var source = _ticked[i];
                if (source == null || !source.IsLit) continue;

                var tuning = source.Tuning;
                if (tuning == null) continue;
                if (tuning.DamagePerSecond <= 0f || tuning.ZoneRadius <= 0f) continue;

                ApplyZoneDamage(source, tuning, realDeltaSeconds);
            }
        }

        private void ApplyZoneDamage(FireSource source, FireTuning tuning, float realDeltaSeconds)
        {
            var fireObject = source.gameObject;
            var fireId = fireObject.GetInstanceID();
            var hits = Physics.OverlapSphereNonAlloc(
                source.transform.position,
                tuning.ZoneRadius,
                _zoneColliders,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            for (var i = 0; i < hits; i++)
            {
                var candidate = _zoneColliders[i];
                if (candidate == null) continue;

                var victim = candidate.GetComponentInParent<IDamageable>();
                if (victim == null || victim.IsDead) continue;
                if (victim is not Component component) continue;

                var root = component.transform;
                var rootId = component.gameObject.GetInstanceID();
                if (ContainsVictim(rootId)) continue;

                if (_victimCount < _victimIds.Length)
                {
                    _victimIds[_victimCount] = rootId;
                    _victimCount++;
                }

                _burnVictims[rootId] = new BurnVictim(victim, root);

                DamageSystem.ApplyDamage(victim, tuning.DamagePerSecond * realDeltaSeconds, DamageType.Fire, fireObject);
                _burnTable.Apply(rootId, tuning.BurnSecondsOnContact, tuning.DamagePerSecond, fireId);
                TryStepOut(victim, root);
            }
        }

        private bool ContainsVictim(int rootId)
        {
            for (var i = 0; i < _victimCount; i++)
            {
                if (_victimIds[i] == rootId) return true;
            }

            return false;
        }

        private void TickBurnTable(float realDeltaSeconds)
        {
            var rows = _burnTable.Tick(realDeltaSeconds, _burnRows);
            for (var i = 0; i < rows; i++)
            {
                var row = _burnRows[i];
                if (!_burnVictims.TryGetValue(row.UnitId, out var victim)) continue;

                if (IsGone(in victim))
                {
                    DropBurnVictim(row.UnitId);
                    continue;
                }

                DamageSystem.ApplyDamage(
                    victim.Victim,
                    row.Amount,
                    DamageType.Fire,
                    ResolveFireObject(row.SourceId));

                TryStepOut(victim.Victim, victim.Root);
                if (IsGone(in victim))
                {
                    DropBurnVictim(row.UnitId);
                    continue;
                }

                // Tick drops rows whose time ran out; drop the matching victim entry with them.
                if (!_burnTable.IsBurning(row.UnitId)) _burnVictims.Remove(row.UnitId);
            }
        }

        private static bool IsGone(in BurnVictim victim)
        {
            if (victim.Root == null) return true;
            if (victim.Victim == null) return true;

            return victim.Victim.IsDead;
        }

        private void DropBurnVictim(int rootId)
        {
            _burnTable.Remove(rootId);
            _burnVictims.Remove(rootId);
        }

        private GameObject ResolveFireObject(int fireId)
        {
            for (var i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                if (source == null) continue;
                if (source.gameObject.GetInstanceID() != fireId) continue;

                return source.gameObject;
            }

            return null;
        }
    }
}
