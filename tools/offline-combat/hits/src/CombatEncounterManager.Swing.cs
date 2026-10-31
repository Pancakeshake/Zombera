using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Factions;

namespace Zombera.Combat
{
    /// <summary>
    ///     The manager's swing ownership: encounter rounds and direct UnitCombat requests both ask this clock
    ///     before anything is rolled, both announce the style the listener must play, and both resolve through
    ///     the same hit path in .Resolution.cs.
    /// </summary>
    public sealed partial class CombatEncounterManager
    {
        private readonly Dictionary<int, DirectSwingState> _directSwingsByUnit = new();
        private readonly List<int> _directSwingKeysBuffer = new(8);

        /// <summary>True while <paramref name="unit" /> still owns an unfinished swing.</summary>
        public bool IsUnitSwinging(Unit unit)
        {
            return unit != null && _swingClock.IsSwinging(unit.GetInstanceID(), Time.time);
        }

        /// <summary>
        ///     Direct unarmed attack against a Unit. Refused while the unit is already swinging, otherwise the
        ///     manager begins the swing, announces it, and applies damage at its contact offset — never at call time.
        /// </summary>
        public bool TryRequestSwing(Unit attacker, Unit defender)
        {
            if (attacker == null || defender == null || attacker == defender) return false;
            if (!attacker.IsAlive || !defender.IsAlive) return false;
            if (!FactionManager.AreUnitsHostile(attacker, defender)) return false;

            var unitKey = attacker.GetInstanceID();
            var profile = ResolveSwingProfile(attacker);
            if (!_swingClock.TryBeginSwing(unitKey, Time.time, profile.SwingSeconds, profile.HitAtSeconds,
                    out var ticket))
                return false;

            var result = ResolveAttack(attacker, defender);
            _directSwingsByUnit[unitKey] = new DirectSwingState
            {
                Attacker = attacker,
                Defender = defender,
                Target = defender.Health,
                Result = result,
                AttackStyle = profile.Style,
                Profile = profile,
                ResolveAt = ticket.HitAt,
                SwingStartedAt = ticket.StartedAt,
                SwingEndsAt = ticket.EndsAt
            };

            PublishWindup(0, attacker, defender, result.HitChance01, profile);
            return true;
        }

        /// <summary>
        ///     Direct swing whose damage stays on the shipped path: an armed melee hit calls
        ///     WeaponSystem.TryAttackTarget, and a non-Unit unarmed hit calls the attacker's fallback. The manager
        ///     owns only the clock and the announcement.
        /// </summary>
        public bool TryRequestDirectSwing(Unit attacker, IDamageable target, Func<bool> applyHit)
        {
            if (attacker == null || target == null || applyHit == null) return false;
            if (!attacker.IsAlive || target.IsDead) return false;

            var unitKey = attacker.GetInstanceID();
            var profile = ResolveSwingProfile(attacker);
            if (!_swingClock.TryBeginSwing(unitKey, Time.time, profile.SwingSeconds, profile.HitAtSeconds,
                    out var ticket))
                return false;

            var defender = target is Component targetComponent
                ? targetComponent.GetComponent<Unit>()
                : null;

            _directSwingsByUnit[unitKey] = new DirectSwingState
            {
                Attacker = attacker,
                Defender = defender,
                Target = target,
                ApplyHit = applyHit,
                AttackStyle = profile.Style,
                Profile = profile,
                ResolveAt = ticket.HitAt,
                SwingStartedAt = ticket.StartedAt,
                SwingEndsAt = ticket.EndsAt
            };

            PublishWindup(0, attacker, defender, 0f, profile);
            return true;
        }

        /// <summary>Resolves direct-route hits whose contact offset has elapsed. Called from Update every frame.</summary>
        private void ProcessPendingDirectSwings()
        {
            if (_directSwingsByUnit.Count == 0) return;

            _directSwingKeysBuffer.Clear();
            foreach (var pair in _directSwingsByUnit) _directSwingKeysBuffer.Add(pair.Key);

            var now = Time.time;
            foreach (var unitKey in _directSwingKeysBuffer)
            {
                if (!_directSwingsByUnit.TryGetValue(unitKey, out var pending)) continue;
                if (now < pending.ResolveAt) continue;

                if (now > pending.SwingEndsAt + 1e-4f || pending.Attacker == null || !pending.Attacker.IsAlive)
                {
                    _directSwingsByUnit.Remove(unitKey);
                    continue;
                }

                if (!ResolveDirectSwing(pending)) _directSwingsByUnit.Remove(unitKey);
            }
        }

