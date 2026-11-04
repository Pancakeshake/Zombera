using UnityEngine;

namespace Zombera.Characters
{
    /// <summary>
    ///     The public XP entry points. Systems award experience by calling a <c>Record*</c> method
    ///     here rather than by touching levels directly, so every trigger is discoverable in one file.
    /// </summary>
    /// <remarks>
    ///     Attributes are trained by LIVING (carrying, sprinting, taking damage, eating); skills are
    ///     trained by DOING THE JOB. That distinction is the whole basis of the tier split, and it is
    ///     visible directly below: the first block's triggers are things that happen to a body, the
    ///     second block's are things a worker was assigned to do.
    /// </remarks>
    public sealed partial class UnitStats
    {
        // ── Tier 1 — attributes, trained by living ───────────────────────────────────────────

        public void RecordWeightTrainingRep(float intensity = 1f)
        {
            var clampedIntensity = Mathf.Max(0.1f, intensity);
            AddExperienceInternal(UnitStatKey.Strength, GetStrengthWeightTrainingXpRate() * clampedIntensity);
        }

        public void RecordHeavyCarryWalkDistance(float distanceMeters, float carryRatio01)
        {
            if (distanceMeters <= 0f) return;
            var normalizedCarryRatio = Mathf.Clamp01(carryRatio01);
            if (normalizedCarryRatio < heavyCarryThreshold01) return;
            var overload = Mathf.InverseLerp(heavyCarryThreshold01, 1f, normalizedCarryRatio);
            var xpMultiplier = Mathf.Lerp(0.5f, 1.5f, overload);
            AddExperienceInternal(UnitStatKey.Strength,
                distanceMeters * GetStrengthHeavyCarryXpRate() * xpMultiplier);
        }

        public void RecordWeightedCombatHit(bool armed)
        {
            var xp = GetStrengthCombatHitXpRate();
            if (!armed) xp *= weightedUnarmedXpMultiplier;
            LogXpDebug(UnitStatKey.Strength, $"RecordWeightedCombatHit armed={armed} xp={xp:0.###}");
            AddExperienceInternal(UnitStatKey.Strength, xp);
        }

        /// <summary>
        ///     Awards Constitution for damage survived.
        /// </summary>
        /// <remarks>
        ///     Previously awarded BOTH Toughness and Constitution, from separate rates, off the same
        ///     damage number — which is the clearest evidence that the two stats were one concept.
        ///     Toughness no longer accrues experience; it is derived from Constitution.
        /// </remarks>
        public void RecordDamageTaken(float damageAmount)
        {
            if (damageAmount <= 0f) return;
            var rate = GetConstitutionDamageXpRate();
            LogXpDebug(UnitStatKey.Constitution,
                $"RecordDamageTaken damage={damageAmount:0.###} constitutionRate={rate:0.###}");
            AddExperienceInternal(UnitStatKey.Constitution, damageAmount * rate);
        }

        public void RecordMealConsumed(float quality = 1f)
        {
            AddExperienceInternal(UnitStatKey.Constitution, GetConstitutionMealXpRate() * Mathf.Max(0.1f, quality));
        }

        public void RecordVitaminConsumed()
        {
            AddExperienceInternal(UnitStatKey.Constitution, GetConstitutionVitaminXpRate());
        }

        public void RecordSprintDistance(float distanceMeters)
        {
            if (distanceMeters <= 0f) return;
            AddExperienceInternal(UnitStatKey.Agility, distanceMeters * GetAgilitySprintXpRate());
        }

        public void RecordExertionTime(float seconds)
        {
            if (seconds <= 0f) return;
            AddExperienceInternal(UnitStatKey.Endurance, seconds * GetEnduranceExertionXpRate());
        }

        /// <summary>
        ///     Awards Perception for time spent actively looking.
        /// </summary>
        /// <remarks>
        ///     No call site yet — this is the trigger the watch/scouting system will drive. Note it is
        ///     deliberately NOT posture-based: the old Stealth trigger awarded XP for crouching
        ///     without ever testing whether the unit was actually undetected, which is the bug this
        ///     one must not repeat.
        /// </remarks>
        public void RecordSpottingTime(float seconds)
        {
            if (seconds <= 0f) return;
            AddExperienceInternal(UnitStatKey.Perception, seconds * GetPerceptionSpottingXpRate());
        }

        // ── Tier 2 — skills, trained by doing the job ────────────────────────────────────────

        public void RecordContainerSearched()
        {
            AddExperienceInternal(UnitStatKey.Scavenging, GetScavengingContainerXpRate());
        }

        /// <summary>
        ///     Awards Stealth for time spent undetected near an observer.
        /// </summary>
        /// <remarks>
        ///     The trigger is <c>PerceptionService</c>, which awards this only while the unit is near
        ///     a zombie and unseen. It used to be called every frame from
        ///     <c>PlayerAnimationController.HandlePostureInput</c> while crouched or crawling, with no
        ///     detection test at all, so Stealth trained in plain sight. That call is removed — do not
        ///     add a posture-based replacement.
        /// </remarks>
        public void RecordUndetectedTime(float seconds)
        {
            if (seconds <= 0f) return;
            AddExperienceInternal(UnitStatKey.Stealth,
                seconds * GetStealthUndetectedXpRate() * GetPostureStealthXpMultiplier());
        }

