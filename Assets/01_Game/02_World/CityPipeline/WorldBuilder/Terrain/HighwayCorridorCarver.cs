using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Coarse highway corridor shaping on the landform planning grid.</summary>
    public static partial class HighwayCorridorCarver
    {
        private struct CorridorCarveContext
        {
            public LandformField Field;
            public RoadPolyline Road;
            public HydrologyPlan Hydrology;
            public PolylineHeightProfile Profile;
            public IReadOnlyList<CityFlattenPad> PadAnchors;
            /// <summary>Per design-bed station: inside a tunnel/bridge span, so the cell must not be carved.</summary>
            public bool[] StructureStations;
            /// <summary>Per design-bed station: inside an infeasible envelope span, so the ground is kept.</summary>
            public bool[] NoCarveStations;
            /// <summary>Flat formation half-width; beyond it the ground meets the road on cut/fill batters.</summary>
            public float BenchHalfWidth;
            public float Radius;
            public float MaxReclaimDepthMeters;
            public float MaxCutMeters;
            public float MaxFillMeters;
            public int X0;
            public int X1;
            public int Z0;
            public int Z1;
        }

        private struct CarveInputs
        {
            public LandformField Field;
            public RoadPolyline Road;
            public RoadNetworkSettings Settings;
            public HydrologyPlan Hydrology;
            public IReadOnlyList<CityFlattenPad> PadAnchors;
            public float MaxReclaimDepthMeters;
            public IReadOnlyList<MountainTunnel> Tunnels;
            public IReadOnlyList<WaterCrossing> Crossings;
        }

        public struct HighwayCarveOptions
        {
            public HydrologyPlan Hydrology;
            public IReadOnlyList<CityFlattenPad> PadAnchors;
            public float MaxReclaimDepthMeters;
            public IReadOnlyList<MountainTunnel> Tunnels;
            /// <summary>Resolved bridge spans; their abutment stations pin the envelope and the span is not carved.</summary>
            public IReadOnlyList<WaterCrossing> Crossings;
        }

        public static int Carve(
            LandformField field,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            HighwayCarveOptions options = default)
        {
            if (field?.WorldHeights == null)
                return CarveUntracked(field, roads, settings, options);
            var before = (float[])field.WorldHeights.Clone();
            var carved = CarveUntracked(field, roads, settings, options);
            field.AddHighwayCarveDelta(before);
            return carved;
        }

        private static int CarveUntracked(
            LandformField field,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            HighwayCarveOptions options)
        {
            if (field == null || roads == null || roads.Count == 0 || settings == null ||
                field.WorldHeights == null)
                return 0;

            // Two-phase carve. Targets are collected first, against the PRE-carve ground, then applied once.
            // Overlapping corridors therefore combine (max fill / min cut) instead of summing, which is what
            // keeps the combined earthwork inside the cut/fill caps.
            var count = field.WorldHeights.Length;
            var ground = (float[])field.WorldHeights.Clone();
            var fillOffset = new float[count];
            var cutOffset = new float[count];
            var weightMax = new float[count];
            var maxCut = ResolveMaxCut(settings);
            var maxFill = ResolveMaxFill(settings);

            var carved = 0;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var inputs = new CarveInputs
                {
                    Field = field,
                    Road = road,
                    Settings = settings,
                    Hydrology = options.Hydrology,
                    PadAnchors = options.PadAnchors,
                    MaxReclaimDepthMeters = options.MaxReclaimDepthMeters,
                    Tunnels = options.Tunnels,
                    Crossings = options.Crossings
                };
                if (!TryBuildCorridorContext(inputs, maxCut, maxFill, out var ctx))
                    continue;
                AccumulateCorridor(ctx, ground, fillOffset, cutOffset, weightMax);
                carved++;
            }

            ApplyAccumulated(field, ground, fillOffset, cutOffset, weightMax);
            return carved;
        }

        /// <summary>
        ///     Rasterize highway corridor cells (shoulder + blend) into a full-field bool mask. The design bed now
        ///     comes from the same cut/fill envelope as the carve, so the mask and the carve share one footprint.
        /// </summary>
        public static bool[] RasterizeCorridorMask(
            LandformField field,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings)
        {
            if (field?.WorldHeights == null)
                return null;

            var mask = new bool[field.WorldHeights.Length];
            if (roads == null || settings == null)
                return mask;

            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var profile = BuildCorridorProfile(field, road, settings, null, null, null, null);
                if (profile == null || !profile.IsValid)
                    continue;

                var width = road.widthMeters > 0f
                    ? road.widthMeters
                    : settings.ResolveWidthMeters(RoadClass.Highway);
                var shoulder = Mathf.Max(settings.highwayTerrainShoulderMeters, settings.terrainShoulderMeters);
                var blend = Mathf.Max(
                    settings.highwayCoarseCorridorBlendMeters,
                    settings.highwayTerrainBlendMeters * 0.35f);
                RasterizeProfile(field, profile, width * 0.5f + shoulder + blend, mask);
            }

            return mask;
        }

        private static void RasterizeProfile(
            LandformField field,
            PolylineHeightProfile profile,
            float radius,
            bool[] mask)
        {
            var bounds = profile.BoundsXZ;
            var expanded = Rect.MinMaxRect(
                bounds.xMin - radius,
                bounds.yMin - radius,
                bounds.xMax + radius,
                bounds.yMax + radius);
            var x0 = Mathf.Max(0, Mathf.FloorToInt((expanded.xMin - field.OriginXZ.x) / field.CellSize));
            var x1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((expanded.xMax - field.OriginXZ.x) / field.CellSize));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((expanded.yMin - field.OriginXZ.y) / field.CellSize));
            var z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((expanded.yMax - field.OriginXZ.y) / field.CellSize));

            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var center = field.CellCenterXZ(x, z);
                    if (profile.DistanceToPath(center, out _) > radius)
                        continue;
                    mask[field.Index(x, z)] = true;
                }
            }
        }

        private static bool TryBuildCorridorContext(
            in CarveInputs inputs, float maxCut, float maxFill, out CorridorCarveContext ctx)
        {
            ctx = default;
            var field = inputs.Field;
            var road = inputs.Road;
            var settings = inputs.Settings;
            var profile = BuildCorridorDesign(
                field, road, settings, inputs.PadAnchors, inputs.Tunnels, inputs.Crossings, out var envelope);
            if (profile == null || envelope == null)
                return false;

            var width = road.widthMeters > 0f
                ? road.widthMeters
                : settings.ResolveWidthMeters(RoadClass.Highway);
            var shoulder = Mathf.Max(settings.highwayTerrainShoulderMeters, settings.terrainShoulderMeters);
            var blend = Mathf.Max(settings.highwayCoarseCorridorBlendMeters, settings.highwayTerrainBlendMeters * 0.35f);
            var halfWidth = width * 0.5f + shoulder;
            var radius = halfWidth + blend;

            var structureStations = BuildStructureStations(
                profile.PointsXZ, road.id, inputs.Tunnels, inputs.Crossings);
            var bounds = profile.BoundsXZ;
            var expanded = Rect.MinMaxRect(
                bounds.xMin - radius,
                bounds.yMin - radius,
                bounds.xMax + radius,
                bounds.yMax + radius);

            ctx = new CorridorCarveContext
            {
                Field = field,
                Road = road,
                Hydrology = inputs.Hydrology,
                Profile = profile,
                PadAnchors = inputs.PadAnchors,
                StructureStations = structureStations,
                NoCarveStations = envelope.NoCarve,
                // At least one grid cell of flat beyond the carriageway so the road mesh edge sits on the bench.
                BenchHalfWidth = Mathf.Min(halfWidth, width * 0.5f + Mathf.Max(settings.terrainShoulderMeters, field.CellSize)),
                Radius = radius,
                MaxReclaimDepthMeters = inputs.MaxReclaimDepthMeters,
                MaxCutMeters = maxCut,
                MaxFillMeters = maxFill,
                X0 = Mathf.Max(0, Mathf.FloorToInt((expanded.xMin - field.OriginXZ.x) / field.CellSize)),
                X1 = Mathf.Min(field.Width - 1, Mathf.CeilToInt((expanded.xMax - field.OriginXZ.x) / field.CellSize)),
                Z0 = Mathf.Max(0, Mathf.FloorToInt((expanded.yMin - field.OriginXZ.y) / field.CellSize)),
                Z1 = Mathf.Min(field.Height - 1, Mathf.CeilToInt((expanded.yMax - field.OriginXZ.y) / field.CellSize))
            };
            return true;
        }

        private static void AccumulateCorridor(
            in CorridorCarveContext ctx,
            float[] ground,
            float[] fillOffset,
            float[] cutOffset,
            float[] weightMax)
        {
            for (var z = ctx.Z0; z <= ctx.Z1; z++)
            {
                for (var x = ctx.X0; x <= ctx.X1; x++)
                    AccumulateCell(ctx, ground, fillOffset, cutOffset, weightMax, x, z);
            }
        }

        private static void AccumulateCell(
            in CorridorCarveContext ctx,
            float[] ground,
            float[] fillOffset,
            float[] cutOffset,
            float[] weightMax,
            int x,
            int z)
        {
            if (CityPadReclaimPolicy.ShouldSkipWaterForTerrainWrite(
                    ctx.Hydrology, x, z, ctx.MaxReclaimDepthMeters))
                return;

            var center = ctx.Field.CellCenterXZ(x, z);
            if (TryResolvePadAnchorHeight(ctx.PadAnchors, center, out _))
                return;

            // Span exclusion is keyed on the nearest design-bed STATION, across the whole corridor radius:
            // wherever the cell sits laterally, it must not be carved if that station belongs to a tunnel,
            // a bridge or an infeasible envelope span. (A radius around the span chord would also eat the
            // approach beyond each portal and leave uncarved tails outside every reported span.)
            var dist = ctx.Profile.DistanceToPathBounded(center, ctx.Radius, out _, out var station);
            if (dist > ctx.Radius)
                return;
            if (station >= 0 && station < ctx.NoCarveStations.Length &&
                (ctx.NoCarveStations[station] || ctx.StructureStations[station]))
                return;

            var weight = EdgeFade(dist, ctx.Radius);
            if (weight <= 0f)
                return;

            var i = ctx.Field.Index(x, z);
            var current = ground[i];
            var target = ctx.Profile.SampleHeightAlongPath(center);
            // An embankment may never bury a river or lake cell, whatever the fill cap.
            if (target > current && IsRiverOrLake(ctx.Hydrology, x, z))
                target = current;

            // The cap is applied per CELL against the pre-carve ground, so the combined earthwork of two
            // overlapping corridors can never sum past it.
            var offset = Mathf.Clamp(
                BatterOffset(target - current, dist - ctx.BenchHalfWidth), -ctx.MaxCutMeters, ctx.MaxFillMeters);
            if (offset > 0f)
                fillOffset[i] = Mathf.Max(fillOffset[i], offset);
            else if (offset < 0f)
                cutOffset[i] = Mathf.Min(cutOffset[i], offset);
            weightMax[i] = Mathf.Max(weightMax[i], weight);
        }

        private static void ApplyAccumulated(
            LandformField field,
            float[] ground,
            float[] fillOffset,
            float[] cutOffset,
            float[] weightMax)
        {
            var heights = field.WorldHeights;
            for (var i = 0; i < heights.Length; i++)
            {
                var weight = weightMax[i];
                if (weight <= 0f)
                    continue;

                // Overlap rule: fill uses the MAX of the corridors' fill targets, cut uses the MIN of their cut
                // targets - never the sum. A cell pulled both ways takes the larger earthwork, so one corridor's
                // cut cannot be undone by another's weaker fill.
                var fill = fillOffset[i];
                var cut = cutOffset[i];
                var offset = fill > 0f && cut < 0f
                    ? (fill >= -cut ? fill : cut)
                    : fill > 0f ? fill : cut;
                if (Mathf.Abs(offset) < 0.0001f)
                    continue;
                heights[i] = Mathf.Lerp(ground[i], ground[i] + offset, weight);
            }
        }

        private static bool IsRiverOrLake(HydrologyPlan hydrology, int x, int z)
        {
            if (hydrology == null || x < 0 || z < 0 || x >= hydrology.Width || z >= hydrology.Height)
                return false;
            var waterClass = hydrology.WaterClass[hydrology.Index(x, z)];
            return waterClass == WorldWaterClass.Lake || waterClass == WorldWaterClass.River;
        }

        private static bool TryResolvePadAnchorHeight(
            IReadOnlyList<CityFlattenPad> pads,
            Vector2 worldXZ,
            out float padY)
        {
            padY = 0f;
            if (pads == null)
                return false;

            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null || pad.PartialGrading)
                    continue;
                if (worldXZ.x < pad.PlateauBoundsXZ.xMin || worldXZ.x > pad.PlateauBoundsXZ.xMax ||
                    worldXZ.y < pad.PlateauBoundsXZ.yMin || worldXZ.y > pad.PlateauBoundsXZ.yMax)
                    continue;

                padY = pad.TargetHeightWorldY;
                return true;
            }

            return false;
        }

        // Batter slopes as run per metre of height: 1:1.5 in cut, 1:2 in fill.
        public const float CutBatterRun = 1.5f;
        public const float FillBatterRun = 2f;
        private const float EdgeFadeMeters = 15f;

        /// <summary>Height change for a cell <paramref name="beyondBench"/> metres outside the flat bench: the
        /// full <paramref name="rise"/> on the bench, else only what the cut/fill batter needs (0 once it daylights).</summary>
        public static float BatterOffset(float rise, float beyondBench)
        {
            if (beyondBench <= 0f)
                return rise;
            return rise < 0f
                ? Mathf.Min(0f, rise + beyondBench / CutBatterRun)
                : Mathf.Max(0f, rise - beyondBench / FillBatterRun);
        }

        private static float EdgeFade(float distance, float radius)
        {
            var t = Mathf.Clamp01((radius - distance) / EdgeFadeMeters);
            return t * t * (3f - 2f * t);
        }
    }
}
