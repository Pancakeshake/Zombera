// P7c KO-body test helpers/fakes, split out to keep each file under 500 lines.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Interaction;
using Zombera.Inventory;
using Zombera.OfflineCombat;
using Zombera.Systems;

namespace Zombera.OfflineMeleeCombat.P7
{
    public sealed partial class P7KoBodyTests
    {
        private static InteractionCandidate Candidate(Unit target, float distance, bool outOfReach)
        {
            return new InteractionCandidate
            {
                Target = target,
                TargetIndex = target.GetInstanceID(),
                StableKey = target.GetInstanceID(),
                Position = target.transform.position,
                ApproachPoint = target.transform.position,
                Distance = distance,
                OutOfReach = outOfReach
            };
        }

        private static InteractionQuery Query(Unit actor)
        {
            return new InteractionQuery
            {
                Actor = actor,
                ActorPosition = actor.transform.position,
                ActorForward = Vector3.forward,
                Reach = 2f
            };
        }

        private static int Count<T>() where T : IGameEvent
        {
            var count = 0;
            for (var i = 0; i < CoreEventBus.Published.Count; i++)
            {
                if (CoreEventBus.Published[i] is T) count++;
            }

            return count;
        }

        private static UnitKnockout Knock(Unit unit, float seconds)
        {
            var knockout = unit.GetComponent<UnitKnockout>();
            if (knockout == null) knockout = unit.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(seconds);
            return knockout;
        }

        private static bool Attack(Unit attacker, Unit defender)
        {
            return attacker.Combat.Attack(new List<IDamageable> { defender.Health });
        }

        private static Unit Spawn(string name, Vector3 position, float health = 1000f,
            UnitRole role = UnitRole.Survivor, UnitFaction faction = UnitFaction.Survivor)
        {
            var go = new GameObject(name);
            var unit = go.AddComponent<Unit>();
            unit.Role = role;
            unit.Faction = faction;
            unit.IsAlive = true;

            unit.Stats = go.AddComponent<UnitStats>();
            unit.Inventory = go.AddComponent<UnitInventory>();
            unit.Health = go.AddComponent<UnitHealth>();
            unit.Health.Owner = unit;
            unit.Health.CurrentHealth = health;
            unit.Health.MaxHealth = health;
            unit.Controller = go.AddComponent<UnitController>();

            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;

            go.transform.position = position;
            go.transform.forward = Vector3.forward;
            if (role != UnitRole.Zombie) UnitManager.Units.Add(unit);
            return unit;
        }

        private sealed class FakeLoot : IKoBodyLootService
        {
            public int OpenCount;
            public int Stacks = 10;

            public bool OpenLoot(Unit looter, Unit target)
            {
                OpenCount++;
                if (Stacks <= 0) return false;

                Stacks--;
                return true;
            }
        }

        private sealed class FakePresenter : IKoBodyChoicePresenter
        {
            public int Shows;

            public bool Show(Unit actor, Unit target, in InteractionCandidate candidate, in InteractionQuery query)
            {
                Shows++;
                return true;
            }
        }
    }
}
