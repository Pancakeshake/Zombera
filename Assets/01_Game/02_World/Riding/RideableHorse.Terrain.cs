// Scope: the terrain sample ahead of the horse - slope, water, building, terrain trees - plus the footprint cast.
using UnityEngine;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.Riding;
using Zombera.World;

namespace Zombera.World.Riding
{
    public sealed partial class RideableHorse
    {
        private const int TerrainHitCapacity = 8;
        private const float CollisionInset = 0.05f;
        private const float CollisionLift = 0.35f;
        private const float MinimumHalfExtent = 0.05f;
        private const float MinimumProbeDistance = 0.05f;
        private const float TerrainSampleIntervalSeconds = 0.1f;
        private const float AheadFraction = 0.5f;

        private readonly RaycastHit[] _terrainHits = new RaycastHit[TerrainHitCapacity];

        private TerrainSample _lastTerrainSample;
        private Terrain _lastTerrain;
        private float _terrainSampleTimer;
        private bool _hasTerrainSample;

        private TerrainSample BuildTerrainSample(float deltaSeconds)
        {
            if (!_hasTerrainSample)
            {
                _lastTerrainSample = SampleTerrain();
                _hasTerrainSample = true;
                _terrainSampleTimer = TerrainSampleIntervalSeconds;
            }
            else
            {
                _terrainSampleTimer -= deltaSeconds;
                if (_terrainSampleTimer <= 0f)
                {
                    _terrainSampleTimer = TerrainSampleIntervalSeconds;
                    _lastTerrainSample = SampleTerrain();
                }
            }

            // The obstacle cast moves with the horse, so it runs every frame even while the other fields are cached.
            var sample = _lastTerrainSample;
            sample.GroundKnown = _groundKnown;
            sample.ObstacleBlocked = IsObstacleAhead(deltaSeconds);
            return sample;
        }

        /// <summary>Slope, water, building and tree state at a point half a body length ahead.</summary>
        private TerrainSample SampleTerrain()
        {
            TerrainSample sample = default;
            var ahead = _halfLength * AheadFraction;
            var radians = _state.YawDegrees * Mathf.Deg2Rad;
            var x = _state.X + (Mathf.Sin(radians) * ahead);
            var z = _state.Z + (Mathf.Cos(radians) * ahead);
            var y = _grounding.Initialized ? _grounding.Y : transform.position.y;
            var point = new Vector3(x, y, z);

            var terrain = TerrainResolver.ResolveTerrainForPosition(point, _lastTerrain);
            if (terrain != null) _lastTerrain = terrain;

            sample.SlopeDegrees = SampleSlopeDegrees(terrain, point);
            sample.WaterDepth = SampleWaterDepth(point);
            sample.InsideBuilding = HouseRegistry.TryGetHouseAt(point, out _);
            sample.TreeBlocked = SampleTreeBlocked(terrain, x, z);
            return sample;
        }

        private float SampleSlopeDegrees(Terrain terrain, Vector3 point)
        {
            if (terrain == null || terrain.terrainData == null) return 0f;

            var data = terrain.terrainData;
            var size = data.size;
            if (size.x <= 0f || size.z <= 0f) return 0f;

            var origin = terrain.GetPosition();
            var u = Mathf.Clamp01((point.x - origin.x) / size.x);
            var v = Mathf.Clamp01((point.z - origin.z) / size.z);
            var normal = data.GetInterpolatedNormal(u, v);
            return HeadingSlope.Degrees(normal.x, normal.y, normal.z, _state.YawDegrees);
        }

        private static float SampleWaterDepth(Vector3 point)
        {
            return HorseWaterQuery.WaterDepthAt(point.x, point.z);
        }

        private bool SampleTreeBlocked(Terrain terrain, float x, float z)
        {
            var index = TerrainTreeIndex.Shared;
            index.Prune();
            return terrain != null && index.AnyWithin(terrain, x, z);
        }

        /// <summary>Footprint BoxCast along this step, ignoring initial overlaps, terrain, own children and Units.</summary>
        private bool IsObstacleAhead(float deltaSeconds)
        {
            var distance = Mathf.Max(MinimumProbeDistance, _state.Speed * deltaSeconds);
            var radians = _state.YawDegrees * Mathf.Deg2Rad;
            var direction = new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians));
            var halfHeight = Mathf.Max(0.1f, (BodyHeight * 0.5f) - CollisionInset);
            var halfExtents = new Vector3(
                Mathf.Max(MinimumHalfExtent, _halfWidth - CollisionInset),
                halfHeight,
                Mathf.Max(MinimumHalfExtent, _halfLength - CollisionInset));
            var baseY = _grounding.Initialized ? _grounding.Y : transform.position.y;
            var origin = new Vector3(_state.X, baseY + CollisionLift + halfHeight, _state.Z);
            var orientation = Quaternion.Euler(0f, _state.YawDegrees, 0f);

            var count = Physics.BoxCastNonAlloc(
                origin,
                halfExtents,
                direction,
                _terrainHits,
                orientation,
                distance,
                ~0,
                QueryTriggerInteraction.Ignore);
            return TryFindNearestHit(count);
        }

        private bool TryFindNearestHit(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var hit = _terrainHits[i];
                // An initial overlap reports distance 0 with no usable normal; it must not pin the horse.
                if (hit.distance <= 0f) continue;
                if (!IsStaticWorldHit(in hit)) continue;

                return true;
            }

            return false;
        }

        private bool IsStaticWorldHit(in RaycastHit hit)
        {
            var collider = hit.collider;
            if (collider == null) return false;
            if (collider is TerrainCollider) return false;
            if (collider.transform == transform || collider.transform.IsChildOf(transform)) return false;

            return collider.GetComponentInParent<Unit>() == null;
        }
    }
}
