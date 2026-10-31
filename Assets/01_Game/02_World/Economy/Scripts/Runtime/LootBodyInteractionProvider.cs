// E-interact provider for dead bodies. Registered on the EconomyService host object.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interaction;
using Zombera.Systems;

namespace Zombera.Economy.Host
{
    public sealed class LootBodyInteractionProvider : MonoBehaviour, IInteractionTargetProvider
    {
        private readonly List<Unit> _nearby = new List<Unit>(32);

        public int Priority => 250;
        public string Kind => "loot_body";

        private void OnEnable()
        {
            InteractionTargetRegistry.Register(this);
        }

        private void OnDisable()
        {
            InteractionTargetRegistry.Unregister(this);
        }

        public bool TryClaimHit(in RaycastHit hit, in InteractionQuery q, out InteractionCandidate c)
        {
            c = default;
            if (hit.collider == null) return false;

            var unit = hit.collider.GetComponentInParent<Unit>();
            if (!IsLootable(unit)) return false;

            c = MakeCandidate(unit, in q);
            return true;
        }

        public bool TryGetNearest(in InteractionQuery q, out InteractionCandidate c)
        {
            c = default;
            if (!UnitManager.HasInstance) return false;

            var radius = q.Reach > 0.1f ? q.Reach : 0.1f;
            var units = UnitManager.Instance.FindNearbyUnits(q.ActorPosition, radius, _nearby);
            Unit best = null;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (!IsLootable(unit)) continue;

                var distance = (unit.transform.position - q.ActorPosition).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = unit;
            }

            if (best == null) return false;
            c = MakeCandidate(best, in q);
            return true;
        }

        public bool Execute(in InteractionCandidate c, in InteractionQuery q)
        {
            if (EconomyService.Instance == null) return false;
            var target = c.Target as Unit;
            return EconomyService.Instance.OpenLoot(q.Actor, target);
        }

        private static bool IsLootable(Unit unit)
        {
            if (unit == null) return false;
            // Player/squad units carry their own UnitInventory; Inventory owns those corpse containers.
            if (unit.Inventory != null) return false;
            if (unit.Health == null || !unit.Health.IsDead) return false;
            // Data-only bodies have no Unit; only a population person maps to an NPC wallet here.
            return PopulationPersonId.Of(unit) >= 0;
        }

        private InteractionCandidate MakeCandidate(Unit unit, in InteractionQuery q)
        {
            var position = unit.transform.position;
            var toTarget = position - q.ActorPosition;
            var distance = toTarget.magnitude;
            var personId = PopulationPersonId.Of(unit);
            return new InteractionCandidate
            {
                Provider = this,
                Target = unit,
                TargetIndex = unit.GetInstanceID(),
                StableKey = personId >= 0 ? personId : 0L,
                Position = position,
                ApproachPoint = position,
                Distance = distance,
                FacingAngle = Vector3.Angle(q.ActorForward, toTarget),
                OutOfReach = distance > q.Reach,
                ForceWin = false
            };
        }
    }
}
