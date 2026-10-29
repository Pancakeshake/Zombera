// StealthActions — building the pure rule contexts out of the live Unity world (levels, awareness, light, posture,
// target type, bystanders). No rolls and no side effects happen here; every method is a read.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Factions;
using Zombera.Perception;
using Zombera.Systems;

namespace Zombera.AI.Perception.Actions
{
    public static partial class StealthActions
    {
        /// <summary>Bystanders closer than this make a pickpocket easier (crowd cover).</summary>
        public const float BystanderRadiusMeters = 3f;

        private static readonly List<Unit> _bystanderBuffer = new(16);

        private static TakedownContext BuildTakedownContext(
            Unit attacker,
            Unit target,
            TakedownMode mode,
            TakedownWeaponClass weapon,
            PerceptionTuning tuning)
        {
            var perception = PerceptionService.Instance;
            return new TakedownContext
            {
                TakedownLevel = SkillLevel(attacker, UnitSkillType.Takedown),
                TargetPerceptionLevel = TargetPerceptionLevel(target),
                TargetAwareness = perception != null ? perception.StateOf(target, attacker) : AwarenessState.Unaware,
                TargetType = ResolveTargetType(target),
                Mode = mode,
                Weapon = weapon,
                AttackerPosture = ToPosture(attacker.Stats),
                AttackerPos = ToPVec2(attacker.transform.position),
                TargetPos = ToPVec2(target.transform.position),
                TargetFacingYaw = YawDegrees(target.transform.forward),
                WeaponReach = ResolveReach(attacker),
                TargetDowned = IsTargetDowned(target),
                TargetHostile = FactionManager.AreUnitsHostile(attacker, target),
                Light01 = SampleLight(target.transform.position)
            };
        }

        private static TheftContext BuildPickpocketContext(Unit thief, Unit victim, PerceptionTuning tuning)
        {
            var perception = PerceptionService.Instance;
            var victimPosition = victim.transform.position;
            return new TheftContext
            {
                Kind = TheftKind.Pickpocket,
                ThievingLevel = SkillLevel(thief, UnitSkillType.Thieving),
                Light01 = SampleLight(victimPosition),
                VictimPerceptionLevel = TargetPerceptionLevel(victim),
                VictimAwareness = perception != null ? perception.StateOf(victim, thief) : AwarenessState.Unaware,
                ThiefBehindVictim = PickpocketRules.IsBehind(
                    ToPVec2(victimPosition),
                    YawDegrees(victim.transform.forward),
                    ToPVec2(thief.transform.position),
                    tuning),
                ThiefCrouched = ToPosture(thief.Stats) != PerceptionPosture.Upright,
                BystandersNearVictim = CountBystanders(victimPosition, thief, victim),
                BestWitnessVisibility01 = perception != null ? perception.MaxVisibilityOf(thief) : 0f,
                PlayerOwnedHouse = false
            };
        }

        private static TheftContext BuildCivilianPickpocketContext(
            Unit thief,
            in CivilianProbe civilian,
            PerceptionTuning tuning)
        {
            var perception = PerceptionService.Instance;
            return new TheftContext
            {
                Kind = TheftKind.Pickpocket,
                ThievingLevel = SkillLevel(thief, UnitSkillType.Thieving),
                Light01 = SampleLight(civilian.Position),
                VictimPerceptionLevel = CivilianPerceptionLevel(civilian.PersonId, civilian.Id),
                VictimAwareness = AwarenessState.Unaware,
                ThiefBehindVictim = PickpocketRules.IsBehind(
                    ToPVec2(civilian.Position),
                    civilian.FacingYaw,
                    ToPVec2(thief.transform.position),
                    tuning),
                ThiefCrouched = ToPosture(thief.Stats) != PerceptionPosture.Upright,
                BystandersNearVictim = CountBystanders(civilian.Position, thief, null),
                BestWitnessVisibility01 = perception != null ? perception.MaxVisibilityOf(thief) : 0f,
                PlayerOwnedHouse = false
            };
        }

