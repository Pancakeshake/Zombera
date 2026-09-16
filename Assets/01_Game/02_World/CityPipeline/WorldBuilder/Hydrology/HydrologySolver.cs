using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Ocean flood-fill, priority-flood, D8, rivers, lakes → <see cref="HydrologyPlan"/>.</summary>
    public static partial class HydrologySolver
    {
        public static HydrologyPlan Solve(
            LandformField field,
            HydrologyProfile profile,
            LandformProfile landformProfile,
            WorldMapSession session,
            IReadOnlyList<CityFlattenPad> cityPads = null)
        {
            if (field == null || profile == null)
                return new HydrologyPlan();

            var count = field.Width * field.Height;
            var layout = WorldMapBoundaryLayout.Resolve(session, landformProfile);
            var oceanMask = BuildOceanMask(field, profile.SeaLevelWorldY, layout, landformProfile);
            // REMOVED: the ocean/mountain exclusion mask (HydrologyExclusionMask.Build) and the river
            // placement mask (BuildRiverPlacementMask). Both were computed here, OR'd with the pad masks, and
            // then only ever counted into the solve summary's log line - neither gated a cell. Tracing
            // avoidance carries ONLY pad protection by design (see the comment below the pad masks), ocean
            // cells are already a hard wall via oceanMask, and mountains are deliberately part of the flow
            // domain so headwaters can descend from the ranges. The two together cost two full-grid passes
            // with a per-cell slope estimate, plus ~7 MB of bool arrays on a 1201x1201 field, to produce two
            // integers nobody read.
            //
            // Pads are authoritative, but in two tiers. The CORE (plateau + prune margin) is a hard
            // wall that whole features are rejected against. The APRON + water setback is only a
            // routing preference: it covers ~20% of a Large map, and rejecting against it deleted every
            // river and lake on both test seeds (rivers=0 lakes=0) while the stage still reported
            // success. Apron conflicts rely on avoidance plus the late pad re-stamping.
            var padCore = HydrologyPadProtection.BuildMask(
                field, cityPads, 0f, HydrologyPadProtection.PadFootprint.Core);
            var padAvoid = HydrologyPadProtection.BuildMask(
                field, cityPads, profile.CityWaterSetbackMeters, HydrologyPadProtection.PadFootprint.Apron);
            // A pad core is reclaimed land: drop it from the ocean mask so every stage downstream
            // (priority flood, flow, lake/river extraction, the ocean carve, ocean distance) treats the
            // pad as land rather than as sea. Without this a low coastal pad kept an ocean
            // classification over its whole plateau while sitting above sea level.
            HydrologyPadProtection.ClearMaskOnCore(oceanMask, padCore);
            var rejectedFeatures = new List<string>();
            var filled = PriorityFloodSolver.FillDepressions(field, oceanMask, layout);

            var accumulation = new float[count];
            var flowTo = new int[count];
            FlowAccumulationSolver.Compute(filled, field.Width, field.Height, accumulation, flowTo, oceanMask);

            // Oceans are not inland lakes. Mountains remain part of the flow domain so
            // headwaters can descend from the visible ranges instead of being cut off.
            // Tracing avoidance carries ONLY city-pad protection. The ocean / mountain exclusion mask
            // must not become a routing preference: mountains are deliberately part of the flow domain
            // so headwaters can descend from the ranges, and ocean cells are already a hard wall.
            HydrologyRiverDiagnostics.ResetStages();
            var preliminaryRivers = RiverNetworkBuilder.Build(
                field, accumulation, flowTo, padAvoid, oceanMask, null, profile, null);
            HydrologyRiverDiagnostics.NoteStage(
                "build(no-lakes)", preliminaryRivers?.Length ?? 0, 0);
            var lakes = ConnectedLakeSelector.Select(
                field, filled, oceanMask, flowTo, profile, preliminaryRivers);
            HydrologyRiverDiagnostics.NoteStage("lakesSelected", preliminaryRivers?.Length ?? 0, lakes?.Length ?? 0);
            // Reject whole lakes that still clash with a pad BEFORE the lake mask is built, so the
            // retained lake set and the mask the rivers are traced against cannot disagree.
            lakes = HydrologyPadProtection.RejectBlockedLakes(
                field, lakes, padCore, rejectedFeatures);
            HydrologyRiverDiagnostics.NoteStage("lakesPadFiltered", preliminaryRivers?.Length ?? 0, lakes?.Length ?? 0);
            var lakeMask = BuildLakeMask(field, lakes, profile, out var nearestLakeIndex);

            var rivers = RiverNetworkBuilder.Build(
                field, accumulation, flowTo, padAvoid, oceanMask, lakeMask, profile, lakes);
            HydrologyRiverDiagnostics.NoteStage("build(with-lakes)", rivers?.Length ?? 0, lakes?.Length ?? 0);
            // Whole-branch rejection, never per-cell clipping: a partially masked river would be a
            // disconnected waterway. Only run when pads actually claimed cells, so a pad-free map
            // keeps the exact selection the network builder produced.
            if (HydrologyPadProtection.CountBlocked(padCore) > 0)
                rivers = HydrologyRiverFilter.FilterFullyObstructed(
                    field, rivers, padCore, oceanMask, profile,
                    HydrologyPadProtection.FullyObstructedRiverFraction, rejectedFeatures);
            HydrologyRiverDiagnostics.NoteStage("obstructionFiltered", rivers?.Length ?? 0, lakes?.Length ?? 0);
            HydrologyPadProtection.ClearDanglingLakeLinks(rivers, lakes);
            // Parentage is linked before the filters run, so a dropped or drowned parent can leave a
            // tributary pointing at a reach that no longer exists. Prune those before the topology gate.
            rivers = HydrologyPadProtection.PruneOrphanedTributaries(rivers);
            HydrologyRiverDiagnostics.NoteStage("orphansPruned", rivers?.Length ?? 0, lakes?.Length ?? 0);
            LinkLakesToRiverSystems(rivers, lakes);
            HydrologyRiverDiagnostics.NoteStage("linked", rivers?.Length ?? 0, lakes?.Length ?? 0);
            if (!HydrologyTopologyValidator.Validate(rivers, lakes, out var topologyError))
                throw new InvalidOperationException("Hydrology topology validation failed: " + topologyError);

            var plan = new HydrologyPlan(
                field.Width,
                field.Height,
                field.CellSize,
                field.OriginXZ,
                rivers,
                lakes);

            Array.Copy(accumulation, plan.FlowAccumulation, count);
            RasterizeOcean(field, plan, oceanMask, profile.SeaLevelWorldY);
            RasterizeLakes(plan, lakes, lakeMask, nearestLakeIndex);
            RasterizeRivers(field, plan, rivers, profile, padCore);
            plan.SetPadProtectionMask(padCore);
            HydrologyDistanceField.Compute(plan);
            LogSolveSummary(session, plan, padCore, padAvoid, rejectedFeatures);
            return plan;
        }

        /// <summary>
        /// One-line solve summary: hydrology counts, the pad-protection footprint, and any feature
        /// omitted because it still clashed with a pad.
        /// </summary>
        private static void LogSolveSummary(
            WorldMapSession session,
            HydrologyPlan plan,
            bool[] padCore,
            bool[] padAvoid,
            List<string> rejectedFeatures)
        {
            var rejected = rejectedFeatures != null && rejectedFeatures.Count > 0
                ? " rejected=[" + string.Join("; ", rejectedFeatures) + "]"
                : string.Empty;
            Debug.Log(
                $"[HydrologySolver] rivers={plan.Rivers.Length} lakes={plan.Lakes.Length} " +
                $"padCore={HydrologyPadProtection.CountBlocked(padCore)} " +
                $"padAvoid={HydrologyPadProtection.CountBlocked(padAvoid)}{rejected} " +
                $"allOceanEdges=true seed={session.Seed}");

            // A world with no inland water at all is almost certainly a defect, and it previously
            // passed the verification run as ok=True. Never let that be silent again.
            if (plan.Rivers.Length == 0 && plan.Lakes.Length == 0)
            {
                Debug.LogWarning(
                    "[HydrologySolver] No inland water features survived (rivers=0 lakes=0). " +
                    "Check city-pad protection and whether the flow domain produced any candidates.");
            }
        }

        private static void LinkLakesToRiverSystems(RiverPolyline[] rivers, LakeRecord[] lakes)
        {
            if (rivers == null || lakes == null)
                return;
            for (var r = 0; r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river == null) continue;
                LinkLake(lakes, river.SourceLakeStableId, river, false);
                LinkLake(lakes, river.JoinLakeStableId, river, true);
            }
        }

        private static void LinkLake(LakeRecord[] lakes, ulong lakeId, RiverPolyline river, bool inlet)
        {
            if (lakeId == 0) return;
            for (var l = 0; l < lakes.Length; l++)
            {
                var lake = lakes[l];
                if (lake == null || lake.StableId != lakeId) continue;
                lake.ConnectedRiverSystemStableId = river.RiverSystemStableId;
                if (inlet)
                {
                    var ids = new List<ulong>(lake.InletRiverStableIds ?? Array.Empty<ulong>());
                    if (!ids.Contains(river.StableId)) ids.Add(river.StableId);
                    lake.InletRiverStableIds = ids.ToArray();
                }
                else
                {
                    lake.OutletRiverStableId = river.StableId;
                }
                return;
            }
        }

    }
}
