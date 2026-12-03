// Preserve the live street graph on the atlas. Separate line pairs keep close, unconnected streets apart.
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedMapControl
    {
        private readonly Vector2[][] _roadBatches = new Vector2[4][];

        private static byte MapRoadTier(RoadPolyline road)
        {
            if (road.isDirtTrack) return 3;
            if (road.roadClass == RoadClass.Highway) return 2;
            if (road.roadClass == RoadClass.Arterial || road.isRegionalConnector) return 1;
            return 0;
        }

        private void AddLiveRoad(RoadPolyline road, byte tier, List<Vector2> flat)
        {
            int start = flat.Count;
            var points = road.pointsXZ;
            // Retain the first and last point of every street. Sample dense mesh subdivisions at atlas scale.
            var last = points[0];
            flat.Add(new Vector2(last.x / _worldW, last.y / _worldH));
            for (int i = 1; i < points.Count - 1; i++)
            {
                var p = points[i];
                if ((p - last).sqrMagnitude < 36f) continue;
                flat.Add(new Vector2(p.x / _worldW, p.y / _worldH));
                last = p;
            }
            var end = points[^1];
            flat.Add(new Vector2(end.x / _worldW, end.y / _worldH));
            _roads.Add(new PolylineRecord(start, flat.Count - start, tier, road.widthMeters));
        }

        private void BuildMapRoadBatches()
        {
            var tiers = new[] { new List<Vector2>(), new List<Vector2>(), new List<Vector2>(), new List<Vector2>() };
            foreach (var road in _roads)
            {
                var batch = tiers[road.Tier];
                for (var i = 1; i < road.Count; i++)
                {
                    var a = _roadPts[road.Start + i - 1];
                    var b = _roadPts[road.Start + i];
                    if (a == b) continue;
                    batch.Add(new Vector2(a.X, 1f - a.Y));
                    batch.Add(new Vector2(b.X, 1f - b.Y));
                }
            }
            for (int i = 0; i < tiers.Length; i++) _roadBatches[i] = tiers[i].ToArray();
        }

        private void DrawRoadTier(int tier, Color color, float pixels, Rect2 map)
        {
            var segments = _roadBatches[tier];
            if (segments?.Length > 0) DrawMultiline(segments, color, pixels / map.Size.X, true);
        }

        private bool MapCoversLiveRoads()
        {
            int record = 0;
            foreach (var road in _liveScene.Polylines)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                if (record >= _roads.Count) return false;
                var map = _roads[record++];
                var first = road.pointsXZ[0];
                var last = road.pointsXZ[^1];
                if (map.Tier != MapRoadTier(road) || _roadPts[map.Start] != new Vector2(first.x / _worldW, first.y / _worldH)
                    || _roadPts[map.Start + map.Count - 1] != new Vector2(last.x / _worldW, last.y / _worldH)) return false;
            }
            return _roads.Count == record;
        }
    }
}
