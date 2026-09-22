#if UNITY_EDITOR
// WorldProbeCatalog.RiverBlend.cs
// What the river carve DID to the ground, measured against the ground that was there before it.
//
// WHY THIS EXISTS. The owner's report: *"the carve blend with the terrain is not correct - for example it's a huge
// raised section, not a neat terrain responsive blend."*
//
// Fill and cut are INDISTINGUISHABLE from the finished terrain. A bank the carve raised to hold the water and a
// hillside that was always there look identical in a cross-section, and every probe so far measured only the finished
// ground - which is why the embankment was visible in a render long before it was visible as a number. The overlay
// keeps the pre-carve heights, so this compares against them directly:
//
//     delta = baked - natural        positive is FILL, negative is CUT
//
// and reports, per station, how far the fill extends, how tall it is, and how steep its flanks are. That is the
// "raised section" as a measurement rather than as a picture, and it is what a blend rule has to be judged against.

using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RiverBlendProbe = "river-blend";

        /// <summary>Cross-sections sampled along the reach.</summary>
        private const int RiverBlendStations = 40;

        /// <summary>Stations across each section, covering +/- this many metres.</summary>
        private const int RiverBlendSamplesPerSection = 121;

        /// <summary>Half-width of the sampled band either side of the spline, in metres.</summary>
        private const float RiverBlendHalfBandMeters = 120f;

        /// <summary>A delta this far from zero still counts as "the carve did nothing here".</summary>
        private const float RiverBlendTouchedMeters = 0.25f;

        private static EditorJobResult RunRiverBlend(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var plan = service != null && service.Artifacts != null ? service.Artifacts.Hydrology : null;
            var field = service != null && service.Artifacts != null ? service.Artifacts.Landforms : null;
            var overlay = service != null && service.Artifacts != null ? service.Artifacts.InlandWaterOverlay : null;
            var footprint = plan?.FootprintPlan;
            if (footprint == null || field == null || overlay?.PreCarveHeights == null)
                return EditorJobResult.Failure(
                    "missing footprint, field, or pre-carve heights: build the world to CarveWaterFeatures first",
                    builder.ToString());

            InlandWaterFootprintPlan.Feature river = null;
            for (var f = 0; f < footprint.Features.Count; f++)
            {
                if (footprint.Features[f] != null && footprint.Features[f].IsRiver)
                {
                    river = footprint.Features[f];
                    break;
                }
            }

            if (river == null)
                return EditorJobResult.Failure("no river feature in the footprint plan", builder.ToString());

            AppendBlend(builder, sampler, field, overlay.PreCarveHeights, river);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        private static void AppendBlend(
            StringBuilder builder, TerrainGridSampler sampler, LandformField field, float[] natural,
            InlandWaterFootprintPlan.Feature river)
        {
            var points = river.Points;
            builder.Append("river controls=").Append(points.Count)
                .Append("  corridor=").Append(InlandWaterFootprintPlan.RiverCorridorMarginMeters.ToString("F0"))
                .Append("m   delta = baked - natural (positive = the carve FILLED, negative = it CUT)")
                .AppendLine();
            builder.AppendLine(
                "arc(m)  centre        surfaceY  maxFill  fillWidth  maxCut   cutWidth  steepestFlank  " +
                "profile (delta every 20m, -120..+120)");
            builder.AppendLine(
                "  (stations are placed by ARC LENGTH along the reach, so two runs cover the same ground)");

            var sections = 0;
            float worstFill = 0f, worstCut = 0f, widestFill = 0f, steepestFlank = 0f;
            Vector2 worstFillAt = Vector2.zero;
            var filledSections = 0;

            // STATIONS ARE PLACED BY ARC LENGTH, NOT BY CONTROL INDEX.
            //
            // The first version stepped every `points.Count / 40` controls, so the sampled stations moved whenever the
            // control count changed - and repair inserts controls on every build. `worst fill` is a MAXIMUM over those
            // stations, so two runs measured different ground and the statistic was not comparable. That cost a
            // before/after: a change read 67.82 m against 43.0 m, was reverted on that basis, and then read 67.82 m
            // again after the revert - the "before" had simply sampled past the worst section.
            //
            // A max over a moving sample is not a measurement. Fixed arc-length stations make two runs cover the same
            // ground, which is the minimum a before/after needs.
            var cumulative = new float[points.Count];
            for (var i = 1; i < points.Count; i++)
                cumulative[i] = cumulative[i - 1] + Vector2.Distance(points[i - 1].CenterXZ, points[i].CenterXZ);
            var totalLength = cumulative[points.Count - 1];
            if (totalLength <= 1f)
                return;

            for (var station = 0; station < RiverBlendStations; station++)
            {
                var arc = station / (float)(RiverBlendStations - 1) * totalLength;

                // Locate the segment containing this arc length.
                var index = 0;
                while (index < points.Count - 2 && cumulative[index + 1] < arc)
                    index++;

                var span = cumulative[index + 1] - cumulative[index];
                var along = span < 0.0001f ? 0f : (arc - cumulative[index]) / span;

                var a = points[index];
                var b = points[index + 1];
                var tangent = (b.CenterXZ - a.CenterXZ).normalized;
                if (tangent.sqrMagnitude < 0.0001f)
                    continue;
                var normal = new Vector2(-tangent.y, tangent.x);
                var centre = Vector2.Lerp(a.CenterXZ, b.CenterXZ, along);
                var surface = Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, along);

                var maxFill = 0f;
                var maxCut = 0f;
                float fillWidth = 0f, cutWidth = 0f;
                var previous = float.NaN;
                var steepest = 0f;
                var profile = new StringBuilder();

                for (var s = 0; s < RiverBlendSamplesPerSection; s++)
                {
                    var t = s / (float)(RiverBlendSamplesPerSection - 1);
                    var offset = Mathf.Lerp(-RiverBlendHalfBandMeters, RiverBlendHalfBandMeters, t);
                    var p = centre + normal * offset;
                    if (!sampler.TrySampleHeight(p.x, p.y, out var baked))
                        continue;

                    var naturalHere = SampleNatural(natural, field, p);
                    if (float.IsNaN(naturalHere))
                        continue;

                    var delta = baked - naturalHere;
                    if (delta > RiverBlendTouchedMeters)
                    {
                        if (delta > maxFill) maxFill = delta;
                        fillWidth += RiverBlendHalfBandMeters * 2f / (RiverBlendSamplesPerSection - 1);
                    }
                    else if (delta < -RiverBlendTouchedMeters)
                    {
                        if (-delta > maxCut) maxCut = -delta;
                        cutWidth += RiverBlendHalfBandMeters * 2f / (RiverBlendSamplesPerSection - 1);
                    }

                    if (!float.IsNaN(previous))
                        steepest = Mathf.Max(steepest, Mathf.Abs(delta - previous));
                    previous = delta;

                    if (s % 12 == 0)
                        profile.Append(delta.ToString("+0;-0").PadLeft(5));
                }

                sections++;
                if (maxFill > RiverBlendTouchedMeters) filledSections++;
                if (maxFill > worstFill) { worstFill = maxFill; worstFillAt = centre; }
                if (maxCut > worstCut) worstCut = maxCut;
                if (fillWidth > widestFill) widestFill = fillWidth;
                if (steepest > steepestFlank) steepestFlank = steepest;

                // Only the sections that actually raised ground, so the file shows the problem rather than the reach.
                if (maxFill <= RiverBlendTouchedMeters && station % 4 != 0)
                    continue;

                builder.Append(arc.ToString("F0").PadLeft(6)).Append(' ')
                    .Append(centre.ToString("F0").PadLeft(14)).Append(' ')
                    .Append(surface.ToString("F0").PadLeft(8)).Append(' ')
                    .Append(maxFill.ToString("F1").PadLeft(7)).Append(' ')
                    .Append(fillWidth.ToString("F0").PadLeft(9)).Append(' ')
                    .Append(maxCut.ToString("F1").PadLeft(6)).Append(' ')
                    .Append(cutWidth.ToString("F0").PadLeft(8)).Append(' ')
                    .Append(steepest.ToString("F1").PadLeft(13)).Append("  ")
                    .Append(profile)
                    .AppendLine();
            }

            builder.AppendLine();
            builder.Append("  sections sampled: ").Append(sections)
                .Append("   of which the carve FILLED ground: ").Append(filledSections).AppendLine();
            builder.Append("    worst fill  = ").Append(worstFill.ToString("F2")).Append("m at ")
                .Append(worstFillAt.ToString("F0")).AppendLine();
            builder.Append("    widest fill = ").Append(widestFill.ToString("F0")).AppendLine("m of the 240m band");
            builder.Append("    worst cut   = ").Append(worstCut.ToString("F2")).AppendLine("m");
            builder.Append("    steepest delta change between adjacent samples = ")
                .Append(steepestFlank.ToString("F2")).AppendLine("m");
            builder.AppendLine(
                "  READ: a wide fill with a steep flank is the embankment - the blend raised ground instead of " +
                "following it. A narrow fill that hugs the channel is the lip doing its job.");
        }

        /// <summary>Bilinear sample of the pre-carve field, the same way the overlay reads its baseline.</summary>
        private static float SampleNatural(float[] natural, LandformField field, Vector2 xz)
        {
            var invCell = 1f / field.CellSize;
            var fx = (xz.x - field.OriginXZ.x) * invCell - 0.5f;
            var fz = (xz.y - field.OriginXZ.y) * invCell - 0.5f;
            var x0 = Mathf.FloorToInt(fx);
            var z0 = Mathf.FloorToInt(fz);
            var tx = fx - x0;
            var tz = fz - z0;

            var h00 = Clamped(natural, field, x0, z0);
            var h10 = Clamped(natural, field, x0 + 1, z0);
            var h01 = Clamped(natural, field, x0, z0 + 1);
            var h11 = Clamped(natural, field, x0 + 1, z0 + 1);
            if (float.IsNaN(h00) || float.IsNaN(h10) || float.IsNaN(h01) || float.IsNaN(h11))
                return float.NaN;

            return Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz);
        }

        private static float Clamped(float[] natural, LandformField field, int x, int z)
        {
            x = Mathf.Clamp(x, 0, field.Width - 1);
            z = Mathf.Clamp(z, 0, field.Height - 1);
            var index = z * field.Width + x;
            return index >= 0 && index < natural.Length ? natural[index] : float.NaN;
        }
    }
}
#endif
