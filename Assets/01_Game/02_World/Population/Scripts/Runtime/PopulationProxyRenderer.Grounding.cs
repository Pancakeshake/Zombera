using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Grounding half of <see cref="PopulationProxyRenderer" />. The height comes from the same
    ///     <see cref="CityPrefabRoadNetworkBuilder.SampleGroundHeight" /> the civilian crowd caches in
    ///     <c>CivilianCrowdSystem</c>, so proxies sit on the surface the crowd walks on. The builder is resolved
    ///     lazily (at most once a second while missing) and its <c>RoadBuildTerrainSampler</c> caches the active
    ///     terrain grid, so no sample scans <c>Terrain.activeTerrains</c>. One <c>float</c> per person is stored
    ///     at bootstrap; a person is resampled only when their cell changes, never per frame.
    /// </summary>
    public sealed partial class PopulationProxyRenderer
    {
        private const float GroundLookupIntervalSeconds = 1f;
        private const float NoGround = float.NaN;

        private CityPrefabRoadNetworkBuilder _groundBuilder;
        private float _nextGroundLookupTime;

        private void EnsureGroundBuilder()
        {
            if (_groundBuilder != null) return;
            var now = Time.unscaledTime;
            if (now < _nextGroundLookupTime) return;
            _nextGroundLookupTime = now + GroundLookupIntervalSeconds;
            _groundBuilder = FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (_groundBuilder == null) return;

            // Ground became available after people were promoted: allow one resample each.
            for (var i = 0; i < _groundResolved.Length; i++) _groundResolved[i] = false;
        }

        private void EnsureGround(int person, float x, float z)
        {
            var cellX = CellX(x);
            var cellZ = CellZ(z);
            if (_groundResolved[person] && _groundCellX[person] == cellX && _groundCellZ[person] == cellZ)
                return;

            _groundCellX[person] = cellX;
            _groundCellZ[person] = cellZ;
            _groundResolved[person] = true;
            _groundY[person] = TrySampleGround(x, z, out var groundY) ? groundY : NoGround;
        }

        private bool TrySampleGround(float x, float z, out float groundY)
        {
            groundY = 0f;
            if (_groundBuilder == null) return false;
            groundY = _groundBuilder.SampleGroundHeight(new Vector2(x, z));
            return !float.IsNaN(groundY) && !float.IsInfinity(groundY);
        }

        private void EnsureGroundCapacity(int personCount)
        {
            if (personCount <= _groundY.Length) return;
            var capacity = Mathf.Max(16, personCount);
            _groundY = new float[capacity];
            _groundCellX = new int[capacity];
            _groundCellZ = new int[capacity];
            _groundResolved = new bool[capacity];
        }

        private void ResetGround()
        {
            for (var i = 0; i < _groundY.Length; i++)
            {
                _groundY[i] = NoGround;
                _groundCellX[i] = int.MinValue;
                _groundCellZ[i] = int.MinValue;
                _groundResolved[i] = false;
            }
        }
    }
}