        public void RecordRangedHit()
        {
            var xpPerHit = GetShootingHitXpRate();
            LogXpDebug(UnitStatKey.Shooting, $"RecordRangedHit xp={xpPerHit:0.###}");
            AddExperienceInternal(UnitStatKey.Shooting, xpPerHit);
        }

        public void RecordMeleeHit()
        {
            var xpPerHit = GetMeleeHitXpRate();
            LogXpDebug(UnitStatKey.Melee, $"RecordMeleeHit xp={xpPerHit:0.###}");
            AddExperienceInternal(UnitStatKey.Melee, xpPerHit);
        }

        public void RecordHealApplied(float healAmount)
        {
            if (healAmount <= 0f) return;
            AddExperienceInternal(UnitStatKey.Medical, healAmount * GetMedicalHealXpRate());
        }

        /// <summary>Structures raised. Engineering covers construction, not station crafting.</summary>
        public void RecordBuildPiecePlaced()
        {
            AddExperienceInternal(UnitStatKey.Engineering, GetEngineeringPieceXpRate());
        }

        /// <summary>
        ///     Items finished at a station. Split from Engineering, which previously trained from both
        ///     placing structures and completing recipes.
        /// </summary>
        public void RecordCraftItemCompleted()
        {
            AddExperienceInternal(UnitStatKey.Crafting, GetCraftingItemXpRate());
        }

        /// <summary>Unconsumed: no food or hunger system exists yet.</summary>
        public void RecordMealPrepared(float quality = 1f)
        {
            AddExperienceInternal(UnitStatKey.Cooking, GetCookingMealXpRate() * Mathf.Max(0.1f, quality));
        }

        /// <summary>Unconsumed: <c>WorkJobType.Guarding</c> has no provider, so watch duty cannot be assigned.</summary>
        public void RecordWatchTime(float seconds)
        {
            if (seconds <= 0f) return;
            AddExperienceInternal(UnitStatKey.Vigilance, seconds * GetVigilanceWatchXpRate());
        }

        /// <summary>
        ///     Unconsumed: there is no trade system. The natural sink when one exists is
        ///     <c>FactionManager.AdjustStanding</c>.
        /// </summary>
        public void RecordFactionDealClosed()
        {
            AddExperienceInternal(UnitStatKey.Negotiation, GetNegotiationDealXpRate());
        }

        /// <summary>Unconsumed: no runtime vehicles, power grid or turrets exist.</summary>
        public void RecordRepairWork(float repairPoints)
        {
            if (repairPoints <= 0f) return;
            AddExperienceInternal(UnitStatKey.Mechanics, repairPoints * GetMechanicsRepairXpRate());
        }

        /// <summary>
        ///     Squad orders given. Unconsumed, and it needs a squad-size cap before the matching
        ///     effect can mean anything.
        /// </summary>
        public void RecordOrderIssued()
        {
            AddExperienceInternal(UnitStatKey.Leadership, GetLeadershipOrderXpRate());
        }

        // ── Perception / stealth feature ─────────────────────────────────────────────────────

        /// <summary>
        ///     One pickpocket, container theft or burglary attempt.
        /// </summary>
        /// <remarks>
        ///     A success trains more than a failure, so the skill rewards competence rather than
        ///     attempt-spam. Both outcomes still train, because a botched attempt teaches something.
        /// </remarks>
        public void RecordThievingAttempt(bool success)
        {
            AddExperienceInternal(UnitStatKey.Thieving,
                success ? GetThievingSuccessXpRate() : GetThievingFailureXpRate());
        }

        /// <summary>One silent kill or knockout attempt.</summary>
        public void RecordTakedownAttempt(bool success)
        {
            AddExperienceInternal(UnitStatKey.Takedown,
                success ? GetTakedownSuccessXpRate() : GetTakedownFailureXpRate());
        }

        /// <summary>
        ///     Driving XP handed over by the Unity-free meter. Called by the vehicle host when the
        ///     meter flushes.
        /// </summary>
        /// <remarks>
        ///     <c>Zombera.Driving.DrivingXpMeter</c> already decides the amount, so this adds exactly
        ///     <paramref name="xp" /> — no extra rate multiplier. Non-positive amounts are ignored.
        /// </remarks>
        public void RecordDrivingExperience(float xp)
        {
            if (xp <= 0f) return;
            AddExperienceInternal(UnitStatKey.Driving, xp);
        }

        /// <summary>
        ///     Electrician XP for a completed hotwire. Called by the vehicle host; the amount comes from
        ///     <c>DrivingTuning.HotwireSuccessXp</c>, so this adds exactly <paramref name="xp" />.
        /// </summary>
        public void RecordElectricianExperience(float xp)
        {
            if (xp <= 0f) return;
            AddExperienceInternal(UnitStatKey.Electrician, xp);
        }
    }
}
