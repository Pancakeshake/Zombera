using System;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World
{
    internal sealed class RegionalBusRoadSurface
    {
        private readonly WorldBuilderService _world;
        private readonly RaycastHit[] _deckHits = new RaycastHit[16];

        public RegionalBusRoadSurface(WorldBuilderService world) => _world = world;

        public bool TryRoadPoint(RegionalBusPose pose, out Vector3 position, out Vector3 heading)
        {
            heading = new Vector3(pose.ForwardXZ.x, 0f, pose.ForwardXZ.y);
            if (!TryTerrainPoint(pose.PositionXZ, out position) || heading.sqrMagnitude < 0.01f)
                return false;
            position.y = RoadHeight(pose.PositionXZ, pose.RoadId, position.y);
            if (TryRestoredDeck(pose.RoadId, position, out var deck))
                position.y = deck;
            if (pose.StopId != 0)
                return true;
            var ahead = pose.PositionXZ + pose.ForwardXZ * 1.5f;
            var behind = pose.PositionXZ - pose.ForwardXZ * 1.5f;
            if (TryTerrainPoint(ahead, out var front) && TryTerrainPoint(behind, out var rear))
                heading.y = Mathf.Clamp((RoadHeight(ahead, pose.RoadId, front.y) -
                    RoadHeight(behind, pose.RoadId, rear.y)) / 3f, -0.3f, 0.3f);
            return true;
        }

        public bool TryTerrainPoint(Vector2 xz, out Vector3 point)
        {
            point = new Vector3(xz.x, 0f, xz.y);
            var session = _world.Session;
            if (session.TileSizeMeters <= 0f || _world.TileCatalog == null)
                return false;
            var tile = (xz - session.WorldOriginXZ) / session.TileSizeMeters;
            var coord = new WorldTileCoord(Mathf.FloorToInt(tile.x), Mathf.FloorToInt(tile.y));
            if (!_world.TileCatalog.TryGetTile(coord, out var info) || info.Terrain == null)
                return false;
            point.y = info.Terrain.SampleHeight(point) + info.Terrain.transform.position.y;
            return true;
        }

        private float RoadHeight(Vector2 xz, int road, float ground)
        {
            if (TryInfrastructureHeight(xz, road, out var height))
                return height;
            if (HighwayRoadHeightProfiles.TryGet(road, out var profile))
                return profile.SampleHeightAlongPath(xz);
            return ground + 0.08f;
        }

        private bool TryInfrastructureHeight(Vector2 xz, int road, out float height)
        {
            var crossings = _world.Artifacts.Crossings ?? WaterCrossingBuildCache.Active;
            if (crossings != null)
                foreach (var span in crossings)
                    if (span.RoadId == road && span.Policy is WaterCrossingPolicy.Bridge or WaterCrossingPolicy.Causeway &&
                        TrySpanFraction(xz, span.EntryXZ, span.ExitXZ, out var station))
                    {
                        height = Mathf.Lerp(span.EntryDeckWorldY, span.ExitDeckWorldY, station);
                        return true;
                    }
            var tunnels = _world.Artifacts.Tunnels ?? MountainTunnelBuildCache.Active;
            if (tunnels != null)
                foreach (var tunnel in tunnels)
                    if (tunnel.RoadId == road && TrySpanFraction(xz, tunnel.EntryXZ, tunnel.ExitXZ, out var station))
                    {
                        height = Mathf.Lerp(tunnel.EntryWorldY, tunnel.ExitWorldY, station);
                        return true;
                    }
            height = default;
            return false;
        }

        // Loaded worlds may have only the saved bridge and tunnel meshes.
        private bool TryRestoredDeck(int road, Vector3 roadPoint, out float height)
        {
            height = roadPoint.y;
            if ((_world.Artifacts.Crossings ?? WaterCrossingBuildCache.Active) != null &&
                (_world.Artifacts.Tunnels ?? MountainTunnelBuildCache.Active) != null)
                return false;
            var count = Physics.RaycastNonAlloc(roadPoint + Vector3.up * 32f, Vector3.down, _deckHits, 180f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            return FindRestoredDeck(count, road, ref height);
        }

        private bool FindRestoredDeck(int count, int road, ref float height)
        {
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _deckHits[i];
                if (hit.normal.y < 0.8f || !IsRoadDeck(hit.collider.transform, road))
                    continue;
                if (!found || hit.point.y > height)
                    height = hit.point.y;
                found = true;
            }
            return found;
        }

        private static bool IsRoadDeck(Transform node, int road)
        {
            var tunnelFloor = node.TryGetComponent<TunnelNavFloor>(out _);
            for (var parent = node; parent != null; parent = parent.parent)
            {
                var name = parent.name;
                if (name.StartsWith("Tunnel_R", StringComparison.Ordinal))
                    return tunnelFloor && HasRoadId(name, 8, road);
                if (name.StartsWith("Bridge_R", StringComparison.Ordinal))
                    return HasRoadId(name, 8, road) && node.TryGetComponent<MeshCollider>(out _);
            }
            return false;
        }

        private static bool HasRoadId(string name, int start, int road)
        {
            var end = name.IndexOf('_', start);
            return end > start && int.TryParse(name.AsSpan(start, end - start), out var id) && id == road;
        }

        private static bool TrySpanFraction(Vector2 point, Vector2 entry, Vector2 exit, out float station)
        {
            var span = exit - entry;
            var lengthSquared = span.sqrMagnitude;
            station = Vector2.Dot(point - entry, span) / Mathf.Max(0.0001f, lengthSquared);
            return station is >= 0f and <= 1f && lengthSquared > 0.0001f &&
                (point - (entry + span * station)).sqrMagnitude <= 25f;
        }
    }
}
