using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Pre-carve omission of footprint features that cannot be rendered - objective item 7:
    /// "validate the finished footprint before terrain writes, omitting invalid features with
    /// diagnostics".
    /// <para>
    /// Scope is deliberately narrow. A feature is omitted only when it cannot produce a valid Crest
    /// ribbon: no controls, too few controls, a zero-length spine, no rendered width anywhere, or a
    /// control polyline <see cref="WaterRibbonSampler"/> refuses. Those are exactly the features
    /// <see cref="ValidateRenderedRibbon"/> reports as
    /// <see cref="InlandWaterFootprintFailure.DegenerateGeometry"/> - which today throws
    /// <see cref="Stages.WorldBuildStageException"/> and fails the entire world. Omitting the ribbon
    /// is strictly better than failing the map, because such a feature renders no water either way.
    /// Widths, edges and the bank cross-section are untouched: nothing here is a river-width change.
    /// </para>
    /// <para>
    /// Omission is ribbon-only and the diagnostic says so. <c>HydrologyCarver.ApplyInlandBathymetry</c>
    /// enforces a bed on every <see cref="WorldWaterClass.River"/>/<see cref="WorldWaterClass.Lake"/>
    /// cell of the hydrology plan regardless of the footprint, so an omitted feature's already
    /// rasterised cells are still excavated. Rolling those back needs a feature&#8594;cell mapping the
    /// footprint does not retain.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        /// <summary>
        /// Drops every feature that cannot build a Crest ribbon and returns how many were dropped.
        /// <paramref name="omitted"/> receives one diagnostic line per dropped feature, in removal
        /// order.
        /// <para>
        /// This does NOT write to <see cref="Report"/>. The carve loop re-validates the field after
        /// every pass and <see cref="ValidateCarvedField"/> resets the report, so omission diagnostics
        /// stored there would be silently discarded; the caller owns the durable record instead.
        /// </para>
        /// </summary>
        public int RemoveInvalidFeatures(
            WaterRibbonValidationSettings crest,
            List<string> omitted = null)
        {
            var sampler = new WaterRibbonSampler();
            var removed = 0;
            // Backwards so the removals cannot invalidate indices still to be visited.
            for (var f = _features.Count - 1; f >= 0; f--)
            {
                var feature = _features[f];
                if (IsRenderable(feature, crest, sampler, out var reason))
                    continue;

                omitted?.Add($"omitted {Describe(feature)} ({reason}); its plan water cells are " +
                             "already rasterised and will still be excavated");
                if (feature != null)
                {
                    _byId.Remove(feature.StableId);
                    // Keep the source-to-runs index in step. Leaving a pruned run in it would let the renderer
                    // draw a run this pass just decided is not renderable.
                    if (feature.IsRiverRun &&
                        _runsBySourceRiver.TryGetValue(feature.SourceRiverStableId, out var runs))
                    {
                        runs.Remove(feature);
                        if (runs.Count == 0)
                            _runsBySourceRiver.Remove(feature.SourceRiverStableId);
                    }
                }
                _features.RemoveAt(f);
                removed++;
            }

            return removed;
        }

        private static bool IsRenderable(
            Feature feature,
            WaterRibbonValidationSettings crest,
            WaterRibbonSampler sampler,
            out string reason)
        {
            reason = null;
            if (feature?.Points == null || feature.Points.Count == 0)
            {
                reason = "no control points";
                return false;
            }

            if (!feature.Closed && feature.Points.Count < 2)
            {
                reason = "fewer than two control points";
                return false;
            }

            if (ResolveSpineLengthMeters(feature) <= 0f)
            {
                reason = "zero-length spine, every control is coincident";
                return false;
            }

            if (ResolveMaxTargetWidthMeters(feature) <= 0f)
            {
                reason = "no rendered width, every control has a non-positive half-width";
                return false;
            }

            // The authoritative test, and the reason this predicate stays in sync: it is the very
            // sampler ValidateRenderedRibbon uses to raise DegenerateGeometry, so whatever that pass
            // would have failed the world on is what gets omitted here.
            var radius = crest.SplineRadiusFor(feature.Kind);
            if (sampler.TrySample(
                    BuildControlPositions(feature),
                    BuildControlMultipliers(feature, radius),
                    radius,
                    crest.SubdivisionsFor(feature.Kind),
                    feature.Closed))
                return true;

            reason = "Crest cannot build a ribbon from this control polyline";
            return false;
        }

        private static float ResolveSpineLengthMeters(Feature feature)
        {
            var origin = feature.Points[0].CenterXZ;
            var longest = 0f;
            for (var i = 1; i < feature.Points.Count; i++)
                longest = Mathf.Max(longest, (feature.Points[i].CenterXZ - origin).magnitude);
            return longest;
        }

        private static float ResolveMaxTargetWidthMeters(Feature feature)
        {
            var widest = 0f;
            for (var i = 0; i < feature.Points.Count; i++)
                widest = Mathf.Max(widest, feature.Points[i].TargetWetWidthMeters);
            return widest;
        }

        private static string Describe(Feature feature) =>
            feature == null
                ? "feature <null>"
                : $"{(feature.IsRiver ? "river" : "lake")} {feature.StableId}";
    }
}
