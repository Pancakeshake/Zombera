using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Relaxes narrow erosion grooves on settled mountain flanks outside pass floors.</summary>
    public static class MountainPassFlankSmoothing
    {
        private static readonly int[] BlurWeights = { 1, 6, 15, 20, 15, 6, 1 };
        private const int BlurRadius = 3;
        private const float FlankTaperMeters = 60f;

        /// <summary>Keep the original city pass centerlines available after hydrology and road planning.</summary>
        public static void ProtectCarvedFloors(LandformField field, CityPassCarver.Report report)
        {
            if (field == null)
                return;
            field.CarvedPassFloors = null;
            if (report == null)
                return;
            foreach (var corridor in report.Corridors)
            {
                if (corridor.Carved && corridor.Stations is { Length: >= 2 })
                {
                    field.CarvedPassFloors ??= new();
                    field.CarvedPassFloors.Add((corridor.Stations, corridor.FloorHalfWidthMeters));
                }
            }
        }

        public static int Apply(LandformField field, OrogenPlan orogen, HydrologyPlan hydrology,
            LandformProfile profile, IReadOnlyList<CityFlattenPad> pads, IReadOnlyList<RoadPolyline> roads,
            List<Rect> changedBounds)
        {
            if (field == null || orogen == null || orogen.Ranges.Length == 0 || profile == null ||
                hydrology == null || field.Width != hydrology.Width || field.Height != hydrology.Height)
                return 0;

            if (field.SmoothedPassFlankBounds != null)
            {
                changedBounds?.AddRange(field.SmoothedPassFlankBounds);
                return 0;
            }

            var protectedCells = BuildProtectedCells(field, hydrology, pads, roads);
            var protectionDistance = BiomeOceanDistance.BuildFromMask(
                protectedCells, field.Width, field.Height, field.CellSize, FlankTaperMeters + field.CellSize);
            var source = field.WorldHeights;
            var blurredAcross = BlurAcrossRows(field, source);
            var bounds = new List<Rect>();
            var samples = new FlankSamples(field, orogen, profile.PassCorridorHalfWidthMeters,
                protectionDistance, blurredAcross);
            var changed = 0;
            for (var z = BlurRadius; z < field.Height - BlurRadius; z++)
                changed += SmoothRow(in samples, z, bounds);
            field.SmoothedPassFlankBounds = bounds;
            changedBounds?.AddRange(bounds);
            return changed;
        }

        private static bool[] BuildProtectedCells(LandformField field, HydrologyPlan hydrology,
            IReadOnlyList<CityFlattenPad> pads, IReadOnlyList<RoadPolyline> roads)
        {
            var protectedCells = ShelteredBeachGrading.BuildProtectedCells(field, hydrology, pads, roads);
            for (var i = 0; i < protectedCells.Length; i++)
                protectedCells[i] |= hydrology.DepthMeters[i] > 0f;
            ProtectPassFloors(field, protectedCells);
            return protectedCells;
        }

        private static void ProtectPassFloors(LandformField field, bool[] protectedCells)
        {
            if (field.CarvedPassFloors == null)
                return;
            foreach (var (stations, halfWidth) in field.CarvedPassFloors)
            {
                var radius = halfWidth + field.CellSize * 1.5f;
                for (var i = 1; i < stations.Length; i++)
                    ShelteredBeachGrading.ProtectRoadSegment(field, protectedCells, stations[i - 1], stations[i], radius);
            }
        }

        private static float[] BlurAcrossRows(LandformField field, float[] source)
        {
            var blurred = new float[source.Length];
            for (var z = 0; z < field.Height; z++)
            for (var x = BlurRadius; x < field.Width - BlurRadius; x++)
            {
                var index = field.Index(x, z);
                blurred[index] = SampleBlur(source, index, 1);
            }
            return blurred;
        }

        private static int SmoothRow(in FlankSamples samples, int z, List<Rect> bounds)
        {
            var changed = 0;
            var start = -1;
            for (var x = BlurRadius; x < samples.Field.Width - BlurRadius; x++)
            {
                var smoothed = TrySmoothCell(in samples, x, z);
                if (smoothed)
                    changed++;
                ShelteredBeachGrading.TrackChangedRun(samples.Field, bounds, x, z, smoothed, ref start);
            }

            ShelteredBeachGrading.TrackChangedRun(samples.Field, bounds, samples.Field.Width - BlurRadius,
                z, false, ref start);
            return changed;
        }

        private static bool TrySmoothCell(in FlankSamples samples, int x, int z)
        {
            var field = samples.Field;
            var index = field.Index(x, z);
            var height = field.WorldHeights[index];
            var protect = samples.ProtectionDistance[index];
            if (height <= 140f || protect <= 0f)
                return false;

            var position = field.CellCenterXZ(x, z);
            var weight = SamplePassFlankWeight(in samples, position);
            weight *= Mathf.SmoothStep(0f, 1f, (height - 140f) / 100f);
            weight *= Mathf.SmoothStep(0f, 1f, protect / FlankTaperMeters);
            if (weight <= 0f)
                return false;

            var mean = SampleBlur(samples.BlurredAcross, index, field.Width);
            var delta = Mathf.Clamp((mean - height) * 0.85f, -12f, 12f) * weight;
            if (Mathf.Abs(delta) <= 0.02f)
                return false;
            field.WorldHeights[index] = height + delta;
            return true;
        }

        private static float SamplePassFlankWeight(in FlankSamples samples, Vector2 position)
        {
            var weight = 0f;
            var fade = 1f;
            var floor = samples.PassHalfWidth + samples.Field.CellSize * 1.5f;
            foreach (var range in samples.Orogen.Ranges)
            {
                InteriorLandformRelief.SamplePassFlank(position, range, floor, out var strength, out var floorFade);
                weight = Mathf.Max(weight, strength);
                fade = Mathf.Min(fade, floorFade);
            }
            return weight * fade;
        }

        private static float SampleBlur(float[] heights, int index, int stride)
        {
            var sum = 0f;
            for (var i = 0; i < BlurWeights.Length; i++)
                sum += heights[index + (i - BlurRadius) * stride] * BlurWeights[i];
            return sum / 64f;
        }

        private readonly struct FlankSamples
        {
            public readonly LandformField Field;
            public readonly OrogenPlan Orogen;
            public readonly float PassHalfWidth;
            public readonly float[] ProtectionDistance;
            public readonly float[] BlurredAcross;

            public FlankSamples(LandformField field, OrogenPlan orogen, float passHalfWidth,
                float[] protectionDistance, float[] blurredAcross)
            {
                Field = field;
                Orogen = orogen;
                PassHalfWidth = passHalfWidth;
                ProtectionDistance = protectionDistance;
                BlurredAcross = blurredAcross;
            }
        }
    }
}
