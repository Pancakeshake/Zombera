// Minimal offline stand-ins for the crowd types used by TrafficAdoptionTests' seam checks. The real
// crowd and sidewalk sources live in Zombera.World.City and are not part of the traffic assembly this
// harness links; only the surface those two test cases touch is reproduced here.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.Crowd
{
    public sealed class SidewalkPath
    {
        public SidewalkPath(int roadId, int side, Vector2[] points)
        {
            RoadId = roadId;
            Side = side;
            Points = points;
        }

        public int RoadId { get; }
        public int Side { get; }
        public Vector2[] Points { get; }
    }

    public sealed class SidewalkGraph
    {
        public static SidewalkGraph Empty { get; } = new(Array.Empty<SidewalkPath>(), 0f);

        public SidewalkGraph(SidewalkPath[] paths, float cornerLinkRadiusMeters)
        {
            Paths = paths ?? Array.Empty<SidewalkPath>();
            CornerLinkRadiusMeters = Mathf.Max(0f, cornerLinkRadiusMeters);
        }

        public SidewalkPath[] Paths { get; }
        public float CornerLinkRadiusMeters { get; }
        public int PathCount => Paths.Length;
    }

    public static class SidewalkGraphBuilder
    {
        public static SidewalkGraph Build(IReadOnlyList<RoadPolyline> roads, float sidewalkWidthMeters,
            float cornerLinkRadiusMeters)
        {
            if (roads == null || roads.Count == 0) return SidewalkGraph.Empty;

            var paths = new List<SidewalkPath>(roads.Count * 2);
            for (var i = 0; i < roads.Count; i++)
            {
                var points = roads[i]?.pointsXZ;
                if (points == null || points.Count < 2) continue;

                paths.Add(new SidewalkPath(roads[i].id, 1, points.ToArray()));
                paths.Add(new SidewalkPath(roads[i].id, -1, points.ToArray()));
            }

            return paths.Count == 0 ? SidewalkGraph.Empty : new SidewalkGraph(paths.ToArray(), cornerLinkRadiusMeters);
        }
    }

    public sealed class CrowdSimulationSettings
    {
        public int MaxCivilians = 40;
        public int PrefabCount = 1;
    }

    public sealed class CrowdSimulation
    {
        public CrowdSimulation(SidewalkGraph graph, CrowdSimulationSettings settings, int randomSeed,
            Func<Vector2, float> sampleGroundHeight)
        {
            Graph = graph;
            Settings = settings;
            RandomSeed = randomSeed;
            SampleGroundHeight = sampleGroundHeight;
        }

        public SidewalkGraph Graph { get; }
        public CrowdSimulationSettings Settings { get; }
        public int RandomSeed { get; }
        public Func<Vector2, float> SampleGroundHeight { get; }
    }

    public static class CrowdAdoption
    {
        public static CrowdSimulation CreateSimulation(SidewalkGraph graph, CrowdSimulationSettings settings,
            int randomSeed, Func<Vector2, float> sampleGroundHeight)
        {
            if (graph == null || graph.PathCount == 0) return null;
            if (settings == null || settings.PrefabCount <= 0) return null;
            return new CrowdSimulation(graph, settings, randomSeed, sampleGroundHeight);
        }

        public static bool ShouldRunFirstTick(int targetCount) => targetCount > 0;
    }
}