        /// <summary>
        ///     A civilian's Perception from the population's storage-free roll. PersonStats may be absent or an
        ///     anonymous id; then a seeded level is derived from (world seed, civilian id) so the number is stable.
        /// </summary>
        private static int CivilianPerceptionLevel(int personId, int civilianId)
        {
            return CivilianPerceptionRules.Resolve(personId, civilianId, CurrentWorldSeed);
        }

        private static TakedownTargetType ResolveTargetType(Unit target)
        {
            if (target.Role == UnitRole.Zombie)
                return IsHeavyZombie(target) ? TakedownTargetType.HeavyZombie : TakedownTargetType.Zombie;

            // Armed guard: a non-player human carrying a ranged weapon. Zombies and the player's own units never
            // count, and the check is a cached component lookup (not a per-frame scan).
            return IsArmedGuard(target) ? TakedownTargetType.ArmedGuard : TakedownTargetType.Civilian;
        }

        private static bool IsArmedGuard(Unit target)
        {
            switch (target.Role)
            {
                case UnitRole.Player:
                case UnitRole.SquadMember:
                case UnitRole.Zombie:
                    return false;
            }

            var weapons = target.GetComponent<WeaponSystem>();
            return weapons != null && weapons.IsRangedWeaponEquipped;
        }

        /// <summary>
        ///     No ZombieType "heavy" flag exists in WT (ZombieType carries only spawn / perception / aggression data),
        ///     so heaviness is a serialized name hint matched against the body's name instead.
        /// </summary>
        private static bool IsHeavyZombie(Unit target)
        {
            var names = _heavyZombieNames;
            if (names == null || names.Length == 0) return false;

            var bodyName = target.name;
            for (var i = 0; i < names.Length; i++)
            {
                var hint = names[i];
                if (string.IsNullOrEmpty(hint)) continue;
                if (bodyName.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        private static bool IsTargetDowned(Unit target)
        {
            var query = _downedQuery;
            return query != null ? query.IsDowned(target) : HealthDownedQuery.Instance.IsDowned(target);
        }

        private static int SkillLevel(Unit unit, UnitSkillType skill)
        {
            return unit.Stats != null ? unit.Stats.GetSkillLevel(skill) : UnitStats.MinSkillLevel;
        }

        private static int TargetPerceptionLevel(Unit target)
        {
            if (target.Role == UnitRole.Zombie) return UnitStats.MinSkillLevel;
            return target.Stats != null ? target.Stats.GetStatValue(UnitStatKey.Perception) : UnitStats.MinSkillLevel;
        }

        private static PerceptionPosture ToPosture(UnitStats stats)
        {
            var posture = stats != null ? (int)stats.CurrentPosture : (int)PostureState.Upright;
            if (posture < (int)PerceptionPosture.Upright) return PerceptionPosture.Upright;
            if (posture > (int)PerceptionPosture.Crawling) return PerceptionPosture.Crawling;
            return (PerceptionPosture)posture;
        }

        private static int CountBystanders(Vector3 position, Unit thief, Unit victim)
        {
            var count = 0;
            var manager = UnitManager.Instance;
            if (manager != null)
            {
                _bystanderBuffer.Clear();
                manager.FindNearbyUnits(position, BystanderRadiusMeters, _bystanderBuffer);
                for (var i = 0; i < _bystanderBuffer.Count; i++)
                {
                    var candidate = _bystanderBuffer[i];
                    if (candidate == null || candidate == thief || candidate == victim) continue;
                    if (!candidate.IsAlive) continue;
                    count++;
                }
            }

            var adapter = _civilianAdapter;
            if (adapter != null) count += adapter.CountCiviliansNear(position, BystanderRadiusMeters);
            return count;
        }

        private static float SampleLight(Vector3 position)
        {
            var perception = PerceptionService.Instance;
            if (perception != null) return perception.SampleLight01(position);
            return LightModel.AmbientAt(12f, false, CurrentTuning);
        }

        private static PVec2 ToPVec2(Vector3 position)
        {
            return new PVec2(position.x, position.z);
        }

        private static float YawDegrees(Vector3 forward)
        {
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }
    }
}
