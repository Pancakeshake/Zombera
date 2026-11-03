// Scope: one prisoner's full data-side state; the runtime mirrors it on the held body.
namespace Zombera.Prison
{
    /// <summary>Saved state for one prisoner, updated once per game hour.</summary>
    public struct PrisonerRecord
    {
        /// <summary>Stable identity of the held person.</summary>
        public PrisonerKey Key;

        /// <summary>Which kind of site holds the prisoner.</summary>
        public HoldSiteKind HoldSite;

        /// <summary>Stable id of the holding site or base.</summary>
        public ulong HoldSiteId;

        /// <summary>Hold point or cell anchor id inside the site.</summary>
        public long HoldPointId;

        /// <summary>Restraint quality of the piece currently holding the prisoner.</summary>
        public RestraintQuality Restraint;

        /// <summary>Hunger in 0-1; at 1 the prisoner starves.</summary>
        public float Hunger01;

        /// <summary>Mood in 0-1.</summary>
        public float Mood01;

        /// <summary>Resistance in 0-100; talks and time lower it, failed escapes raise it.</summary>
        public float Resistance;

        /// <summary>Health fraction in 0-1 used offscreen and for starvation.</summary>
        public float HpFraction;

        /// <summary>Lasting injury fraction in 0-1 of max health; heals while fed.</summary>
        public float InjuryHp;

        /// <summary>Game hours spent in custody.</summary>
        public float HoursHeld;

        /// <summary>Day the prisoner was last fed; -1 means never.</summary>
        public int LastFedDay;

        /// <summary>Absolute game hour before which no new escape attempt is rolled.</summary>
        public double EscapeCooldownUntilHour;

        /// <summary>True while the prisoner is on forced labour.</summary>
        public bool Labour;

        /// <summary>False while knocked out; no escape attempt is made.</summary>
        public bool Awake;

        /// <summary>Display cache of the bounty; Wanted's ledger is the source.</summary>
        public long KnownBounty;
    }
}
