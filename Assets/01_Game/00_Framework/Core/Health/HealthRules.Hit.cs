// ResolveHit: split damage into wound and stun, cripple limbs, knock out and crit.
namespace Zombera.Health
{
    public static partial class HealthRules
    {
        public static HitOutcome ResolveHit(VitalsState s, in HitInput hit, ref uint rng)
        {
            var outcome = new HitOutcome();
            if (s.IsDead || hit.Damage <= 0f)
            {
                outcome.Ignored = true;
                return outcome;
            }

            BodyPart part = hit.Part;
            if (part == BodyPart.None)
            {
                if (hit.Kind == WoundKind.Explosive)
                    return ResolveExplosive(s, hit, ref rng);
                HitStyle style = s.IsOut ? HitStyle.Downed : hit.Style;
                part = HitLocationRules.FromSwing(style, hit.AttackerSkill01, ref rng);
            }

            outcome.Part = part;
            if (s.IsOut) return ApplyWhileOut(s, hit, part, outcome);
            return ApplyConscious(s, hit, part, outcome, ref rng);
        }

        private static HitOutcome ApplyConscious(VitalsState s, in HitInput hit, BodyPart part,
            HitOutcome outcome, ref uint rng)
        {
            WoundProfile profile = WoundProfiles.Get(hit.Kind);
            float stunShare = StunShareFor(profile, part, hit.Kind);
            float wound = hit.Damage * (1f - stunShare);
            float stun = hit.Damage * stunShare;
            ApplyWoundAndStun(s, part, wound, stun, hit.Kind);

            float bleed = AddBleed(s, wound, profile, hit.BleedMultiplier, hit.AttackerSkill01);
            outcome.WoundDealt = wound;
            outcome.StunDealt = stun;
            outcome.BleedAdded = bleed;
            outcome.NewlyCrippledMask = ApplyCrippling(s, part);

            if (!IsDown(s)) return outcome;
            bool critEligible = BodyPartTable.IsVital(part) && s.PartHp(part) <= 0f;
            TryKnockout(s, hit, part, critEligible, ref outcome, ref rng);
            return outcome;
        }

        private static HitOutcome ApplyWhileOut(VitalsState s, in HitInput hit, BodyPart part,
            HitOutcome outcome)
        {
            WoundProfile profile = WoundProfiles.Get(hit.Kind);
            float stunShare = StunShareFor(profile, part, hit.Kind);
            float wound = hit.Damage * (1f - stunShare);
            float stun = hit.Damage * stunShare;
            float added = (wound + stun * HealthTuning.DownedStunAsWound) * profile.DownedMultiplier;

            int index = (int)part;
            s.Wound[index] += added;
            if (BodyPartTable.IsLimb(part)) SpillLimbWound(s, part);

            float bleed = AddBleed(s, added, profile, hit.BleedMultiplier, hit.AttackerSkill01);
            outcome.WoundDealt = added;
            outcome.StunDealt = 0f;
            outcome.BleedAdded = bleed;
            outcome.NewlyCrippledMask = ApplyCrippling(s, part);

            if (VitalWoundPastFloor(s, BodyPart.Head) || VitalWoundPastFloor(s, BodyPart.Torso))
                MarkDeath(s, DeathCause.DamageWhileOut, ref outcome);
            return outcome;
        }

        private static HitOutcome ResolveExplosive(VitalsState s, in HitInput hit, ref uint rng)
        {
            var outcome = new HitOutcome { Part = BodyPart.Torso };
            WoundProfile profile = WoundProfiles.Get(hit.Kind);
            float bleedMult = BleedMultiplier(hit.BleedMultiplier);

            bool wasOut = s.IsOut;
            ApplyExplosiveShares(s, hit, profile, bleedMult, wasOut, ref outcome);
            if (wasOut)
            {
                if (VitalWoundPastFloor(s, BodyPart.Head) || VitalWoundPastFloor(s, BodyPart.Torso))
                    MarkDeath(s, DeathCause.DamageWhileOut, ref outcome);
                return outcome;
            }

            bool anyVitalDown = s.PartHp(BodyPart.Head) <= 0f || s.PartHp(BodyPart.Torso) <= 0f;
            if (anyVitalDown || IsDown(s))
                TryKnockout(s, hit, BodyPart.Torso, anyVitalDown, ref outcome, ref rng);
            return outcome;
        }

