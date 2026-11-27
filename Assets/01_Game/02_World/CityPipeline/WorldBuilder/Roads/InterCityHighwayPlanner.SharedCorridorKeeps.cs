using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // R257e3: a shared run is kept only where the other road's own tunnel chord (HighwayTunnelChordRewriter)
    // will bore, because a cut piece left inside that bore drops the tunnel (R257d s2 lost bore 200000).
    public sealed partial class InterCityHighwayPlanner
    {
        private static List<(float Start, float End)> KeepBoreRuns(
            List<(float Start, float End)> runs, List<Vector2> points, List<float> arcs, List<SharedRoad> roads,
            LandformField field, RoadNetworkSettings settings, float seaLevelWorldY)
        {
            if (runs.Count == 0 || field == null || settings == null || !settings.enableMountainTunnels)
                return runs;
            var chords = PredictChords(runs, points, arcs, roads, field, settings, seaLevelWorldY);
            var kept = new List<(float Start, float End)>(runs.Count);
            foreach (var run in runs)
            {
                if (!IsInsideOtherBore(run, points, arcs, roads, chords))
                    kept.Add(run);
            }

            return kept;
        }

        // Only the roads a run end lands on: a chord search per highway per route is too slow.
        private static Dictionary<List<Vector2>, (int Entry, int Exit)> PredictChords(
            List<(float Start, float End)> runs, List<Vector2> points, List<float> arcs, List<SharedRoad> roads,
            LandformField field, RoadNetworkSettings settings, float seaLevelWorldY)
        {
            var chords = new Dictionary<List<Vector2>, (int Entry, int Exit)>();
            foreach (var run in runs)
            {
                AddChord(PointAtArc(points, arcs, run.Start), roads, chords, field, settings, seaLevelWorldY);
                AddChord(PointAtArc(points, arcs, run.End), roads, chords, field, settings, seaLevelWorldY);
            }

            return chords;
        }

        private static void AddChord(
            Vector2 point, List<SharedRoad> roads, Dictionary<List<Vector2>, (int Entry, int Exit)> chords,
            LandformField field, RoadNetworkSettings settings, float seaLevelWorldY)
        {
            if (!TryFindNearestSegment(point, roads, out var road, out _) || chords.ContainsKey(road))
                return;
            chords[road] = HighwayTunnelChordRewriter.TryPredictChord(
                road, field, settings, seaLevelWorldY, out var entry, out var exit)
                ? (entry, exit)
                : (-1, -1);
        }

        private static bool IsInsideOtherBore((float Start, float End) run, List<Vector2> points, List<float> arcs,
            List<SharedRoad> roads, Dictionary<List<Vector2>, (int Entry, int Exit)> chords)
        {
            return IsInsideBore(PointAtArc(points, arcs, run.Start), roads, chords) ||
                   IsInsideBore(PointAtArc(points, arcs, run.End), roads, chords);
        }

        // A cut end inside the other road's chord span means the tunnel would be dropped by that cut (R257d s2).
        private static bool IsInsideBore(Vector2 point, List<SharedRoad> roads,
            Dictionary<List<Vector2>, (int Entry, int Exit)> chords)
        {
            if (!TryFindNearestSegment(point, roads, out var road, out var segment))
                return false;
            return chords.TryGetValue(road, out var chord) && chord.Entry >= 0 &&
                   chord.Entry < segment && segment <= chord.Exit;
        }

        private static bool IsAllShared(List<Vector2> piece, List<SharedRoad> roads)
        {
            foreach (var vertex in piece)
            {
                if (!TrySnapToRoad(vertex, roads, out var foot) || (vertex - foot).magnitude >= JoinOffsetMeters)
                    return false;
            }

            return true;
        }

        private static bool TryFindNearestSegment(Vector2 point, List<SharedRoad> roads,
            out List<Vector2> road, out int segment)
        {
            road = null;
            segment = -1;
            var best = float.PositiveInfinity;
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].Points;
                for (var i = 1; i < points.Count; i++)
                {
                    var a = points[i - 1];
                    var vector = points[i] - a;
                    var segmentSq = vector.sqrMagnitude;
                    if (segmentSq <= 1e-5f)
                        continue;
                    var t = Mathf.Clamp01(Vector2.Dot(point - a, vector) / segmentSq);
                    var distance = (a + vector * t - point).sqrMagnitude;
                    if (distance >= best)
                        continue;
                    best = distance;
                    road = points;
                    segment = i;
                }
            }

            return segment >= 0;
        }
    }
}
