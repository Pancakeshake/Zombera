using System.Collections.Generic;
using System;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     The evidence counters for the bridge-ramp stamp: how many samples were visited, how many embankment
    ///     cells were resolved and written, how many crossings were stamped, and which side runs were capped.
    /// </summary>
    /// <remarks>
    ///     These exist because DECK v3.2 shipped a ramp block that could not run: nothing counted the highway
    ///     height writes, so the no-op passed unnoticed. DECK v3.4 keeps the same role for a different pass - the
    ///     radial circle write is gone and the cell-wise embankment is counted instead. The stage resets them and
    ///     logs one line per build; the offline shim reads the same fields.
    /// </remarks>
    public static class RampStampCounters
    {
        private const int MaxCapRecords = 64;
        private static readonly HashSet<ulong> Stamped = new();
        private static readonly List<string> Caps = new(16);

        /// <summary>Every road sample the circle pass visited.</summary>
        public static long Samples;

        /// <summary>Samples on a <see cref="RoadClass.Highway" /> road.</summary>
        public static long HighwaySamples;

        /// <summary>Embankment cells whose station/ramp candidates were evaluated.</summary>
        public static long RampCalls;

        /// <summary>Evaluations that fell inside a ramp's carriageway band.</summary>
        public static long RampHits;

        /// <summary>Cells the embankment pass wrote (one write per cell, whichever ramp won).</summary>
        public static long EmbankmentWrites;

        /// <summary>Alias of <see cref="EmbankmentWrites" /> kept under the log name v3.3 shipped.</summary>
        public static long RampHeightWrites;

        /// <summary>The highway subset of <see cref="RampHeightWrites" />. This is the number v3.2 could never raise.</summary>
        public static long HighwayRampHeightWrites;

        /// <summary>Heightmap cells in the embankment windows, whether or not a ramp claimed them.</summary>
        public static long EmbankmentCells;

        /// <summary>Cells left at natural ground because a pad/road/portal/bore/water claim owns them.</summary>
        public static long EmbankmentProtected;

        /// <summary>Cells the embankment itself wrote that the hydrology raster calls water (abutment only).</summary>
        public static long EmbankmentWaterWrites;

        /// <summary>Water cells the embankment wrote BEYOND the abutment margin (must be zero).</summary>
        public static long EmbankmentChannelWaterWrites;

        /// <summary>Distinct crossings with at least one written end.</summary>
        public static long StampedCrossings;

        /// <summary>Worst side slope actually used where a claim capped the run, in degrees.</summary>
        public static float WorstSideSlopeDeg;

        /// <summary>Largest |Δtarget/Δstation| over every walked profile, as a fraction.</summary>
        public static float MaxRampGrade;

        /// <summary>Ramp ends whose stored profile is walked (built and sampled by this pass).</summary>
        public static long WalkedEnds;

        /// <summary>Ramp ends the rule could not fit inside the available run. Not walked, reported.</summary>
        public static long InfeasibleEnds;

        /// <summary>Ramp ends in a tunnel bore: the tunnel owns that ground, so no embankment is written.</summary>
        public static long BlockedEnds;

        public static int CappedEndCount => Caps.Count;

        public static void Reset()
        {
            Samples = 0;
            HighwaySamples = 0;
            RampCalls = 0;
            RampHits = 0;
            RampHeightWrites = 0;
            HighwayRampHeightWrites = 0;
            EmbankmentCells = 0;
            EmbankmentWrites = 0;
            EmbankmentProtected = 0;
            EmbankmentWaterWrites = 0;
            EmbankmentChannelWaterWrites = 0;
            StampedCrossings = 0;
            WorstSideSlopeDeg = 0f;
            MaxRampGrade = 0f;
            WalkedEnds = 0;
            InfeasibleEnds = 0;
            BlockedEnds = 0;
            Stamped.Clear();
            Caps.Clear();
        }

        /// <summary>Counts one end from its stored profile: walked, infeasible, or blocked by a bore.</summary>
        public static void NoteRampEnd(bool walked, bool infeasible, bool blocked)
        {
            if (walked) WalkedEnds++;
            if (infeasible) InfeasibleEnds++;
            if (!walked && !infeasible && blocked) BlockedEnds++;
        }

        public static void NoteStampedCrossing(ulong crossingId)
        {
            if (crossingId == 0UL || !Stamped.Add(crossingId))
                return;
            StampedCrossings = Stamped.Count;
        }

        public static void NoteCap(string record)
        {
            if (Caps.Count >= MaxCapRecords || string.IsNullOrEmpty(record))
                return;
            Caps.Add(record);
        }

        public static string Describe()
        {
            var caps = Caps.Count == 0 ? "none" : string.Join("; ", Caps);
            return $"samples={Samples} highwaySamples={HighwaySamples} rampCalls={RampCalls} " +
                   $"rampHits={RampHits} rampHeightWrites={RampHeightWrites} " +
                   $"highwayRampHeightWrites={HighwayRampHeightWrites} stampedCrossings={StampedCrossings} " +
                   $"embankmentCells={EmbankmentCells} embankmentWrites={EmbankmentWrites} " +
                   $"embankmentProtected={EmbankmentProtected} embankmentWaterWrites={EmbankmentWaterWrites} channelWaterWrites={EmbankmentChannelWaterWrites} " +
                   $"cappedEnds={CappedEndCount} worstSideSlopeDeg={WorstSideSlopeDeg:F1} " +
                   $"walkedEnds={WalkedEnds} infeasibleEnds={InfeasibleEnds} blockedEnds={BlockedEnds} " +
                   $"maxGradePct={MaxRampGrade * 100f:F2} caps=[{caps}]";
        }
    }
}
