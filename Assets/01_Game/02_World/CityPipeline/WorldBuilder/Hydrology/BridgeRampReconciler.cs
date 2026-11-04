using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The outcome of re-resolving every ramp on the field the corridor carve actually left.
    /// </summary>
    public readonly struct BridgeRampReconcileResult
    {
        public readonly IReadOnlyList<WaterCrossing> Crossings;
        public readonly string[] EntryCaps;
        public readonly string[] ExitCaps;

        /// <summary>The rule's own fit per end, in the same order as <see cref="Crossings" />.</summary>
        public readonly BridgeRampFit[] EntryFits;

        /// <summary>The rule's own fit per end, in the same order as <see cref="Crossings" />.</summary>
        public readonly BridgeRampFit[] ExitFits;

        public readonly int EndCount;
        public readonly int EndsChanged;
        public readonly int InfeasibleEnds;
        public readonly float WorstGrade;

        public BridgeRampReconcileResult(
            IReadOnlyList<WaterCrossing> crossings,
            string[] entryCaps,
            string[] exitCaps,
            BridgeRampFit[] entryFits,
            BridgeRampFit[] exitFits,
            int endCount,
            int endsChanged,
            int infeasibleEnds,
            float worstGrade)
        {
            Crossings = crossings;
            EntryCaps = entryCaps;
            ExitCaps = exitCaps;
            EntryFits = entryFits;
            ExitFits = exitFits;
            EndCount = endCount;
            EndsChanged = endsChanged;
            InfeasibleEnds = infeasibleEnds;
            WorstGrade = worstGrade;
        }

        /// <summary>One line the build log carries so a run can be checked for the re-resolve.</summary>
        public string Describe() =>
            $"[BridgeRampReconciler] re-resolved {EndsChanged} of {EndCount} ramp end(s) on the post-carve " +
            $"field; worst grade {WorstGrade:P1}, {InfeasibleEnds} infeasible";
    }

    /// <summary>
    ///     Re-resolves every bridge ramp against the terrain the highway-corridor carve left behind.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS EXISTS. The crossings are scanned at stage 25, before stage 26 carves the highway corridors,
    ///     so each ramp's rise is computed from a road level the carve can then LOWER. Measured on the chain the
    ///     approach point moved by up to 4.72 m, which turns a 12% ramp into a wall on the same planned length.
    ///     This runs after the carve (and after the tunnels, so portals exist), recomputes the SAME
    ///     <see cref="BridgeRampRule.Resolve" /> with the SAME 12% cap and the SAME available-run rules, and
    ///     replaces ONLY the two ramp lengths. The deck ends do not move: the carve already consumed the deck
    ///     span, and lowering the deck would violate the water-clearance floor that set it.
    ///     </para>
    ///     <para>
    ///     ONE VALUE, TWO CONSUMERS. <c>AsphaltInfrastructureSkipSampler</c> blends the road over these lengths
    ///     and <c>RoadTerrainStamper</c> raises the terrain under them, so storing the re-resolved value back on
    ///     the crossing keeps the two from disagreeing.
    ///     </para>
    /// </remarks>
    public static class BridgeRampReconciler
    {
        private const float ChangedToleranceMeters = 0.01f;

        /// <summary>Re-resolves both ramp ends of every crossing. Returns the replacements, never null.</summary>
        public static BridgeRampReconcileResult ReResolve(
            IReadOnlyList<WaterCrossing> crossings,
            RoadNetworkRuntime roads,
            IReadOnlyList<CityFlattenPad> cityPads,
            IReadOnlyList<MountainTunnel> tunnels,
            IWorldTerrainQuery terrainQuery,
            float bankExtensionMeters,
            float maxGrade)
        {
            var result = new List<WaterCrossing>(crossings?.Count ?? 0);
            if (crossings == null || crossings.Count == 0 || terrainQuery == null)
            {
                return new BridgeRampReconcileResult(
                    result, null, null, null, null, 0, 0, 0, 0f);
            }

            var entryCaps = new string[crossings.Count];
            var exitCaps = new string[crossings.Count];
            var entryFits = new BridgeRampFit[crossings.Count];
            var exitFits = new BridgeRampFit[crossings.Count];
            var ends = 0;
            var changed = 0;
            var infeasible = 0;
            var worstGrade = 0f;

            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                var span = crossing.ExitXZ - crossing.EntryXZ;
                var spanLength = span.magnitude;
                var road = FindRoad(roads, crossing.RoadId);
                if (road == null || spanLength < 0.5f)
                {
                    result.Add(crossing);
                    continue;
                }

                var direction = span / spanLength;
                var extension = Mathf.Max(0f, bankExtensionMeters);
                var entryApproach = crossing.EntryXZ - direction * extension;
                var exitApproach = crossing.ExitXZ + direction * extension;
                Func<Vector2, float> groundAt = point =>
                    terrainQuery != null && terrainQuery.TrySampleHeight(point, out var worldY)
                        ? worldY
                        : float.NaN;

                BridgeApproachPlanner.ResolveEnds(
                    roads, cityPads, tunnels, road, crossing.EntryXZ, crossing.ExitXZ, direction,
                    crossing.EntryDeckWorldY, crossing.ExitDeckWorldY, entryApproach, exitApproach, groundAt,
                    maxGrade,
                    out var entryFit, out var exitFit, out var entryCap, out var exitCap,
                    out var entryOutward, out var exitOutward);

                ends += 2;
                entryCaps[i] = entryCap;
                exitCaps[i] = exitCap;
                entryFits[i] = entryFit;
                exitFits[i] = exitFit;
                if (entryFit.Infeasible) infeasible++;
                if (exitFit.Infeasible) infeasible++;
                worstGrade = Mathf.Max(worstGrade, Mathf.Max(entryFit.Grade, exitFit.Grade));
                if (Mathf.Abs(entryFit.RampMeters - crossing.EntryRampMeters) > ChangedToleranceMeters) changed++;
                if (Mathf.Abs(exitFit.RampMeters - crossing.ExitRampMeters) > ChangedToleranceMeters) changed++;

                var entryProfile = BuildProfile(
                    entryApproach, entryOutward, entryFit,
                    crossing.EntryDeckWorldY, road.widthMeters, tunnels, crossing.RoadId, groundAt);
                var exitProfile = BuildProfile(
                    exitApproach, exitOutward, exitFit,
                    crossing.ExitDeckWorldY, road.widthMeters, tunnels, crossing.RoadId, groundAt);
                entryProfile.AvailableMeters = entryFit.AvailableMeters;
                entryProfile.RequiredMeters = entryFit.RequiredMeters;
                exitProfile.AvailableMeters = exitFit.AvailableMeters;
                exitProfile.RequiredMeters = exitFit.RequiredMeters;

                result.Add(new WaterCrossing(
                    crossing.StableId,
                    crossing.RoadId,
                    crossing.EntryXZ,
                    crossing.ExitXZ,
                    crossing.WidthMeters,
                    crossing.MaximumDepthMeters,
                    crossing.EntryDeckWorldY,
                    crossing.ExitDeckWorldY,
                    crossing.RoadClass,
                    crossing.Policy,
                    entryFit.RampMeters,
                    exitFit.RampMeters,
                    entryProfile,
                    exitProfile));
            }

            return new BridgeRampReconcileResult(
                result, entryCaps, exitCaps, entryFits, exitFits, ends, changed, infeasible, worstGrade);
        }

        /// <summary>
        ///     Builds the one station-to-height table for an end, from the PRE-STAMP ground the terrain query
        ///     exposes here. Stage 27 has not run yet, so this is the only read of unraised ground either consumer
        ///     needs; the table travels on the crossing from here on.
        /// </summary>
        private static BridgeRampProfile BuildProfile(
            Vector2 approachXZ,
            Vector2 outwardXZ,
            BridgeRampFit fit,
            float deckWorldY,
            float roadWidthMeters,
            IReadOnlyList<MountainTunnel> tunnels,
            int roadId,
            Func<Vector2, float> groundAt)
        {
            var outward = outwardXZ.sqrMagnitude > 0.0001f ? outwardXZ.normalized : Vector2.up;
            var blocked = IsInsideTunnelCore(tunnels, roadId, approachXZ, outward, fit.RampMeters);
            return BridgeRampProfile.Build(
                approachXZ, outward, fit.RampMeters, deckWorldY, roadWidthMeters,
                fit.Infeasible, blocked,
                station => groundAt != null ? groundAt(approachXZ + outward * station) : float.NaN);
        }

        /// <summary>
        ///     A ramp that starts, runs through, or ends in a tunnel bore is not a walked ramp: the tunnel and its
        ///     asphalt own that ground, so the embankment must leave it alone (seed 42's crossings).
        /// </summary>
        private static bool IsInsideTunnelCore(
            IReadOnlyList<MountainTunnel> tunnels,
            int roadId,
            Vector2 approachXZ,
            Vector2 outwardXZ,
            float rampMeters)
        {
            if (tunnels == null || tunnels.Count == 0)
                return false;

            var mid = approachXZ + outwardXZ * (rampMeters * 0.5f);
            var outer = approachXZ + outwardXZ * rampMeters;
            for (var i = 0; i < tunnels.Count; i++)
            {
                var tunnel = tunnels[i];
                if (tunnel.RoadId != 0 && roadId != 0 && tunnel.RoadId != roadId)
                    continue;
                if (tunnel.IsInCoreCarveSkip(approachXZ, 0f) ||
                    tunnel.IsInCoreCarveSkip(mid, 0f) ||
                    tunnel.IsInCoreCarveSkip(outer, 0f))
                    return true;
            }

            return false;
        }

        private static RoadPolyline FindRoad(RoadNetworkRuntime roads, int roadId)
        {
            if (roads?.Roads == null)
                return null;

            for (var i = 0; i < roads.Roads.Count; i++)
                if (roads.Roads[i] != null && roads.Roads[i].id == roadId)
                    return roads.Roads[i];
            return null;
        }
    }
}
