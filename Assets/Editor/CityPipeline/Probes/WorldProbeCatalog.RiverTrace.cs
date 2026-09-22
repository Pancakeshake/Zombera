#if UNITY_EDITOR
// WorldProbeCatalog.RiverTrace.cs
// A complete per-station record of the river channel: what the carve INTENDED, what the coarse field HOLDS, and what
// the terrain actually BAKED.
//
// THE THREE-WAY SPLIT IS THE WHOLE POINT. A channel that is wrong has three possible authors and they need opposite
// fixes:
//
//   expected != field   the CARVE did not write what its own profile says it should. Either the station was not
//                       classified inside the channel, or something wrote over it afterwards - and the write ledger
//                       answers which.
//   field != baked      the BAKE disagrees with the coarse field. The heightmap overlay re-evaluates the channel at
//                       1.95 m and is the last writer, so this is where a stale bed would come from.
//   expected == baked   the channel is exactly as designed, and the report is that the DESIGN is wrong - which is a
//                       completely different conversation from a pipeline defect.
//
// Without this split, "the bed is above its own water" cannot be attributed, and the last two rounds of fixes were
// chosen by reasoning about code rather than by reading a number. Measured on the seed-1 inlet: the carve hits its
// target to 0.01 m at every station that works, while ~116 of 190 beyond the lake taper read a bed carved for a
// HIGHER surface than the level now in force.

