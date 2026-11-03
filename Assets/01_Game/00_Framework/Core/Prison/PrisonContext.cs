// Scope: per-hour inputs and outputs for the pure prison step.
namespace Zombera.Prison
{
    /// <summary>Everything the hourly step needs to know about the current game hour.</summary>
    public struct HourContext
    {
        /// <summary>Absolute game hour, in hours.</summary>
        public double GameHour;

        /// <summary>Guard coverage in 0-1: guards divided by prisoners, capped.</summary>
        public float Coverage;

        /// <summary>True when the prisoner was fed during this hour.</summary>
        public bool FedThisHour;

        /// <summary>Current game day, used for feed and labour bookkeeping.</summary>
        public int CurrentDay;

        /// <summary>True when the prisoner's tile is loaded and the live runtime can resolve a get-out.</summary>
        public bool Onscreen;

        /// <summary>Guards able to catch an offscreen escapee.</summary>
        public int GuardCount;

        /// <summary>True while a faction camp holding the prisoner is under attack.</summary>
        public bool UnderAttack;

        /// <summary>The prisoner's skills, copied from UnitStats by the runtime.</summary>
        public PrisonerSkills Skills;
    }

    /// <summary>What the hourly step decided.</summary>
    public struct HourResult
    {
        /// <summary>True when the prisoner died of starvation this hour.</summary>
        public bool Died;

        /// <summary>The escape stage reached, if any.</summary>
        public EscapeStage Stage;

        /// <summary>True when an escape attempt was rolled this hour.</summary>
        public bool Attempted;
    }
}
