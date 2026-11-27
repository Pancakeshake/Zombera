using System;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Per-field cache for the destination-only part of <see cref="GetTraversalCost" />. A* asks for
    ///     the same cell's traversal cost from many source cells and over many searches; the cost formula
    ///     depends on the destination cell, the step length (orthogonal or diagonal) and the search's exact
    ///     cost parameters, not on which source cell is expanded. The edge-slope gate still runs on every
    ///     call, so this cache never changes an admissibility decision.
    ///     <para>
    ///     Both the stored value and the recomputation use the original expression order. A cache hit
    ///     returns the identical <c>float</c> the uncached formula would produce. The cache is invalidated
    ///     by the field's own traversal/pin revisions and by any change to the exact parameter set, so a
    ///     different road class or cost weighting never reuses a stale value.
    ///     </para>
    /// </summary>
    public sealed partial class TerrainRoadCostField
    {
        private float[] _traversalCostOrtho;
        private float[] _traversalCostDiagonal;
        private byte[] _traversalCostGeneration;
        private byte _traversalCostTag;
        private bool _traversalCostKeyValid;
        private int _traversalCostRevision = -1;
        private int _traversalCostPinRevision = -1;
        private float _traversalCostMaxSlopeRatio;
        private float _traversalCostSlopeWeight;
        private float _traversalCostElevationWeight;
        private float _traversalCostMountainWeight;
        private float _traversalCostMinHeight;
        private float _traversalCostHeightRange;

        /// <summary>
        ///     Selects the cache generation for the current field state and exact cost parameters. The
        ///     caller has already applied the destination-slope gate, so the cached base is only used for
        ///     cells that passed the same gate as an uncached call.
        /// </summary>
        private void EnsureTraversalCostCache(
            float maxSlopeRatio,
            float slopeCostWeight,
            float elevationCostWeight,
            float mountainProximityCostWeight,
            float minHeight,
            float heightRange)
        {
            var length = _heights.Length;
            if (_traversalCostOrtho == null || _traversalCostOrtho.Length != length)
            {
                _traversalCostOrtho = new float[length];
                _traversalCostDiagonal = new float[length];
                _traversalCostGeneration = new byte[length];
                _traversalCostTag = 1;
                _traversalCostKeyValid = false;
            }

            if (_traversalCostKeyValid &&
                _traversalCostRevision == TraversalRevision &&
                _traversalCostPinRevision == PinRevision &&
                _traversalCostMaxSlopeRatio == maxSlopeRatio &&
                _traversalCostSlopeWeight == slopeCostWeight &&
                _traversalCostElevationWeight == elevationCostWeight &&
                _traversalCostMountainWeight == mountainProximityCostWeight &&
                _traversalCostMinHeight == minHeight &&
                _traversalCostHeightRange == heightRange)
                return;

            _traversalCostKeyValid = true;
            _traversalCostRevision = TraversalRevision;
            _traversalCostPinRevision = PinRevision;
            _traversalCostMaxSlopeRatio = maxSlopeRatio;
            _traversalCostSlopeWeight = slopeCostWeight;
            _traversalCostElevationWeight = elevationCostWeight;
            _traversalCostMountainWeight = mountainProximityCostWeight;
            _traversalCostMinHeight = minHeight;
            _traversalCostHeightRange = heightRange;

            if (++_traversalCostTag == 0)
            {
                Array.Clear(_traversalCostGeneration, 0, _traversalCostGeneration.Length);
                _traversalCostTag = 1;
            }
        }

        /// <summary>
        ///     Returns the cached orthogonal/diagonal base for <paramref name="index" />, computing both
        ///     once when this generation first asks for the cell. <paramref name="cellSlope" /> is the
        ///     already-sampled destination slope used by the gate.
        /// </summary>
        private float CachedTraversalCost(
            int index,
            bool diagonal,
            float cellSlope,
            float maxSlopeRatio,
            float slopeCostWeight,
            float elevationCostWeight,
            float mountainProximityCostWeight,
            float minHeight,
            float heightRange)
        {
            if (_traversalCostGeneration[index] != _traversalCostTag)
                ComputeTraversalCostBase(index, cellSlope, maxSlopeRatio,
                    slopeCostWeight, elevationCostWeight, mountainProximityCostWeight, minHeight, heightRange);

            return diagonal ? _traversalCostDiagonal[index] : _traversalCostOrtho[index];
        }

        /// <remarks>
        ///     This is the arithmetic body of <see cref="GetTraversalCost" /> with the source-cell-dependent
        ///     gates removed. Terms and their order are unchanged; only the number of times they run changes.
        /// </remarks>
        private void ComputeTraversalCostBase(
            int index,
            float cellSlope,
            float maxSlopeRatio,
            float slopeCostWeight,
            float elevationCostWeight,
            float mountainProximityCostWeight,
            float minHeight,
            float heightRange)
        {
            var toH = _heights[index];
            var slopeTerm = maxSlopeRatio > 0.0001f
                ? slopeCostWeight * UnityEngine.Mathf.Pow(UnityEngine.Mathf.Min(cellSlope, maxSlopeRatio * 3f) / maxSlopeRatio, 2f)
                : 0f;

            var elevNorm = heightRange > 0.01f
                ? (toH - minHeight) / heightRange
                : 0f;
            var elevTerm = elevationCostWeight * elevNorm;

            var relief = _localRelief[index];
            var reliefNorm = _maxRelief > 0.01f ? relief / _maxRelief : 0f;
            var mountainTerm = mountainProximityCostWeight * reliefNorm;

            var softAdd = _softAdditive != null ? _softAdditive[index] : 0f;
            var softMul = _softMultiplier != null ? _softMultiplier[index] : 1f;

            _traversalCostOrtho[index] = CombineTraversalCost(_cellSize, slopeTerm, elevTerm, mountainTerm, softAdd, softMul);
            _traversalCostDiagonal[index] = CombineTraversalCost(
                _cellSize * 1.4142135f, slopeTerm, elevTerm, mountainTerm, softAdd, softMul);
            _traversalCostGeneration[index] = _traversalCostTag;
        }

        private float CombineTraversalCost(
            float step,
            float slopeTerm,
            float elevTerm,
            float mountainTerm,
            float softAdd,
            float softMul)
        {
            // Geometric core stays admissible vs geometric heuristic; soft is a bounded preference bias.
            var geometric = step + slopeTerm + elevTerm + mountainTerm;
            var softBias = softAdd + step * (softMul - 1f);
            var maxSoftBias = step * (SoftPreferenceMulMax - 1f) + SoftPreferenceAddMaxCells * _cellSize;
            var minSoftBias = step * (SoftPreferenceMulMin - 1f);
            softBias = UnityEngine.Mathf.Clamp(softBias, minSoftBias, maxSoftBias);
            return geometric + softBias;
        }
    }
}
