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
            var exclusionMask = HydrologyExclusionMask.Build(
                field,
                profile.SeaLevelWorldY,
                session,
                landformProfile,
                oceanMask);
            var placementMask = HydrologyExclusionMask.BuildRiverPlacementMask(
                field,
                profile.SeaLevelWorldY,
                session,
                landformProfile,
                profile,
                oceanMask);
            // Pads are authoritative, but in two tiers. The CORE (plateau + prune margin) is a hard
            // wall that whole features are rejected against. The APRON + water setback is only a
            // routing preference: it covers ~20% of a Large map, and rejecting against it deleted every
            // river and lake on both test seeds (rivers=0 lakes=0) while the stage still reported
            // success. Apron conflicts rely on avoidance plus the late pad re-stamping.
            var padCore = HydrologyPadProtection.BuildMask(
                field, cityPads, 0f, HydrologyPadProtection.PadFootprint.Core);
            var padAvoid = HydrologyPadProtection.BuildMask(
                field, cityPads, profile.CityWaterSetbackMeters, HydrologyPadProtection.PadFootprint.Apron);
            HydrologyPadProtection.Or(exclusionMask, padCore);
            HydrologyPadProtection.Or(placementMask, padAvoid);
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
            var preliminaryRivers = RiverNetworkBuilder.Build(
                field, accumulation, flowTo, padAvoid, oceanMask, null, profile, null);
            var lakes = ConnectedLakeSelector.Select(
                field, filled, oceanMask, flowTo, profile, preliminaryRivers);
            // Reject whole lakes that still clash with a pad BEFORE the lake mask is built, so the
            // retained lake set and the mask the rivers are traced against cannot disagree.
            lakes = HydrologyPadProtection.RejectBlockedLakes(
                field, lakes, padCore, rejectedFeatures);
            var lakeMask = BuildLakeMask(field, lakes, profile, out var nearestLakeIndex);

            var rivers = RiverNetworkBuilder.Build(
                field, accumulation, flowTo, padAvoid, oceanMask, lakeMask, profile, lakes);
            // Whole-branch rejection, never per-cell clipping: a partially masked river would be a
            // disconnected waterway. Only run when pads actually claimed cells, so a pad-free map
            // keeps the exact selection the network builder produced.
            if (HydrologyPadProtection.CountBlocked(padCore) > 0)
                rivers = HydrologyRiverFilter.FilterFullyObstructed(
                    field, rivers, padCore, oceanMask, profile,
                    HydrologyPadProtection.FullyObstructedFraction, rejectedFeatures);
            HydrologyPadProtection.ClearDanglingLakeLinks(rivers, lakes);
            LinkLakesToRiverSystems(rivers, lakes);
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
            LogSolveSummary(session, plan, exclusionMask, placementMask, padCore, padAvoid, rejectedFeatures);
            return plan;
        }

        /// <summary>
        /// One-line solve summary: hydrology counts, the pad-protection footprint, and any feature
        /// omitted because it still clashed with a pad.
        /// </summary>
        private static void LogSolveSummary(
            WorldMapSession session,
            HydrologyPlan plan,
            bool[] exclusionMask,
            bool[] placementMask,
            bool[] padCore,
            bool[] padAvoid,
            List<string> rejectedFeatures)
        {
            var rejected = rejectedFeatures != null && rejectedFeatures.Count > 0
                ? " rejected=[" + string.Join("; ", rejectedFeatures) + "]"
                : string.Empty;
            Debug.Log(
                $"[HydrologySolver] rivers={plan.Rivers.Length} lakes={plan.Lakes.Length} " +
                $"excluded={CountBlocked(exclusionMask)} placement={CountBlocked(placementMask)} " +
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

        private static int CountBlocked(bool[] mask)
        {
            if (mask == null) return 0;
            var count = 0;
            for (var i = 0; i < mask.Length; i++)
            {
                if (mask[i]) count++;
            }

            return count;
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