        /// <summary>Resolves one hit of a direct swing; returns true while that swing still has hits left.</summary>
        private bool ResolveDirectSwing(DirectSwingState pending)
        {
            var hitIndex = pending.HitIndex;
            if (pending.ApplyHit == null)
            {
                if (pending.Defender == null || !pending.Defender.IsAlive) return false;
                ApplyResolvedAttack(0, pending.Attacker, pending.Defender, pending.Result, pending.Profile,
                    hitIndex);
            }
            else if (!ResolveDirectApplyHit(pending, hitIndex))
            {
                return false;
            }

            if (pending.Defender != null && !pending.Defender.IsAlive) return false;
            if (pending.Target != null && pending.Target.IsDead) return false;

            pending.HitIndex++;
            if (pending.HitIndex >= pending.Profile.HitCount) return false;

            pending.ResolveAt = pending.SwingStartedAt + pending.Profile.HitAtSecondsFor(pending.HitIndex);
            return pending.ResolveAt <= pending.SwingEndsAt + 1e-4f;
        }

        /// <summary>
        ///     The weapon/fallback path keeps its shipped damage: ApplyHit runs on the FIRST hit only, so the
        ///     split applies only to manager-computed damage. Follow-ups still publish their own resolved event.
        /// </summary>
        private static bool ResolveDirectApplyHit(DirectSwingState pending, int hitIndex)
        {
            var health = pending.Target as UnitHealth;
            var before = health != null ? health.CurrentHealth : 0f;
            var didHit = hitIndex > 0 || pending.ApplyHit();
            var damage = hitIndex == 0 && health != null ? Mathf.Max(0f, before - health.CurrentHealth) : 0f;
            if (!didHit) return false;

            CoreEventBus.PublishGlobal(new CombatTickResolvedEvent
            {
                EncounterId = 0,
                Attacker = pending.Attacker,
                Defender = pending.Defender,
                AttackStyle = pending.AttackStyle,
                PreferredReactionArea = CombatSwingCatalog.ReactionAreaFor(pending.AttackStyle,
                    pending.Profile.HitAtSecondsFor(hitIndex)),
                DidHit = true,
                Damage = damage
            });
            return true;
        }

        /// <summary>
        ///     Picks the ACTUAL clip: zombie Scratch 80% / Bite 20%, the player/survivor weighted unarmed pool, or
        ///     the player's sword link (link 0 unless the 0.65 s combo window applies). One seeded roll per windup.
        /// </summary>
        private CombatSwingProfile ResolveSwingProfile(Unit attacker)
        {
            // The row's user-picked contact fraction wins; the serialized manager tunable is only the fallback
            // for a style the catalog does not know.
            if (attacker.Faction == UnitFaction.Zombie || attacker.Role == UnitRole.Zombie)
            {
                var zombieStyle = CombatSwingCatalog.SelectZombieStyle(UnityEngine.Random.value);
                return CombatSwingCatalog.For(CombatSwingCatalog.ZombieKindFor(zombieStyle), zombieStyle,
                    attackHitFraction);
            }

            if (attacker.Role != UnitRole.Player)
            {
                var survivorStyle = CombatSwingCatalog.SelectUnarmedStyle(UnityEngine.Random.value);
                return CombatSwingCatalog.For(CombatSwingAttackerKind.SurvivorUnarmed, survivorStyle,
                    attackHitFraction);
            }

            if (HasMeleeWeapon(attacker))
            {
                var swordStyle = ResolveSwordStyle();
                return CombatSwingCatalog.For(CombatSwingAttackerKind.PlayerSword, swordStyle,
                    attackHitFraction);
            }

            var playerStyle = CombatSwingCatalog.SelectUnarmedStyle(UnityEngine.Random.value);
            return CombatSwingCatalog.For(CombatSwingAttackerKind.PlayerUnarmed, playerStyle, attackHitFraction);
        }

        private static bool HasMeleeWeapon(Unit attacker)
        {
            var weapons = attacker.GetComponent<WeaponSystem>();
            return weapons != null && weapons.EquippedWeapon != null
                   && weapons.EquippedWeapon.weaponCategory == WeaponCategory.Melee;
        }

        private CombatAttackStyle ResolveSwordStyle()
        {
            var now = Time.time;
            _swordLinkIndex = now - _lastSwordSwingAt <= swordComboWindowSeconds
                ? (_swordLinkIndex < 3 ? _swordLinkIndex + 1 : 3)
                : 0;
            _lastSwordSwingAt = now;
            return CombatSwingCatalog.SwordStyleForLink(_swordLinkIndex);
        }

        private sealed class DirectSwingState
        {
            public Unit Attacker;
            public Unit Defender;
            public IDamageable Target;
            public CombatResult Result;
            public Func<bool> ApplyHit;
            public CombatAttackStyle AttackStyle;
            public CombatSwingProfile Profile;
            public int HitIndex;
            public float ResolveAt;
            public float SwingStartedAt;
            public float SwingEndsAt;
        }
    }
}
