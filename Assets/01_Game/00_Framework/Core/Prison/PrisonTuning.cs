// Scope: every tunable number in the pure prison rules, with the shipped defaults as field initializers.
namespace Zombera.Prison
{
    /// <summary>Mutable tuning for prison rules; tests assert every default.</summary>
    public sealed class PrisonTuning
    {
        /// <summary>Base escape attempts per hour before restraint, coverage and skills.</summary>
        public float BaseAttemptPerHour = 0.04f;

        /// <summary>Attempt multiplier indexed by restraint quality.</summary>
        public float[] RestraintFactor = { 1.0f, 0.5f, 0.25f, 0.08f };

        /// <summary>How strongly guard coverage suppresses attempts.</summary>
        public float CoverageWeight = 0.85f;

        /// <summary>Hard cap on an hourly attempt chance.</summary>
        public float MaxAttemptPerHour = 0.5f;

        /// <summary>Health fraction below which attempts are halved.</summary>
        public float LowHpThreshold = 0.3f;

        /// <summary>Attempt multiplier while health is below the threshold.</summary>
        public float LowHpAttemptFactor = 0.5f;

        /// <summary>Game hours of cooldown after any escape attempt.</summary>
        public float CooldownHours = 24f;

        /// <summary>Break chance at restraint Q0.</summary>
        public float BreakBase = 0.8f;

        /// <summary>Break chance lost per restraint quality.</summary>
        public float BreakPerQuality = 0.2f;

        /// <summary>Mood lost when a break fails.</summary>
        public float FailedBreakMoodLoss = 0.1f;

        /// <summary>Resistance gained when a break or the get-out fails.</summary>
        public float FailedBreakResistanceGain = 5f;

        /// <summary>Hunger gained per unfed hour.</summary>
        public float HungerPerHour = 1f / 72f;

        /// <summary>Max-health fraction lost per hour while starving.</summary>
        public float StarvingHpLossPerHour = 0.02f;

        /// <summary>Hunger above which resistance decays faster.</summary>
        public float StarveResistanceThreshold = 0.7f;

        /// <summary>Resistance decay multiplier while starving.</summary>
        public float StarveResistanceMultiplier = 1.5f;

        /// <summary>Injury healed per fed day.</summary>
        public float InjuryHealPerFedDay = 0.01f;

        /// <summary>Maximum mood change per hour.</summary>
        public float MoodDriftPerHour = 0.02f;

        /// <summary>Daily resistance decay before the low-mood term.</summary>
        public float ResistanceDecayBasePerDay = 0.5f;

        /// <summary>Extra daily resistance decay at zero mood.</summary>
        public float ResistanceDecayLowMoodPerDay = 2f;

        /// <summary>Base chance a recruitment talk starts a successful conversation.</summary>
        public float TalkBaseChance = 0.35f;

        /// <summary>Minimum talk chance.</summary>
        public float TalkMinChance = 0.05f;

        /// <summary>Maximum talk chance.</summary>
        public float TalkMaxChance = 0.9f;

        /// <summary>Resistance removed by a successful talk before the skill term.</summary>
        public float TalkSuccessBase = 4f;

        /// <summary>Resistance removed per point of talker skill on success.</summary>
        public float TalkSuccessPerSkill = 0.06f;

        /// <summary>Resistance removed by a failed talk.</summary>
        public float TalkFailDrop = 2f;

        /// <summary>Share of failed talks that backfire instead.</summary>
        public float TalkBackfireShareOfFails = 0.1f;

        /// <summary>Resistance added by a backfired talk.</summary>
        public float TalkBackfireGain = 5f;

        /// <summary>Mood gained by a successful talk.</summary>
        public float TalkSuccessMoodGain = 0.05f;

        /// <summary>Maximum resistance at which a prisoner may be offered a place.</summary>
        public float JoinMaxResistance = 5f;

        /// <summary>Minimum mood at which a prisoner may be offered a place.</summary>
        public float JoinMinMood = 0.3f;

        /// <summary>Maximum hunger at which a prisoner may be offered a place.</summary>
        public float JoinMaxHunger = 0.7f;

        /// <summary>Catch chance at equal vigilance and skill.</summary>
        public float CatchBase = 0.5f;

        /// <summary>Minimum catch chance.</summary>
        public float CatchMin = 0.05f;

        /// <summary>Maximum catch chance.</summary>
        public float CatchMax = 0.95f;

        /// <summary>Catch chance per guard for an offscreen escapee.</summary>
        public float OffscreenCatchPerGuard = 0.7f;

        /// <summary>Daily passive escape chance at a faction site before skills.</summary>
        public float CampPassiveDailyChance = 0.05f;

        /// <summary>Faction-site attempt multiplier while the camp is under attack.</summary>
        public float CampUnderAttackMultiplier = 2f;

        /// <summary>Work-speed multiplier for a prisoner on labour.</summary>
        public float LabourWorkMultiplier = 0.6f;

        /// <summary>Mood lost per labour day.</summary>
        public float LabourMoodLossPerDay = 0.05f;

        /// <summary>Resistance lost per fed labour day.</summary>
        public float LabourResistanceDropPerFedDay = 1f;

        /// <summary>Restraint quality that applies while the prisoner is on labour.</summary>
        public RestraintQuality LabourRestraint = RestraintQuality.Q1;

        /// <summary>Base daily chance of a rescue raid.</summary>
        public float RescueBasePerDay = 0.03f;

        /// <summary>Daily rescue multiplier indexed by the highest rank held.</summary>
        public float[] RescueRankMultiplier = { 1f, 3f, 5f, 10f };

        /// <summary>Daily rescue multiplier once an escapee has returned home.</summary>
        public float RescueEscapeeMultiplier = 2f;

        /// <summary>Distance at and below which the distance penalty is one.</summary>
        public float RescueFullDistance = 2000f;

        /// <summary>Extra days factor per day held.</summary>
        public float RescueDaysPerStep = 0.1f;

        /// <summary>Cap on the days-held rescue factor.</summary>
        public float RescueDaysFactorMax = 2f;

        /// <summary>Hard daily cap on rescue chance.</summary>
        public float RescueMaxPerDay = 0.95f;

        /// <summary>Body weight in kilograms carried regardless of inventory.</summary>
        public float BodyKg = 70f;

        /// <summary>Carry speed multiplier while within the carry limit.</summary>
        public float CarrySpeedFactor = 0.6f;

        /// <summary>Floor on the carry speed multiplier when overweight.</summary>
        public float CarryMinSpeedFactor = 0.2f;
    }
}
