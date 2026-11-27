namespace Zombera.World.Roads
{
    /// <summary>
    ///     Per-field cache for <see cref="TerrainRoadCostField.GetSlopeRatio" />. A* asks for the
    ///     destination cell's slope on every neighbour relaxation, and each miss samples nine
    ///     heights. Slope is a function of the field's sampled heights and pin/block state, which
    ///     are already covered by <see cref="TraversalRevision" /> and <see cref="PinRevision" />;
    ///     a revision change starts a new generation, so no stale slope is ever returned.
    /// </summary>
    public sealed partial class TerrainRoadCostField
    {
        private float[] _slopeCache;
        private byte[] _slopeCacheGeneration;
        private byte _slopeGeneration;
        private int _slopeCacheTraversalRevision = -1;
        private int _slopeCachePinRevision = -1;

        private void EnsureSlopeCache()
        {
            if (_slopeCache == null)
            {
                _slopeCache = new float[_heights.Length];
                _slopeCacheGeneration = new byte[_heights.Length];
            }

            if (_slopeCacheTraversalRevision == TraversalRevision &&
                _slopeCachePinRevision == PinRevision)
                return;

            _slopeCacheTraversalRevision = TraversalRevision;
            _slopeCachePinRevision = PinRevision;
            if (++_slopeGeneration == 0)
            {
                System.Array.Clear(_slopeCacheGeneration, 0, _slopeCacheGeneration.Length);
                _slopeGeneration = 1;
            }
        }

        private bool SlopeIsCached(int index) => _slopeCacheGeneration[index] == _slopeGeneration;

        private float CachedSlope(int index) => _slopeCache[index];

        private void CacheSlope(int index, float slope)
        {
            _slopeCache[index] = slope;
            _slopeCacheGeneration[index] = _slopeGeneration;
        }

        private float ComputeSlopeRatio(int cellX, int cellZ, float center)
        {
            var maxSlope = 0f;
            SampleNeighborSlope(cellX + 1, cellZ, center, ref maxSlope);
            SampleNeighborSlope(cellX - 1, cellZ, center, ref maxSlope);
            SampleNeighborSlope(cellX, cellZ + 1, center, ref maxSlope);
            SampleNeighborSlope(cellX, cellZ - 1, center, ref maxSlope);
            SampleNeighborSlope(cellX + 1, cellZ + 1, center, ref maxSlope, diagonal: true);
            SampleNeighborSlope(cellX - 1, cellZ + 1, center, ref maxSlope, diagonal: true);
            SampleNeighborSlope(cellX + 1, cellZ - 1, center, ref maxSlope, diagonal: true);
            SampleNeighborSlope(cellX - 1, cellZ - 1, center, ref maxSlope, diagonal: true);
            return maxSlope;
        }
    }
}
