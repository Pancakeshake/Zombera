// Scope: JsonUtility-friendly save rows for prisoners and sentences; enums are ints, ulongs are decimal strings.
using System;

namespace Zombera.Prison
{
    /// <summary>Root prison save payload, stored beside the world save.</summary>
    [Serializable]
    public sealed class PrisonSaveData
    {
        /// <summary>Payload version, carried by the prison block itself.</summary>
        public int version = 1;

        /// <summary>Held Person-kind prisoners.</summary>
        public PrisonerSaveRow[] prisoners = new PrisonerSaveRow[0];

        /// <summary>Government sentence timers.</summary>
        public SentenceSaveRow[] sentences = new SentenceSaveRow[0];
    }

    /// <summary>One prisoner row. Public fields only so JsonUtility can round-trip it.</summary>
    [Serializable]
    public sealed class PrisonerSaveRow
    {
        /// <summary>PrisonerKind as an int.</summary>
        public int kind;

        /// <summary>High key half as invariant decimal text.</summary>
        public string hi;

        /// <summary>Low key half as invariant decimal text.</summary>
        public string lo;

        /// <summary>HoldSiteKind as an int.</summary>
        public int holdSite;

        /// <summary>Holding site id as invariant decimal text.</summary>
        public string holdSiteId;

        /// <summary>Hold point or cell anchor id.</summary>
        public long holdPointId;

        /// <summary>RestraintQuality as an int.</summary>
        public int restraint;

        /// <summary>Hunger in 0-1.</summary>
        public float hunger01;

        /// <summary>Mood in 0-1.</summary>
        public float mood01;

        /// <summary>Resistance in 0-100.</summary>
        public float resistance;

        /// <summary>Health fraction in 0-1.</summary>
        public float hpFraction;

        /// <summary>Lasting injury fraction in 0-1.</summary>
        public float injuryHp;

        /// <summary>Hours spent held.</summary>
        public float hoursHeld;

        /// <summary>Day last fed, or -1.</summary>
        public int lastFedDay;

        /// <summary>Absolute game hour the escape cooldown ends.</summary>
        public double escapeCooldownUntilHour;

        /// <summary>True while on forced labour.</summary>
        public bool labour;

        /// <summary>False while knocked out.</summary>
        public bool awake;

        /// <summary>Bounty display cache.</summary>
        public long knownBounty;
    }

    /// <summary>One sentence row: timers and ids only.</summary>
    [Serializable]
    public sealed class SentenceSaveRow
    {
        /// <summary>PrisonerKind as an int.</summary>
        public int kind;

        /// <summary>High key half as invariant decimal text.</summary>
        public string hi;

        /// <summary>Low key half as invariant decimal text.</summary>
        public string lo;

        /// <summary>Government site id as invariant decimal text.</summary>
        public string governmentSiteId;

        /// <summary>Cell anchor id.</summary>
        public long cellAnchor;

        /// <summary>Absolute game hour the sentence is served.</summary>
        public double releaseAtGameHour;

        /// <summary>Absolute game hour the escape cooldown ends.</summary>
        public double escapeCooldownUntilHour;
    }
}