        private static void ApplyExplosiveShares(VitalsState s, in HitInput hit, WoundProfile profile,
            float bleedMult, bool wasOut, ref HitOutcome outcome)
        {
            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                BodyPart part = ExplosiveOrder(i);
                float damage = hit.Damage * HitLocationRules.ExplosiveShare(part);
                float wound = damage * (1f - profile.StunShare);
                float stun = damage * profile.StunShare;
                if (wasOut)
                    ApplyExplosivePartOut(s, part, wound, stun, profile, bleedMult,
                        hit.AttackerSkill01, ref outcome);
                else
                    ApplyExplosivePartConscious(s, hit, part, wound, stun, profile, bleedMult, ref outcome);
            }
        }

        private static void ApplyExplosivePartOut(VitalsState s, BodyPart part, float wound,
            float stun, WoundProfile profile, float bleedMult, float attackerSkill01,
            ref HitOutcome outcome)
        {
            float added = (wound + stun * HealthTuning.DownedStunAsWound)
                * profile.DownedMultiplier;
            s.Wound[(int)part] += added;
            if (BodyPartTable.IsLimb(part)) SpillLimbWound(s, part);
            outcome.WoundDealt += added;
            outcome.BleedAdded += AddBleed(s, added, profile, bleedMult, attackerSkill01);
            outcome.NewlyCrippledMask |= ApplyCrippling(s, part);
        }

        private static void ApplyExplosivePartConscious(VitalsState s, in HitInput hit, BodyPart part,
            float wound, float stun, WoundProfile profile, float bleedMult, ref HitOutcome outcome)
        {
            ApplyWoundAndStun(s, part, wound, stun, hit.Kind);
            outcome.WoundDealt += wound;
            outcome.StunDealt += stun;
            outcome.BleedAdded += AddBleed(s, wound, profile, bleedMult, hit.AttackerSkill01);
            outcome.NewlyCrippledMask |= ApplyCrippling(s, part);
        }

        private static BodyPart ExplosiveOrder(int index)
        {
            switch (index)
            {
                case 0: return BodyPart.Torso;
                case 1: return BodyPart.Head;
                case 2: return BodyPart.LeftArm;
                case 3: return BodyPart.RightArm;
                case 4: return BodyPart.LeftLeg;
                default: return BodyPart.RightLeg;
            }
        }

        private static void TryKnockout(VitalsState s, in HitInput hit, BodyPart critPart,
            bool critEligible, ref HitOutcome outcome, ref uint rng)
        {
            if (outcome.Died) return;

            if (critEligible)
            {
                outcome.CritRolled = true;
                float chance = CriticalRules.Chance(hit.Kind, hit.AttackerSkill01,
                    critPart, hit.Intent, hit.ForceCrit);
                if (HealthRandom.Next01(ref rng) < chance)
                {
                    outcome.WasCrit = true;
                    MarkDeath(s, DeathCause.Critical, ref outcome);
                    return;
                }
            }

            ClampVitalWounds(s);
            KnockoutCause cause = KnockoutCause.Trauma;
            if (s.PartHp(BodyPart.Head) > 0f && s.PartHp(BodyPart.Torso) > 0f
                && s.Blood <= HealthTuning.KnockoutBlood)
                cause = KnockoutCause.BloodLoss;
            StartKnockout(s, cause);
            outcome.KnockedOut = true;
            outcome.KnockoutCause = cause;
        }

        private static void StartKnockout(VitalsState s, KnockoutCause cause)
        {
            s.IsOut = true;
            s.OutCause = cause;
            s.OutElapsed = 0f;
            s.GroggyLeft = 0f;
            s.OutMinSeconds = KnockoutMinimum(s);
        }

