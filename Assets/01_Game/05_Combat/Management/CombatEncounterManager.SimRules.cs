// Scope: Zombera.Sim Track B combat rules integration — 3D swept body-zone & supine knockdown contact,
// zero friendly-fire blade guard, second-rank polearm reach past front shields, 2v1/3v1 flank bonus,
// and crowd attack-slot coordination.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat.Melee;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace Zombera.Combat
{
    /// <summary>Result of validating a Unity melee sweep against Zombera.Sim's 3-capsule &amp; shield-plate geometry.</summary>
    public readonly struct SimContactEvaluation
    {
        public readonly bool Hit;
        public readonly bool Graze;
        public readonly bool BlockedByShield;
        public readonly BodyZone Zone;
        public readonly float ZoneDamageMultiplier;
        public readonly Vector3 ContactPoint;
        public readonly float DistanceToSurfaceM;

        public SimContactEvaluation(
            bool hit,
            bool graze,
            bool blockedByShield,
            BodyZone zone,
            float zoneDamageMultiplier,
            Vector3 contactPoint,
            float distanceToSurfaceM)
        {
            Hit = hit;
            Graze = graze;
            BlockedByShield = blockedByShield;
            Zone = zone;
            ZoneDamageMultiplier = zoneDamageMultiplier;
            ContactPoint = contactPoint;
            DistanceToSurfaceM = distanceToSurfaceM;
        }

        public static SimContactEvaluation Miss =>
            new SimContactEvaluation(false, false, false, BodyZone.None, 1f, Vector3.zero, 999f);
    }

    public sealed partial class CombatEncounterManager
    {
        [Header("Sim Combat Rules (Track B)")]
        [SerializeField] private bool enableSimContactAndFlankRules = true;
        [SerializeField] private bool enableFriendlyFireBladeGuard = true;
        [SerializeField] [Min(1f)] private float flankBonusMultiplier = 1.25f;
        [SerializeField] [Min(1f)] private float multiAttackerFlankBonusMultiplier = 1.38f;
        [SerializeField] [Min(0f)] private float secondRankPolearmExtraReachMeters = 0.65f;
        [SerializeField] [Min(1)] private int maxSimultaneousCrowdAttackers = 3;

        private const float SecondRankPolearmMinReachMeters = 1.95f;
        private const float SecondRankInterShieldLaneHalfWidthM = 0.30f;
        private const float SecondRankOverheadClearanceY = 1.48f;
        private const float FriendlyGuardQueryRadiusPadM = 0.50f;

        /// <summary>
        ///     Evaluates a swept 3D melee blade segment against a defender's 3-capsule body (standing or supine
        ///     knockdown hurtbox) and optional held shield guard plate via <see cref="BodyZoneContact"/>.
        /// </summary>
        public static SimContactEvaluation EvaluateSimBodyContact(
            Vector3 prevBase,
            Vector3 prevTip,
            Vector3 curBase,
            Vector3 curTip,
            bool hasPrev,
            Vector3 defenderRoot,
            float defenderYawDeg,
            bool defenderDown,
            float downProgress01 = -1f,
            bool defenderHoldingShieldGuard = false)
        {
            var simPrevBase = ToSimVec3(prevBase);
            var simPrevTip = ToSimVec3(prevTip);
            var simCurBase = ToSimVec3(curBase);
            var simCurTip = ToSimVec3(curTip);
            var simDefRoot = ToSimVec3(defenderRoot);

            if (defenderHoldingShieldGuard && !defenderDown)
            {
                var shieldContact = BodyZoneContact.TestSweptWeaponAgainstShieldGuard(
                    simPrevBase, simPrevTip, simCurBase, simCurTip, hasPrev, simDefRoot, defenderYawDeg);
                if (shieldContact.Hit)
                {
                    return new SimContactEvaluation(
                        true,
                        false,
                        true,
                        BodyZone.Torso,
                        1f,
                        FromSimVec3(shieldContact.ContactPoint),
                        shieldContact.DistanceToSurfaceM);
                }
            }

            var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                simPrevBase, simPrevTip, simCurBase, simCurTip, hasPrev,
                simDefRoot, defenderDown, defenderYawDeg, downProgress01);

            if (!contact.Hit && !contact.Graze) return SimContactEvaluation.Miss;

            var zoneMult = BodyZoneContact.ZoneDamageMultiplier(contact.Zone);
            return new SimContactEvaluation(
                contact.Hit,
                contact.Graze,
                false,
                contact.Zone,
                zoneMult,
                FromSimVec3(contact.ContactPoint),
                contact.DistanceToSurfaceM);
        }

        /// <summary>
        ///     Zero friendly-fire blade guard. Returns true if an intervening ally's 3-capsule body intersects the
        ///     blade segment. Second-rank polearms reaching over or cleanly through an inter-shield lane past
        ///     front-rank allies are permitted without risking friendly fire.
        /// </summary>
        public static bool EvaluateFriendlyBladeGuard(
            Vector3 attackerPos,
            Vector3 defenderPos,
            Vector3 bladeBase,
            Vector3 bladeTip,
            bool isSecondRankPolearm,
            IReadOnlyList<Vector3> allyRootPositions,
            IReadOnlyList<bool> allyDownStates = null)
        {
            if (allyRootPositions == null || allyRootPositions.Count == 0) return false;

            var simBase = ToSimVec3(bladeBase);
            var simTip = ToSimVec3(bladeTip);
            var atkToDef = new Vector2(defenderPos.x - attackerPos.x, defenderPos.z - attackerPos.z);
            var atkToDefLen = atkToDef.magnitude;
            var atkDir = atkToDefLen > 1e-4f ? atkToDef / atkToDefLen : Vector2.up;

            for (var i = 0; i < allyRootPositions.Count; i++)
            {
                var allyPos = allyRootPositions[i];
                var allyDown = allyDownStates != null && i < allyDownStates.Count && allyDownStates[i];
                if (IsAllyBlockingBlade(attackerPos, allyPos, allyDown, atkDir, atkToDefLen,
                        simBase, simTip, isSecondRankPolearm))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     Computes multi-combat flank damage bonus using <see cref="MeleeDefenseRules"/> block-arc geometry.
        ///     Strikes outside the defender's front block arc while at least one ally already engages the defender
        ///     receive the 2v1/3v1 flank multiplier.
        /// </summary>
        public static float ComputeFlankDamageMultiplier(
            Vector3 attackerPos,
            Vector3 defenderPos,
            Vector3 defenderForward,
            int otherAlliesEngagingDefender,
            out bool isFlank,
            float twoVsOneMultiplier = 1.25f,
            float threeVsOneMultiplier = 1.38f)
        {
            isFlank = false;
            if (otherAlliesEngagingDefender <= 0) return 1f;

            var toAttacker = attackerPos - defenderPos;
            var dot = MeleeDefenseRules.AttackDot(defenderForward.x, defenderForward.z, toAttacker.x, toAttacker.z);
            if (MeleeDefenseRules.IsWithinBlockArc(dot)) return 1f;

            isFlank = true;
            return otherAlliesEngagingDefender >= 2
                ? Mathf.Max(1f, threeVsOneMultiplier)
                : Mathf.Max(1f, twoVsOneMultiplier);
        }

        /// <summary>
        ///     Returns true if <paramref name="candidateAttacker"/> may take an active melee attack slot on
        ///     <paramref name="defender"/> without exceeding the coordinated crowd slot cap.
        /// </summary>
        public bool HasAvailableCrowdAttackSlot(Unit defender, Unit candidateAttacker, int maxSlotsOverride = -1)
        {
            if (defender == null || candidateAttacker == null) return false;

            var cap = maxSlotsOverride > 0 ? maxSlotsOverride : Mathf.Max(1, maxSimultaneousCrowdAttackers);
            var activeOpponents = 0;

            foreach (var pair in _encountersById)
            {
                var state = pair.Value;
                if (state == null) continue;

                Unit other = null;
                if (state.UnitA == defender) other = state.UnitB;
                else if (state.UnitB == defender) other = state.UnitA;
                if (other == null || !other.IsAlive) continue;
                if (other == candidateAttacker) return true;

                activeOpponents++;
                if (activeOpponents >= cap) return false;
            }

            return true;
        }

        /// <summary>
        ///     Grants second-rank polearm reach allowance when a polearm attacker strikes past a front-rank ally
        ///     toward a hostile target beyond the shield line.
        /// </summary>
        private float ResolveEffectiveSimMeleeReach(Unit attacker, Unit defender)
        {
            var baseReach = Mathf.Max(0.1f, ResolveMeleeReach(attacker));
            if (!enableSimContactAndFlankRules || !IsPolearmWeapon(attacker)) return baseReach;

            if (HasFrontRankAllyBetween(attacker, defender))
            {
                return baseReach + Mathf.Max(0f, secondRankPolearmExtraReachMeters);
            }

            return baseReach;
        }

        private bool IsFriendlyBladeBlocked(Unit attacker, Unit defender)
        {
            if (!enableFriendlyFireBladeGuard || attacker == null || defender == null) return false;
            if (attacker.Faction == defender.Faction) return true;

            var isPolearm = IsPolearmWeapon(attacker);
            var atkPos = attacker.transform.position;
            var defPos = defender.transform.position;
            BuildSyntheticBladeSegment(attacker, defender, isPolearm, out var bladeBase, out var bladeTip);

            var simBase = ToSimVec3(bladeBase);
            var simTip = ToSimVec3(bladeTip);
            var atkToDef = new Vector2(defPos.x - atkPos.x, defPos.z - atkPos.z);
            var atkToDefLen = atkToDef.magnitude;
            var atkDir = atkToDefLen > 1e-4f ? atkToDef / atkToDefLen : Vector2.up;

            foreach (var unit in _encounterIdByUnit.Keys)
            {
                if (unit == null || !unit.IsAlive || unit == attacker || unit == defender) continue;
                if (unit.Faction != attacker.Faction) continue;

                var allyPos = unit.transform.position;
                var sqrRange = (atkToDefLen + FriendlyGuardQueryRadiusPadM) * (atkToDefLen + FriendlyGuardQueryRadiusPadM);
                if ((allyPos - atkPos).sqrMagnitude > sqrRange) continue;

                if (IsAllyBlockingBlade(atkPos, allyPos, IsUnitKnockedDown(unit), atkDir, atkToDefLen,
                        simBase, simTip, isPolearm))
                {
                    return true;
                }
            }

            return false;
        }

        private float ComputeEncounterFlankMultiplier(Unit attacker, Unit defender)
        {
            if (!enableSimContactAndFlankRules || attacker == null || defender == null) return 1f;

            var otherAllies = CountOtherAlliesEngagingDefender(attacker, defender);
            return ComputeFlankDamageMultiplier(
                attacker.transform.position,
                defender.transform.position,
                defender.transform.forward,
                otherAllies,
                out _,
                flankBonusMultiplier,
                multiAttackerFlankBonusMultiplier);
        }

        private float EvaluateEncounterSimDamageScale(Unit attacker, Unit defender, CombatAttackStyle style)
        {
            if (!enableSimContactAndFlankRules || attacker == null || defender == null) return 1f;

            var scale = ComputeEncounterFlankMultiplier(attacker, defender);
            var isPolearm = IsPolearmWeapon(attacker);
            var defenderDown = IsUnitKnockedDown(defender);
            BuildSyntheticBladeSegment(attacker, defender, isPolearm, out var bladeBase, out var bladeTip);

            if (defenderDown && IsHeavyMeleeStyle(style))
            {
                // Heavy overhead/finisher strikes target the supine horizontal body cleanly.
                bladeTip = new Vector3(defender.transform.position.x, defender.transform.position.y + 0.24f, defender.transform.position.z);
            }

            var contact = EvaluateSimBodyContact(
                bladeBase, bladeTip, bladeBase, bladeTip, false,
                defender.transform.position, defender.transform.eulerAngles.y,
                defenderDown, defenderDown ? 1f : 0f, false);

            if (contact.Hit)
            {
                scale *= contact.ZoneDamageMultiplier;
            }

            return scale;
        }

        private int CountOtherAlliesEngagingDefender(Unit attacker, Unit defender)
        {
            var count = 0;
            foreach (var pair in _encountersById)
            {
                var state = pair.Value;
                if (state == null) continue;

                Unit other = null;
                if (state.UnitA == defender) other = state.UnitB;
                else if (state.UnitB == defender) other = state.UnitA;

                if (other == null || other == attacker || !other.IsAlive) continue;
                if (other.Faction == attacker.Faction) count++;
            }

            return count;
        }

        private bool HasFrontRankAllyBetween(Unit attacker, Unit defender)
        {
            if (attacker == null || defender == null) return false;

            var atkPos = attacker.transform.position;
            var defPos = defender.transform.position;
            var toDef = new Vector2(defPos.x - atkPos.x, defPos.z - atkPos.z);
            var dist = toDef.magnitude;
            if (dist <= 0.4f) return false;

            var dir = toDef / dist;
            foreach (var unit in _encounterIdByUnit.Keys)
            {
                if (unit == null || !unit.IsAlive || unit == attacker || unit == defender) continue;
                if (unit.Faction != attacker.Faction) continue;

                var toAlly = new Vector2(unit.transform.position.x - atkPos.x, unit.transform.position.z - atkPos.z);
                var along = Vector2.Dot(toAlly, dir);
                if (along <= 0.30f || along >= dist - 0.25f) continue;

                var perp = Mathf.Abs(toAlly.x * dir.y - toAlly.y * dir.x);
                if (perp <= 1.20f) return true;
            }

            return false;
        }

        private bool IsPolearmWeapon(Unit attacker)
        {
            var data = ResolveMeleeWeaponData(attacker);
            return data != null && data.reachMeters >= SecondRankPolearmMinReachMeters;
        }

        private static bool IsUnitKnockedDown(Unit unit)
        {
            if (unit == null) return false;
            var knockout = unit.GetComponent<UnitKnockout>();
            return knockout != null && knockout.IsOut;
        }

        private void BuildSyntheticBladeSegment(
            Unit attacker,
            Unit defender,
            bool isPolearm,
            out Vector3 bladeBase,
            out Vector3 bladeTip)
        {
            var atkPos = attacker.transform.position;
            var defPos = defender.transform.position;
            var horiz = new Vector3(defPos.x - atkPos.x, 0f, defPos.z - atkPos.z);
            var dir = horiz.sqrMagnitude > 1e-4f ? horiz.normalized : attacker.transform.forward;
            var reach = ResolveMeleeReach(attacker);
            var height = isPolearm ? 1.50f : 1.15f;
            var targetY = IsUnitKnockedDown(defender) ? defPos.y + 0.24f : defPos.y + height;

            bladeBase = atkPos + Vector3.up * height + dir * 0.22f;
            bladeTip = new Vector3(atkPos.x + dir.x * reach, targetY, atkPos.z + dir.z * reach);
        }

        private static bool IsAllyBlockingBlade(
            Vector3 attackerPos,
            Vector3 allyPos,
            bool allyDown,
            Vector2 atkDir,
            float atkToDefLen,
            SimVec3 simBase,
            SimVec3 simTip,
            bool isSecondRankPolearm)
        {
            var toAlly = new Vector2(allyPos.x - attackerPos.x, allyPos.z - attackerPos.z);
            var along = Vector2.Dot(toAlly, atkDir);
            if (along <= 0.15f || along >= atkToDefLen) return false;

            if (isSecondRankPolearm)
            {
                var lat = Mathf.Abs(toAlly.x * atkDir.y - toAlly.y * atkDir.x);
                var avgBladeY = 0.5f * (simBase.y + simTip.y);
                if (lat >= SecondRankInterShieldLaneHalfWidthM || avgBladeY >= allyPos.y + SecondRankOverheadClearanceY)
                {
                    return false;
                }
            }

            var contact = BodyZoneContact.TestSweptWeaponAgainstDefender(
                simBase, simTip, simBase, simTip, false, ToSimVec3(allyPos), allyDown);
            return contact.Hit;
        }

        private static SimVec3 ToSimVec3(Vector3 v) => new SimVec3(v.x, v.y, v.z);
        private static Vector3 FromSimVec3(SimVec3 v) => new Vector3(v.x, v.y, v.z);
    }
}
