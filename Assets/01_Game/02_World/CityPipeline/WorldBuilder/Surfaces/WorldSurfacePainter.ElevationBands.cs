using System.Threading;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Elevation bands for the snow line and the summit-cap band, derived from the world's OWN
    /// elevation distribution instead of fixed metres.
    /// </summary>
    /// <remarks>
    /// The authored <c>_snow*</c> / <c>_peakExclusive*</c> metres were tuned against an assumed
    /// peak budget of roughly 1200–1400 m. A world whose real budget is smaller never reaches them,
    /// so every "above N metres" band silently paints nothing — measured on the current world:
    /// 1213 m maximum, only 0.43 % of cells above 780 m, and the Snow layer written on ZERO texels
    /// for the whole map. Expressing the authored metres as FRACTIONS of the budget they were tuned
    /// against, then re-applying those fractions to the budget actually measured, keeps the authored
    /// intent while removing the calibration dependency.
    ///
    /// The budget is measured in the same frame the bands are compared in (<c>WorldHeights</c> minus
    /// the painter's own <c>seaLevel</c>), so a sea-level estimate that is itself offset cannot shift
    /// the bands — the offset cancels on both sides.
    /// </remarks>
    public sealed partial class WorldSurfacePainter
    {
        [Header("Elevation bands (self-calibrating)")]
        [Tooltip("Derive the snow line and summit band from the world's measured elevation budget. " +
                 "Off uses the authored metres below verbatim.")]
        [SerializeField] private bool _deriveElevationBandsFromWorld = true;

        [Tooltip("The peak budget (metres above sea) the authored snow/peak metres were tuned against. " +
                 "Changing a metre value above without changing this re-scales every derived band.")]
        [Min(100f)]
        [SerializeField] private float _authoredPeakBudgetMeters = 1300f;

        [Tooltip("Percentile of the world's sampled heights treated as the peak budget.")]
        [Range(0.95f, 0.9999f)]
        [SerializeField] private float _peakBudgetPercentile = 0.995f;

        /// <summary>Samples drawn from the landform field when measuring the budget.</summary>
        private const int BudgetSampleTarget = 262144;

        private const int BudgetBucketCount = 512;

        /// <summary>Below this the measurement is noise, so the authored metres are kept.</summary>
        private const float MinimumUsableBudgetMeters = 120f;

        private LandformField _bandField;
        private float _bandSeaLevel;
        private bool _bandReady;
        private float _bandBudgetMeters;
        private float _bandSnowMin;
        private float _bandSnowFull;
        private float _bandPeakMin;
        private float _bandPeakFull;

        /// <summary>Elevation the snow starts at, in metres above the painter's sea level.</summary>
        private float SnowMinElevation => _bandReady ? _bandSnowMin : _snowMinElevationMeters;

        /// <summary>Elevation the snow reaches full strength at.</summary>
        private float SnowFullElevation => _bandReady ? _bandSnowFull : _snowFullElevationMeters;

        /// <summary>Elevation the summit band starts replacing other surfaces at.</summary>
        private float PeakExclusiveMinElevation =>
            _bandReady ? _bandPeakMin : _peakExclusiveMinElevationMeters;

        /// <summary>Elevation the summit band fully owns the surface at.</summary>
        private float PeakExclusiveFullElevation =>
            _bandReady ? _bandPeakFull : _peakExclusiveFullElevationMeters;

        /// <summary>
        /// Measures the world's elevation budget once per field and sea level, then rescales the
        /// authored bands onto it. Repeat calls are a two-field comparison.
        /// </summary>
        private void EnsureWorldElevationBands(LandformField field, float seaLevel)
        {
            if (field?.WorldHeights == null || field.WorldHeights.Length == 0)
                return;
            if (_bandReady && _bandField == field && Mathf.Approximately(_bandSeaLevel, seaLevel))
                return;

            _bandField = field;
            _bandSeaLevel = seaLevel;
            _bandReady = false;
            if (!_deriveElevationBandsFromWorld)
                return;

            MeasureElevationBudget(field, seaLevel, out var budget, out var sampleCount);
            if (budget < MinimumUsableBudgetMeters)
            {
                Debug.LogWarning(
                    $"[WorldSurfacePainter] measured peak budget {budget:F0} m is below " +
                    $"{MinimumUsableBudgetMeters:F0} m ({sampleCount} samples) — keeping the authored " +
                    "snow / peak metres.");
                return;
            }

            ApplyBudgetToBands(budget);
            _bandReady = true;
            Debug.Log(
                $"[WorldSurfacePainter] elevation bands from world budget={budget:F0}m " +
                $"(p{_peakBudgetPercentile * 100f:F1}, {sampleCount} samples, authored budget=" +
                $"{_authoredPeakBudgetMeters:F0}m) snowMin={_bandSnowMin:F0} snowFull={_bandSnowFull:F0} " +
                $"peakMin={_bandPeakMin:F0} peakFull={_bandPeakFull:F0} seaLevel={seaLevel:F1}");
        }

        /// <summary>
        /// Rescales each authored band by the ratio of the measured budget to the budget the authored
        /// metres were tuned against.
        /// </summary>
        private void ApplyBudgetToBands(float budget)
        {
            var scale = budget / Mathf.Max(MinimumUsableBudgetMeters, _authoredPeakBudgetMeters);
            _bandSnowMin = _snowMinElevationMeters * scale;
            _bandSnowFull = _snowFullElevationMeters * scale;
            _bandPeakMin = _peakExclusiveMinElevationMeters * scale;
            _bandPeakFull = _peakExclusiveFullElevationMeters * scale;
        }

        /// <summary>
        /// Histograms the field's heights on a regular stride and reads the budget percentile off it.
        /// The stride is chosen from the field size so the sample count is bounded, which keeps this
        /// off the paint budget's back regardless of world resolution.
        /// </summary>
        private void MeasureElevationBudget(
            LandformField field,
            float seaLevel,
            out float budgetAboveSea,
            out int sampleCount)
        {
            var heights = field.WorldHeights;
            var stride = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(heights.Length / (float)BudgetSampleTarget)));
            SampleHeightRange(heights, stride, out var minimum, out var maximum, out sampleCount);
            budgetAboveSea = 0f;
            if (sampleCount <= 0 || maximum - minimum < 1f)
                return;

            var bucketSize = (maximum - minimum) / BudgetBucketCount;
            var histogram = new int[BudgetBucketCount];
            FillHeightHistogram(heights, stride, minimum, bucketSize, histogram);
            var budget = minimum + bucketSize * (BandAtPercentile(histogram, sampleCount) + 0.5f);
            budgetAboveSea = budget - seaLevel;
        }

        /// <summary>First pass: the sampled height range, so the histogram can be sized to it.</summary>
        private static void SampleHeightRange(
            float[] heights,
            int stride,
            out float minimum,
            out float maximum,
            out int sampleCount)
        {
            minimum = float.MaxValue;
            maximum = float.MinValue;
            sampleCount = 0;
            for (var i = 0; i < heights.Length; i += stride)
            {
                var height = heights[i];
                if (float.IsNaN(height))
                    continue;
                if (height < minimum)
                    minimum = height;
                if (height > maximum)
                    maximum = height;
                sampleCount++;
            }
        }

        private static void FillHeightHistogram(
            float[] heights,
            int stride,
            float minimum,
            float bucketSize,
            int[] histogram)
        {
            var inverse = 1f / bucketSize;
            for (var i = 0; i < heights.Length; i += stride)
            {
                var height = heights[i];
                if (float.IsNaN(height))
                    continue;
                var bucket = (int)((height - minimum) * inverse);
                histogram[Mathf.Clamp(bucket, 0, histogram.Length - 1)]++;
            }
        }

        /// <summary>Index of the band the requested percentile of the samples falls in.</summary>
        private int BandAtPercentile(int[] histogram, int sampleCount)
        {
            var target = sampleCount * _peakBudgetPercentile;
            var running = 0L;
            for (var band = 0; band < histogram.Length; band++)
            {
                running += histogram[band];
                if (running >= target)
                    return band;
            }

            return histogram.Length - 1;
        }

        // ---------------------------------------------------------------- write tally

        /// <summary>Texels each alphamap layer received from the authored-record path.</summary>
        private long[] _semanticWriteTally;

        /// <summary>
        /// Counts one authored-record deposit. Called from parallel tile workers, so the increment is
        /// atomic; the array is sized from the palette and only read on the main thread afterwards.
        /// </summary>
        private void TallySemanticWrite(int layer)
        {
            var tally = _semanticWriteTally;
            if (tally == null || layer < 0 || layer >= tally.Length)
                return;
            Interlocked.Increment(ref tally[layer]);
            // Same deposit, second dimension: WHICH path made it. A layer index alone cannot say.
            TallyPathWrite(layer);
        }

        private void ResetSemanticWriteTally(int layerCount)
        {
            if (_semanticWriteTally == null || _semanticWriteTally.Length < layerCount)
                _semanticWriteTally = new long[layerCount];
            else
                System.Array.Clear(_semanticWriteTally, 0, _semanticWriteTally.Length);
            ResetWriteAttribution(layerCount);
            ResetAttributionCapture();
            ResetDecisionCapture();
            ResetSeamCapture();
            ResetBiomeRegimeCounts();
            ResetSnapshotCoast();
            ResetCoarseBoundary();
            ResetBoundaryLedger();
        }

        /// <summary>
        /// One line naming how many texels each layer received from the biome-record path. A layer the
        /// palette authors but this line reports as zero is not reaching the alphamap at all, which is
        /// invisible in a per-layer dominance table.
        /// </summary>
        private void LogSemanticWriteTally()
        {
            var tally = _semanticWriteTally;
            if (tally == null)
                return;
            var text = new System.Text.StringBuilder("[WorldSurfacePainter] record-layer texels ");
            for (var layer = 0; layer < tally.Length; layer++)
            {
                if (tally[layer] == 0)
                    continue;
                text.Append(ResolveLayerSemanticName(layer)).Append('=').Append(tally[layer]).Append(' ');
            }

            Debug.Log(text.ToString());
            Debug.Log(
                "[WorldSurfacePainter] inland water: beachSandBlocked=" + _inlandBeachBlockedTexels +
                " riverSandPainted=" + _inlandRiverSandTexels +
                " (fix1=" + _blockBeachSandOnInlandWater + " fix2=" + _paintRiverSandOnInlandWater +
                " guard=" + _inlandWaterGuardMeters + "m)");
            WriteAttributionReport("paint stage");
        }

        /// <summary>Semantic name for a layer index, or the index when the palette does not name it.</summary>
        private string ResolveLayerSemanticName(int layer)
        {
            foreach (var pair in _layerIndexBySemantic)
            {
                if (pair.Value == layer)
                    return pair.Key;
            }

            return "layer_" + layer;
        }
    }
}