using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RiverTraceProbe = "river-trace";

        /// <summary>Stations traced along the reach. Matches the acceptance test so the two reports line up.</summary>
        private const int RiverTraceStations = 200;

        private static EditorJobResult RunRiverTrace(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var plan = service != null && service.Artifacts != null ? service.Artifacts.Hydrology : null;
            var field = service != null && service.Artifacts != null ? service.Artifacts.Landforms : null;
            var footprint = plan?.FootprintPlan;
            if (footprint == null || field == null)
                return EditorJobResult.Failure(
                    "no footprint plan or no field: build the world to CarveWaterFeatures first", builder.ToString());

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

            AppendTrace(builder, sampler, field, river);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        private static void AppendTrace(
            StringBuilder builder, TerrainGridSampler sampler, LandformField field,
            InlandWaterFootprintPlan.Feature river)
        {
            var points = river.Points;
            var cum = new float[points.Count];
            for (var i = 1; i < points.Count; i++)
                cum[i] = cum[i - 1] + Vector2.Distance(points[i - 1].CenterXZ, points[i].CenterXZ);
            var total = cum[points.Count - 1];

            builder.Append("river stableId=").Append(river.StableId)
                .Append(" controls=").Append(points.Count)
                .Append(" length=").Append(total.ToString("F0")).AppendLine("m");
            builder.Append("  taper=").Append(InlandWaterFootprintPlan.RiverLakeEndTaperMeters.ToString("F0"))
                .Append("m suppress=").Append(InlandWaterFootprintPlan.RiverLakeEndSuppressMeters.ToString("F0"))
                .Append("m lip=").Append(InlandWaterFootprintPlan.RiverLipWidthMeters.ToString("F0"))
                .Append("m  corridor=").Append(InlandWaterFootprintPlan.RiverCorridorMarginMeters.ToString("F0"))
                .AppendLine("m");

            var intendedMatchesField = 0;
            var fieldMatchesBaked = 0;
            var intendedMatchesBaked = 0;
            var counted = 0;
            var worstIntentVsField = 0f;
            var worstIntentVsFieldAt = Vector2.zero;
            var worstFieldVsBaked = 0f;
            var worstFieldVsBakedAt = Vector2.zero;

            builder.AppendLine();
            builder.AppendLine(
                "st  along   role/flags         surfY   floorY  reqClr  taper  EXPECTED  FIELD   BAKED   " +
                "exp-field  field-baked  water-over-ground");

            for (var s = 0; s < RiverTraceStations; s++)
            {
                var along = s / (float)(RiverTraceStations - 1) * (points.Count - 1);
                var i = Mathf.Clamp(Mathf.FloorToInt(along), 0, points.Count - 2);
                var t = along - i;
                var a = points[i];
                var b = points[i + 1];

                var xz = Vector2.Lerp(a.CenterXZ, b.CenterXZ, t);
                var surface = Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t);
                var floorY = Mathf.Min(a.SurfaceFloorWorldY, b.SurfaceFloorWorldY);
                var required = Mathf.Lerp(a.RequestedBedClearanceMeters, b.RequestedBedClearanceMeters, t);
                var arc = Mathf.Lerp(cum[i], cum[i + 1], t);
                var taper = Mathf.Clamp01((arc - InlandWaterFootprintPlan.RiverLakeEndSuppressMeters) /
                                          Mathf.Max(0.0001f, InlandWaterFootprintPlan.RiverLakeEndTaperMeters));

                if (!sampler.TrySampleHeight(xz.x, xz.y, out var baked))
                    continue;

                // The coarse planning field at the same point - the ground the carve actually wrote.
                var fieldIndex = field.Index(
                    Mathf.FloorToInt((xz.x - field.OriginXZ.x) / field.CellSize),
                    Mathf.FloorToInt((xz.y - field.OriginXZ.y) / field.CellSize));
                if (fieldIndex < 0 || fieldIndex >= field.WorldHeights.Length)
                    continue;
                var coarse = field.WorldHeights[fieldIndex];

                // What the profile SAYS the channel should be at its centreline. `distance` 0 is the centre, so this
                // is the bed, scaled by the lake taper exactly as the carve scales it.
                var expected = InlandWaterFootprintPlan.ResolveChannelHeight(
                    a, b, t, 0f, coarse, out var outside, out var isLip);
                if (outside || isLip)
                    continue;
                expected = surface - (surface - expected) * taper;

                counted++;
                var intentVsField = Mathf.Abs(expected - coarse);
                var fieldVsBaked = Mathf.Abs(coarse - baked);
                if (intentVsField <= 0.05f) intendedMatchesField++;
                if (fieldVsBaked <= 0.05f) fieldMatchesBaked++;
                if (Mathf.Abs(expected - baked) <= 0.05f) intendedMatchesBaked++;

                if (intentVsField > worstIntentVsField)
                {
                    worstIntentVsField = intentVsField;
                    worstIntentVsFieldAt = xz;
                }

                if (fieldVsBaked > worstFieldVsBaked)
                {
                    worstFieldVsBaked = fieldVsBaked;
                    worstFieldVsBakedAt = xz;
                }

                // Only the interesting stations, plus a periodic sample, so the file stays readable.
                var interesting = intentVsField > 0.5f || fieldVsBaked > 0.5f;
                if (!interesting && s % 20 != 0)
                    continue;

                builder.Append(s.ToString().PadLeft(3)).Append(' ')
                    .Append(arc.ToString("F0").PadLeft(6)).Append("  ")
                    .Append(Flags(a, b, t).PadRight(18)).Append(' ')
                    .Append(surface.ToString("F1").PadLeft(7)).Append(' ')
                    .Append((float.IsNegativeInfinity(floorY) ? "  -inf" : floorY.ToString("F1")).PadLeft(7)).Append(' ')
                    .Append(required.ToString("F2").PadLeft(6)).Append(' ')
                    .Append(taper.ToString("F2").PadLeft(6)).Append("  ")
                    .Append(expected.ToString("F2").PadLeft(8)).Append(' ')
                    .Append(coarse.ToString("F2").PadLeft(7)).Append(' ')
                    .Append(baked.ToString("F2").PadLeft(7)).Append("  ")
                    .Append(intentVsField.ToString("F2").PadLeft(9)).Append("  ")
                    .Append(fieldVsBaked.ToString("F2").PadLeft(11)).Append("  ")
                    .Append((surface - baked).ToString("+0.00;-0.00").PadLeft(16))
                    .AppendLine();
            }

            builder.AppendLine();
            builder.Append("  stations traced: ").Append(counted).AppendLine();
            builder.Append("    carve wrote what it intended (|exp-field| <= 0.05): ").Append(intendedMatchesField)
                .Append("   worst ")
                .Append(worstIntentVsField.ToString("F2")).Append("m at ").Append(worstIntentVsFieldAt.ToString("F0"))
                .AppendLine();
            builder.Append("    bake agrees with the field (|field-baked| <= 0.05):    ").Append(fieldMatchesBaked)
                .Append("   worst ")
                .Append(worstFieldVsBaked.ToString("F2")).Append("m at ").Append(worstFieldVsBakedAt.ToString("F0"))
                .AppendLine();
            builder.Append("    end to end (|exp-baked| <= 0.05):                     ").Append(intendedMatchesBaked)
                .AppendLine();
            builder.AppendLine(
                "  READ: low exp-field means the CARVE failed to write; low field-baked means the BAKE rewrote it; " +
                "both high means the design itself is wrong at those stations.");
        }

        /// <summary>The flags that decide whether a station is carved at all, spelled out rather than inferred.</summary>
        private static string Flags(
            InlandWaterFootprintPlan.Point a, InlandWaterFootprintPlan.Point b, float t)
        {
            var flags = new StringBuilder();
            if (a.CarveSkipped || b.CarveSkipped) flags.Append("SKIP ");
            if (a.InOceanOverlap || b.InOceanOverlap) flags.Append("OCEAN ");
            if (a.IsJunction || b.IsJunction) flags.Append("JUNC ");
            if (a.Role == InlandWaterFootprintPlan.PointRole.Mouth ||
                b.Role == InlandWaterFootprintPlan.PointRole.Mouth) flags.Append("MOUTH ");
            if (a.Role == InlandWaterFootprintPlan.PointRole.Source ||
                b.Role == InlandWaterFootprintPlan.PointRole.Source) flags.Append("SRC ");
            if (a.SurfaceFloorWorldY > a.SurfaceWorldY + 0.01f) flags.Append("BELOWFLOOR ");
            return flags.Length == 0 ? "-" : flags.ToString();
        }
    }
}
#endif
