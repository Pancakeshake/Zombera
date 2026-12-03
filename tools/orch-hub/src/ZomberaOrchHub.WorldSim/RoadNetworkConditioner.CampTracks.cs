// Retains authored wilderness access routes while city-only cleanup simplifies the paved network.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private static List<RoadPolyline> JoinCampTracks(List<RoadPolyline> roads, List<RoadPolyline> tracks,
            List<WorldSimBuildingMeta> buildings)
        {
            SubdivideRoads(tracks, MaxSegmentLenM);
            if (buildings?.Count > 0) PushClearOfBuildings(tracks, buildings);
            var firstTrack = roads.Count;
            var nextId = AppendTracks(roads, tracks);
            var grid = BuildSegmentGrid(roads);
            var splits = new Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>>();
            for (var i = firstTrack; i < roads.Count; i++)
            {
                TrySnapEndpoint(roads, i, 0, grid, EndpointWeldM * EndpointWeldM, TSplitSnapM * TSplitSnapM, splits);
                TrySnapEndpoint(roads, i, roads[i].pointsXZ.Count - 1, grid, EndpointWeldM * EndpointWeldM, TSplitSnapM * TSplitSnapM, splits);
            }
            // Each small set of tracks touches only a few cells of the complete street grid.
            // Reindex the tracks after snapping so a mouth moved into the next cell is considered.
            var trackCells = BuildSegmentGrid(tracks);
            var seen = new HashSet<long>();
            foreach (var (key, localTracks) in trackCells)
            {
                if (!grid.TryGetValue(key, out var neighbours)) continue;
                foreach (var local in localTracks)
                    SplitTrackCrossings(roads, firstTrack + local, neighbours, seen, splits);
            }
            return ApplySplits(roads, splits, nextId);
        }

        private static int AppendTracks(List<RoadPolyline> roads, List<RoadPolyline> tracks)
        {
            var used = new HashSet<int>();
            int next = 1;
            foreach (var road in roads)
            {
                used.Add(road.id);
                next = Math.Max(next, road.id + 1);
            }
            foreach (var track in tracks)
            {
                if (!used.Add(track.id)) { track.id = next++; used.Add(track.id); }
                next = Math.Max(next, track.id + 1);
                roads.Add(track);
            }
            return next;
        }

        private static void SplitTrackCrossings(List<RoadPolyline> roads, int track, List<int> candidates, HashSet<long> seen,
            Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            foreach (var other in candidates)
            {
                if (track == other) continue;
                int lo = Math.Min(track, other), hi = Math.Max(track, other);
                if (seen.Add(((long)lo << 32) | (uint)hi))
                    FindPolylineCrossings(roads, lo, hi, splits);
            }
        }
    }
}