        private static float KnockoutMinimum(VitalsState s)
        {
            if (s.SecondsSinceWake < HealthTuning.RecentWakeWindow)
                return HealthMath.Lerp(HealthTuning.RecentKoMinL1,
                    HealthTuning.RecentKoMinL100, s.Con01);
            return HealthMath.Lerp(HealthTuning.FreshKoMinL1,
                HealthTuning.FreshKoMinL100, s.Con01);
        }

        private static void ClampVitalWounds(VitalsState s)
        {
            ClampVitalWound(s, BodyPart.Head);
            ClampVitalWound(s, BodyPart.Torso);
        }

        private static void ClampVitalWound(VitalsState s, BodyPart part)
        {
            float limit = DeathFloor(s, part) - HealthTuning.DeathFloorClampMargin;
            int index = (int)part;
            if (s.Wound[index] > limit) s.Wound[index] = limit;
        }

        private static bool IsDown(VitalsState s)
        {
            if (s.PartHp(BodyPart.Head) <= 0f) return true;
            if (s.PartHp(BodyPart.Torso) <= 0f) return true;
            return s.Blood <= HealthTuning.KnockoutBlood;
        }

        private static bool VitalWoundPastFloor(VitalsState s, BodyPart part)
        {
            return s.Wound[(int)part] >= DeathFloor(s, part);
        }

        private static float StunShareFor(WoundProfile profile, BodyPart part, WoundKind kind)
        {
            float share = profile.StunShare;
            if (part == BodyPart.Head && (kind == WoundKind.Blunt || kind == WoundKind.Unarmed))
            {
                share += HealthTuning.HeadStunBonus;
                if (share > 1f) share = 1f;
            }
            return share;
        }

        private static float AddBleed(VitalsState s, float wound, WoundProfile profile, float multiplier,
            float attackerSkill01)
        {
            float bleed = wound * profile.BleedPerWound * BleedMultiplier(multiplier);
            bleed *= 1f + HealthTuning.BleedSkillBonus * attackerSkill01;
            s.BleedRate += bleed;
            return bleed;
        }

        private static float BleedMultiplier(float value)
        {
            return value <= 0f ? 1f : value;
        }

        private static void ApplyWoundAndStun(VitalsState s, BodyPart part, float wound,
            float stun, WoundKind kind)
        {
            int index = (int)part;
            s.Wound[index] += wound;

            if (BodyPartTable.IsVital(part))
            {
                if (kind == WoundKind.Electric)
                    s.Stun[(int)BodyPart.Torso] += stun;
                else
                    s.Stun[index] += stun;
                return;
            }

            if (kind == WoundKind.Electric)
            {
                s.Stun[(int)BodyPart.Torso] += stun;
            }
            else
            {
                s.Stun[index] += stun * HealthTuning.LimbStunShare;
                s.Stun[(int)BodyPart.Torso] += stun * HealthTuning.LimbStunShare;
            }
            SpillLimbWound(s, part);
        }

        private static void SpillLimbWound(VitalsState s, BodyPart limb)
        {
            int index = (int)limb;
            float cap = HealthTuning.LimbWoundCapFactor * s.PartMax(limb);
            float excess = s.Wound[index] - cap;
            if (excess <= 0f) return;
            s.Wound[index] = cap;
            s.Wound[(int)BodyPart.Torso] += excess * HealthTuning.LimbSpillShare;
        }

        private static int ApplyCrippling(VitalsState s, BodyPart part)
        {
            if (!BodyPartTable.IsLimb(part)) return 0;
            int bit = 1 << (int)part;
            if (s.PartHp(part) > 0f) return 0;
            if ((s.CrippledMask & bit) != 0) return 0;
            s.CrippledMask |= bit;
            return bit;
        }

        private static void MarkDeath(VitalsState s, DeathCause cause, ref HitOutcome outcome)
        {
            s.IsDead = true;
            s.DeathCause = cause;
            outcome.Died = true;
            outcome.DeathCause = cause;
        }
    }
}
