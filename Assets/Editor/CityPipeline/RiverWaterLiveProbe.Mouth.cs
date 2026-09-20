// RiverWaterLiveProbe.Mouth.cs
//
// WHY THIS SECTION EXISTS. Every other section of the probe measures the river in aggregate: the worst grade over
// 400 samples, the narrowest width over 197 controls, the deepest cut over 40 stations. The one thing an aggregate
// cannot answer is why the river's LAST few metres fail, and that is where a river-to-sea connection either exists
// or does not. A terminal cell reading +7.21 m above sea level while the plan records 0.25 m of ocean depth beneath
// it is consistent with several different causes - the carve yielding to ocean ownership, the heightmap overlay
// yielding to the same, an authored-coast re-assert stamping the beach back, or a coastal pad's protection mask
// walling the corridor off - and they need opposite fixes.
//
// So this prints the inputs, per control, from the terminal control backwards: which cell, what the plan calls that
// cell's water, whether the carve and the overlay were allowed to touch it, whether the keep-open mask covers it,
// what the overlay resolves to there, and what the BAKED terrain actually reads. Plus which controls carry a
// narrowed width, and where the nearest hard exclusion is, because both were reported by value alone and a value
// names no cause.

using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Editor.CityPipeline
{
    public static partial class RiverWaterLiveProbe
    {
        /// <summary>How many terminal controls the ladder prints, counted back from the ocean-overlap control.</summary>
        private const int MouthLadderControls = 10;

        /// <summary>Cells scanned either side of a control when hunting the nearest hard exclusion.</summary>
        private const int ExclusionScanRadius = 40;

        private static void AppendMouthCorridor(
            StringBuilder text,
            HydrologyPlan plan,
            LandformField field,
            HydrologyProfile profile,
            InlandWaterHeightmapOverlay overlay)
        {
            text.Append("\n--- mouth corridor ---\n");
            var footprint = plan.FootprintPlan;
            if (footprint == null)
            {
                text.Append("footprint=(none)\n");
                return;
            }

            AppendGridGeometry(text, plan, field);
            AppendCoastAssertion(text);
            var keepOpen = footprint.BuildMouthKeepOpenMask(field);
            AppendKeepOpenSummary(text, keepOpen, plan, footprint);
            AppendWidthDeviations(text, plan);

            var feature = FindTerminalRiver(footprint);
            if (feature == null)
            {
                text.Append("terminalRiver=(none)\n");
                return;
            }

            AppendMouthLadder(text, feature, plan, field, profile, overlay, keepOpen);
        }

        /// <summary>
        ///     The plan grid and the field grid are read side by side because a cell index means nothing unless both
        ///     agree on origin, cell size and shape. A mismatch here silently maps an ocean depth onto a beach cell.
        /// </summary>
        private static void AppendGridGeometry(StringBuilder text, HydrologyPlan plan, LandformField field)
        {
            text.Append("grid: field=").Append(field.Width).Append('x').Append(field.Height)
                .Append(" origin=(").Append(field.OriginXZ.x.ToString("F1")).Append(',')
                .Append(field.OriginXZ.y.ToString("F1")).Append(") cell=").Append(field.CellSize.ToString("F2"))
                .Append(" | plan=").Append(plan.Width).Append('x').Append(plan.Height)
                .Append(" origin=(").Append(plan.OriginXZ.x.ToString("F1")).Append(',')
                .Append(plan.OriginXZ.y.ToString("F1")).Append(") cell=").Append(plan.CellSizeMeters.ToString("F2"))
                .Append(" | cellSizeDelta=")
                .Append(Mathf.Abs(plan.CellSizeMeters - field.CellSize).ToString("F4"))
                .Append(" originDelta=")
                .Append(Vector2.Distance(plan.OriginXZ, field.OriginXZ).ToString("F4")).Append('\n');
        }

        private static void AppendCoastAssertion(StringBuilder text)
        {
            text.Append("coastAssertion: recorded=").Append(LandformOceanCoastAssertion.LastRecorded)
                .Append(" applied=").Append(LandformOceanCoastAssertion.LastApplied)
                .Append(" skippedByKeepOpen=").Append(LandformOceanCoastAssertion.LastSkipped)
                .Append('\n');
        }

        /// <summary>
        ///     How much of the river's own sea connection the coast re-assertion was asked to leave alone, and how much
        ///     of that is inside the pad protection mask. The second number is the tell: a keep-open cell that the
        ///     carve's own exclusion mask still refuses is a cell the mask cannot save.
        /// </summary>
        private static void AppendKeepOpenSummary(
            StringBuilder text, bool[] keepOpen, HydrologyPlan plan, InlandWaterFootprintPlan footprint)
        {
            var cells = 0;
            var padProtected = 0;
            var pads = plan.PadProtectionMask;
            for (var i = 0; keepOpen != null && i < keepOpen.Length; i++)
            {
                if (!keepOpen[i])
                    continue;
                cells++;
                if (pads != null && i < pads.Length && pads[i])
                    padProtected++;
            }

            text.Append("keepOpenMask: cells=").Append(cells)
                .Append(" ofWhichPadProtected=").Append(padProtected)
                .Append(" features=").Append(footprint?.Features?.Count ?? 0).Append('\n');
        }

        private static InlandWaterFootprintPlan.Feature FindTerminalRiver(InlandWaterFootprintPlan footprint)
        {
            var features = footprint?.Features;
            for (var f = features != null ? features.Count - 1 : -1; f >= 0; f--)
            {
                var feature = features[f];
                if (feature != null && feature.IsRiver && feature.Points.Count > 0)
                    return feature;
            }

            return null;
        }

        /// <summary>
        ///     Which controls carry a width other than the profile width. One narrowed control is enough to break the
        ///     fixed-width contract, and an aggregate minimum never says which one it was or whether it is the last.
        /// </summary>
        private static void AppendWidthDeviations(StringBuilder text, HydrologyPlan plan)
        {
            var rivers = plan.Rivers;
            for (var r = 0; rivers != null && r < rivers.Length; r++)
            {
                var river = rivers[r];
                if (river?.WidthMeters == null || river.PointsXZ == null || river.WidthMeters.Length == 0)
                    continue;

                var narrowest = float.MaxValue;
                var narrowestIndex = -1;
                var nonPositive = 0;
                for (var i = 0; i < river.WidthMeters.Length; i++)
                {
                    if (river.WidthMeters[i] <= 0f)
                        nonPositive++;
                    if (river.WidthMeters[i] >= narrowest)
                        continue;
                    narrowest = river.WidthMeters[i];
                    narrowestIndex = i;
                }

                text.Append("polylineWidths: river=").Append(r)
                    .Append(" entries=").Append(river.WidthMeters.Length)
                    .Append(" polygonPoints=").Append(river.PointsXZ.Length)
                    .Append(" narrowest=").Append(narrowest.ToString("F2"))
                    .Append(" atIndex=").Append(narrowestIndex)
                    .Append(" lastIndex=").Append(river.WidthMeters.Length - 1)
                    .Append(" widthAtLast=").Append(river.WidthMeters[river.WidthMeters.Length - 1].ToString("F2"))
                    .Append(" zeroOrNegative=").Append(nonPositive)
                    .Append('\n');
            }
        }

        /// <summary>
        ///     The last <see cref="MouthLadderControls" /> controls of the terminal river, with every input that
        ///     decides whether the sea connection is open: the water class the plan assigned that cell, whether the
        ///     carve's pad exclusion and the overlay's exclusion both refuse it, whether the keep-open mask covers it,
        ///     what the overlay resolves to, and what the baked terrain finally reads.
        /// </summary>
        private static void AppendMouthLadder(
            StringBuilder text,
            InlandWaterFootprintPlan.Feature feature,
            HydrologyPlan plan,
            LandformField field,
            HydrologyProfile profile,
            InlandWaterHeightmapOverlay overlay,
            bool[] keepOpen)
        {
            var points = feature.Points;
            var first = Mathf.Max(0, points.Count - MouthLadderControls);
            var service = ResolveService();
            var catalog = service?.TileCatalog;

            // `WorldMapSession` is a struct, so `service?.Session` is a NULLABLE struct and a plain `session != null`
            // will not compile against it. The terrain read is gated on `HasValue` instead.
            WorldMapSession? session = service != null ? service.Session : (WorldMapSession?)null;

            text.Append("ladder: featurePoints=").Append(points.Count)
                .Append(" from=").Append(first).Append(" to=").Append(points.Count - 1)
                .Append(" (footprint controls, terminal last)\n");
            text.Append("  i XZ role jct ocean carveSkipped cls fieldY surf planDepth renderW openingW bedR shoreR")
                .Append(" bankR pad overlayTouched keep env overlayY terrainY pad/cliffDist\n");

            for (var i = first; i < points.Count; i++)
                AppendLadderRow(text, points[i], i, plan, field, profile, overlay, keepOpen, catalog, session);

            text.Append("legend: cls=plan.WaterClass pad=PadProtectionMask owns the cell")
                .Append(" overlayTouched=overlay changed the field height keep=BuildMouthKeepOpenMask")
                .Append(" env=overlay envelope reached overlayY=overlay result terrainY=baked terrain")
                .Append(" pad/cliffDist=metres to nearest pad-core / above-ceiling cell\n");
        }

        private static void AppendLadderRow(
            StringBuilder text,
            InlandWaterFootprintPlan.Point point,
            int index,
            HydrologyPlan plan,
            LandformField field,
            HydrologyProfile profile,
            InlandWaterHeightmapOverlay overlay,
            bool[] keepOpen,
            WorldTileCatalog catalog,
            WorldMapSession? session)
        {
            var cellX = Mathf.FloorToInt((point.CenterXZ.x - field.OriginXZ.x) / field.CellSize);
            var cellZ = Mathf.FloorToInt((point.CenterXZ.y - field.OriginXZ.y) / field.CellSize);
            var inGrid = cellX >= 0 && cellZ >= 0 && cellX < field.Width && cellZ < field.Height;
            var fieldIndex = inGrid ? field.Index(cellX, cellZ) : -1;
            var fieldY = inGrid ? field.WorldHeights[fieldIndex] : float.NaN;

            var inEnvelope = false;
            var overlayY = fieldY;
            if (overlay != null)
                overlayY = overlay.Resolve(point.CenterXZ.x, point.CenterXZ.y, fieldY, out inEnvelope);

            var terrainY = catalog != null && session.HasValue
                ? ReadTerrainWorldY(catalog, session.Value, point.CenterXZ)
                : float.NaN;

            text.Append("  ").Append(index).Append(' ')
                .Append(point.CenterXZ.x.ToString("F1")).Append(',').Append(point.CenterXZ.y.ToString("F1")).Append(' ')
                .Append(point.Role).Append(' ')
                .Append(point.IsJunction ? '1' : '0').Append(' ')
                .Append(point.InOceanOverlap ? '1' : '0').Append(' ')
                .Append(point.CarveSkipped ? '1' : '0').Append(' ')
                .Append(inGrid ? plan.WaterClass[plan.Index(cellX, cellZ)].ToString() : "OFFGRID").Append(' ')
                .Append(fieldY.ToString("F2")).Append(' ')
                .Append(point.SurfaceWorldY.ToString("F2")).Append(' ')
                .Append(inGrid ? plan.DepthMeters[plan.Index(cellX, cellZ)].ToString("F2") : "n/a").Append(' ')
                .Append(point.RenderedWetWidthMeters.ToString("F2")).Append(' ')
                .Append(point.CarveOpeningWidthMeters.ToString("F2")).Append(' ')
                .Append(point.BedHalfWidthMeters.ToString("F2")).Append(' ')
                .Append(InlandWaterFootprintPlan.ResolveShorelineHalfWidth(point, profile).ToString("F2"))
                .Append(' ')
                .Append(InlandWaterFootprintPlan.ResolveBankRadius(point, profile).ToString("F2")).Append(' ')
                .Append(Flag(plan.PadProtectionMask, fieldIndex)).Append(' ')
                .Append(float.IsNaN(fieldY) || Mathf.Abs(overlayY - fieldY) <= 0.001f ? '0' : '1').Append(' ')
                .Append(Flag(keepOpen, fieldIndex)).Append(' ')
                .Append(inEnvelope ? '1' : '0').Append(' ')
                .Append(overlayY.ToString("F2")).Append(' ')
                .Append(float.IsNaN(terrainY) ? "n/a" : terrainY.ToString("F2")).Append(' ')
                .Append(NearestExclusion(plan, field, profile, point.CenterXZ)).Append('\n');
        }

        private static string Flag(bool[] mask, int index) =>
            mask != null && index >= 0 && index < mask.Length && mask[index] ? "1" : "0";

        /// <summary>
        ///     Metres to the nearest hard exclusion, and which kind it was. A pad core and above-ceiling ground are
        ///     reported separately because they are different mistakes: a pad core nearby means the pad protection
        ///     mask owns the corridor, while ceiling ground means the route ran along a mountain wall.
        /// </summary>
        private static string NearestExclusion(
            HydrologyPlan plan, LandformField field, HydrologyProfile profile, Vector2 worldXZ)
        {
            var ceiling = profile.SeaLevelWorldY + profile.MaxWaterSurfaceElevationAboveSeaMeters;
            var pads = plan.PadProtectionMask;
            var cx = Mathf.FloorToInt((worldXZ.x - field.OriginXZ.x) / field.CellSize);
            var cz = Mathf.FloorToInt((worldXZ.y - field.OriginXZ.y) / field.CellSize);
            var bestPad = float.MaxValue;
            var bestCeiling = float.MaxValue;
            for (var dz = -ExclusionScanRadius; dz <= ExclusionScanRadius; dz++)
            {
                for (var dx = -ExclusionScanRadius; dx <= ExclusionScanRadius; dx++)
                {
                    var x = cx + dx;
                    var z = cz + dz;
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    var index = field.Index(x, z);
                    var distance = Vector2.Distance(worldXZ, field.CellCenterXZ(x, z));
                    if (pads != null && index < pads.Length && pads[index])
                        bestPad = Mathf.Min(bestPad, distance);
                    if (field.WorldHeights[index] > ceiling)
                        bestCeiling = Mathf.Min(bestCeiling, distance);
                }
            }

            var pad = bestPad == float.MaxValue ? "pad-none" : "pad" + bestPad.ToString("F1");
            var cliff = bestCeiling == float.MaxValue ? "cliff-none" : "cliff" + bestCeiling.ToString("F1");
            return pad + "/" + cliff;
        }
    }
}
