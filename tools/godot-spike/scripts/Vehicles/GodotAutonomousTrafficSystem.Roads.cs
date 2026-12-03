// Selects streamed paved roads for ambient traffic. Camp tracks remain available for player vehicles.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotAutonomousTrafficSystem
    {
        private void ExtractRoadTracks(LoadedWorldSimScene scene, Vector2 focusXZ)
        {
            _tracks.Clear();
            _intersections.Clear();
            if (scene?.Polylines == null || scene.Polylines.Count == 0)
                BuildSyntheticIntersectionTracks(focusXZ);
            else
                AddPavedTracks(scene, focusXZ);
            BuildConnectivityAndIntersections();
        }

        private void AddPavedTracks(LoadedWorldSimScene scene, Vector2 focus)
        {
            var roads = scene.RoadGrid == null ? scene.Polylines : scene.QueryPavedRoadsNear(focus.X, focus.Y, 440f);
            var scored = new List<(RoadLaneTrack Track, float Score)>(Math.Min(roads.Count, 128));
            foreach (var road in roads)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2 || road.isServiceLane || road.isDirtTrack) continue;
                var points = new Vector2[road.pointsXZ.Count];
                for (int i = 0; i < points.Length; i++) points[i] = new Vector2(road.pointsXZ[i].x, road.pointsXZ[i].y);
                float length = ComputePolylineLength(points);
                if (length < 18f) continue;
                var track = CreateAmbientTrack(road, points, length);
                if (scene.TunnelTrafficLinks.Contains(road)) track.TunnelGrade = road.profileY;
                scored.Add((track, ScoreTrack(track, focus)));
            }
            scored.Sort((a, b) => a.Score.CompareTo(b.Score));
            for (int i = 0; i < Math.Min(48, scored.Count); i++) _tracks.Add(scored[i].Track);
        }

        private static RoadLaneTrack CreateAmbientTrack(RoadPolyline road, Vector2[] points, float length)
        {
            float width = Math.Clamp(road.widthMeters > 1f ? road.widthMeters : 7.5f, 5.5f, 14f);
            var span = points[^1] - points[0];
            return new RoadLaneTrack
            {
                RoadId = road.id, Points = points, WidthM = width, TotalLengthM = length,
                SpeedLimitMps = width >= 9f ? 10.5f : 9.2f, IsEastWest = MathF.Abs(span.X) >= MathF.Abs(span.Y)
            };
        }

        private static float ScoreTrack(RoadLaneTrack track, Vector2 focus)
        {
            ProjectPointOnPolyline(track.Points, focus, out _, out var distanceSquared, out _);
            float distance = MathF.Sqrt(distanceSquared);
            float proximityBonus = distance < 16f ? 140f : distance < 45f ? 75f : 0f;
            float widthBonus = track.WidthM >= 9f ? 28f : track.WidthM >= 7.5f ? 10f : 0f;
            return distance - proximityBonus - widthBonus - MathF.Min(track.TotalLengthM, 160f) * 0.08f;
        }
    }
}
