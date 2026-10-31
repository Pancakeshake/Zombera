#region

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Combat
{
    public enum CombatAttackStyle
    {
        Unknown = 0,
        Jab = 1,
        Cross = 2,
        Hook = 3,
        Uppercut = 4,
        Knee = 5,
        LowKick = 6,
        Combo = 7,

        /// <summary>A swing with an edged weapon. Chosen whenever a melee weapon is actually held.</summary>
        /// <remarks>
        ///     APPENDED, not inserted: the earlier members are persisted as integers in attack-presentation
        ///     records and reaction timelines, so the existing values must not shift.
        /// </remarks>
        SwordSlash = 8,

        // The remaining members are also APPENDED. CombatEncounterManager must name the actual clip it chose,
        // because the animation listener plays the announced style; a single SwordSlash value cannot distinguish
        // a 0.367 s link 0 from a 1.667 s link D, and there was no zombie style at all before.
        SwordLightB = 9,
        SwordLightC = 10,
        SwordLightD = 11,
        ZombieBite = 12,
        ZombieScratch = 13
    }

    public enum CombatReactionArea
    {
        Default = 0,
        Chest = 1,
        Head = 2,
        ShoulderLeft = 3,
        ShoulderRight = 4,
        Stomach = 5,
        Legs = 6
    }

    /// <summary>
    ///     Tracks per-encounter attack presentation selections so attack animation style
    ///     can drive defender hit-reaction targeting.
    /// </summary>
    public static class CombatAttackPresentationRegistry
    {
        private static readonly Dictionary<AttackExchangeKey, PendingSelection> PendingSelections = new(64);

        private static readonly Dictionary<int, PendingReactionHint> PendingReactionHints = new(64);

        private static readonly List<AttackExchangeKey> SelectionCleanupBuffer = new(32);
        private static readonly List<int> ReactionHintCleanupBuffer = new(32);

        public static void RegisterSelection(
            int encounterId,
            Unit attacker,
            Unit defender,
            CombatAttackStyle attackStyle,
            CombatReactionArea preferredReactionArea,
            float ttlSeconds = 1f)
        {
            // Encounter id 0 is the manager's direct-route pseudo-encounter. It must register too, or a
            // UnitCombat-requested swing has no announced style for the resolve side to consume.
            if (encounterId < 0 || attacker == null || defender == null) return;

            CleanupExpiredSelections();

            var safeTtl = Mathf.Max(0.05f, ttlSeconds);
            var key = new AttackExchangeKey(encounterId, attacker.GetInstanceID(), defender.GetInstanceID());

            PendingSelections[key] = new PendingSelection
            {
                AttackStyle = attackStyle,
                PreferredReactionArea = NormalizeReactionArea(preferredReactionArea),
                ExpiresAt = Time.time + safeTtl
            };
        }

        public static bool TryConsumeSelection(
            int encounterId,
            Unit attacker,
            Unit defender,
            out CombatAttackStyle attackStyle,
            out CombatReactionArea preferredReactionArea)
        {
            attackStyle = CombatAttackStyle.Unknown;
            preferredReactionArea = CombatReactionArea.Chest;

            if (encounterId < 0 || attacker == null || defender == null) return false;

            CleanupExpiredSelections();

            var key = new AttackExchangeKey(encounterId, attacker.GetInstanceID(), defender.GetInstanceID());
            if (!PendingSelections.Remove(key, out var pending)) return false;

            attackStyle = pending.AttackStyle;
            preferredReactionArea = NormalizeReactionArea(pending.PreferredReactionArea);
            return true;
        }

        /// <summary>
        ///     Records the hit about to land. It is written before the damage is applied, so the reaction reads
        ///     THIS hit's area, damage and stun chance — the resolved event is published afterwards and its cache
        ///     still holds the previous hit's numbers.
        /// </summary>
        public static void RegisterIncomingReactionHint(Unit defender, CombatReactionArea preferredReactionArea,
            float damage = 0f, float stunChance01 = 0f, float ttlSeconds = 0.5f)
        {
            if (defender == null) return;

            CleanupExpiredReactionHints();

            var safeTtl = Mathf.Max(0.05f, ttlSeconds);
            PendingReactionHints[defender.GetInstanceID()] = new PendingReactionHint
            {
                PreferredReactionArea = NormalizeReactionArea(preferredReactionArea),
                Damage = Mathf.Max(0f, damage),
                StunChance01 = Mathf.Clamp01(stunChance01),
                ExpiresAt = Time.time + safeTtl
            };
        }

        public static bool TryConsumeIncomingReactionHint(Unit defender, out CombatReactionArea preferredReactionArea)
        {
            return TryConsumeIncomingReactionHint(defender, out preferredReactionArea, out _, out _);
        }

        public static bool TryConsumeIncomingReactionHint(Unit defender, out CombatReactionArea preferredReactionArea,
            out float damage, out float stunChance01)
        {
            preferredReactionArea = CombatReactionArea.Default;
            damage = 0f;
            stunChance01 = 0f;

            if (defender == null) return false;

            CleanupExpiredReactionHints();

            var defenderId = defender.GetInstanceID();
            if (!PendingReactionHints.Remove(defenderId, out var pending)) return false;
            preferredReactionArea = NormalizeReactionArea(pending.PreferredReactionArea);
            damage = pending.Damage;
            stunChance01 = pending.StunChance01;
            return true;
        }

        public static void ClearEncounter(int encounterId)
        {
            if (encounterId < 0 || PendingSelections.Count == 0) return;

            SelectionCleanupBuffer.Clear();
            foreach (var pair in PendingSelections)
                if (pair.Key.EncounterId == encounterId)
                    SelectionCleanupBuffer.Add(pair.Key);

            foreach (var key in SelectionCleanupBuffer) PendingSelections.Remove(key);
        }

        private static CombatReactionArea NormalizeReactionArea(CombatReactionArea preferredReactionArea)
        {
            return preferredReactionArea == CombatReactionArea.Default
                ? CombatReactionArea.Chest
                : preferredReactionArea;
        }

        private static void CleanupExpiredSelections()
        {
            if (PendingSelections.Count == 0) return;

            var now = Time.time;
            SelectionCleanupBuffer.Clear();

            foreach (var pair in PendingSelections)
                if (pair.Value.ExpiresAt <= now)
                    SelectionCleanupBuffer.Add(pair.Key);

            foreach (var key in SelectionCleanupBuffer) PendingSelections.Remove(key);
        }

        private static void CleanupExpiredReactionHints()
        {
            if (PendingReactionHints.Count == 0) return;

            var now = Time.time;
            ReactionHintCleanupBuffer.Clear();

            foreach (var pair in PendingReactionHints)
                if (pair.Value.ExpiresAt <= now)
                    ReactionHintCleanupBuffer.Add(pair.Key);

            foreach (var key in ReactionHintCleanupBuffer)
                PendingReactionHints.Remove(key);
        }

        private readonly struct AttackExchangeKey : IEquatable<AttackExchangeKey>
        {
            public readonly int EncounterId;
            private readonly int _attackerInstanceId;
            private readonly int _defenderInstanceId;

            public AttackExchangeKey(int encounterId, int attackerInstanceId, int defenderInstanceId)
            {
                EncounterId = encounterId;
                _attackerInstanceId = attackerInstanceId;
                _defenderInstanceId = defenderInstanceId;
            }

            public bool Equals(AttackExchangeKey other)
            {
                return EncounterId == other.EncounterId
                       && _attackerInstanceId == other._attackerInstanceId
                       && _defenderInstanceId == other._defenderInstanceId;
            }

            public override bool Equals(object obj)
            {
                return obj is AttackExchangeKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    var hash = EncounterId;
                    hash = (hash * 397) ^ _attackerInstanceId;
                    hash = (hash * 397) ^ _defenderInstanceId;
                    return hash;
                }
            }
        }

        private struct PendingSelection
        {
            public CombatAttackStyle AttackStyle;
            public CombatReactionArea PreferredReactionArea;
            public float ExpiresAt;
        }

        private struct PendingReactionHint
        {
            public CombatReactionArea PreferredReactionArea;
            public float Damage;
            public float StunChance01;
            public float ExpiresAt;
        }
    }
}