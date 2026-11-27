using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Promotes only the verified route that restores the backbone when a direct major link is blocked.
    public sealed partial class InterCityHighwayPlanner
    {
        private static void RestoreMajorBackbone(InterCityHighwayPlanResult result, SettlementRouting routing,
            HashSet<Vector2> terminals, HashSet<int> highwayEntries, HashSet<int> primaryEntries,
            bool assignSiteEntries, ref int roadId)
        {
            for (var index = 0; index < result.Edges.Count; index++)
            {
                var failed = result.Edges[index];
                if (failed.PathfindingSucceeded || !failed.IsMstEdge || failed.IsRegionalConnector)
                    continue;
                var links = GetMajorBackboneDetour(result, routing, failed, terminals, ref roadId);
                if (links == null)
                    continue;
                PromoteBackboneDetour(result, routing, links, highwayEntries, primaryEntries, assignSiteEntries);
                result.Edges.RemoveAt(index--);
                result.FailedEdgeCount--;
                result.FailedMstEdgeCount--;
                result.RoutedMstEdgeCount++;
            }
        }

        private static List<InterCityHighwayEdgeDiagnostic> GetMajorBackboneDetour(
            InterCityHighwayPlanResult result, SettlementRouting routing, InterCityHighwayEdgeDiagnostic failed,
            HashSet<Vector2> terminals, ref int roadId)
        {
            var connected = FindRoutedSettlementPaths(result.Edges, routing.Cities.Count, failed.SiteIndexB);
            var detour = ReconstructBackbonePath(connected, failed.SiteIndexA);
            if (detour != null)
                return detour;

            var choices = new List<int>();
            for (var i = 0; i < connected.Length; i++)
                if (connected[i].Edge != null)
                    choices.Add(i);
            var source = routing.Cities[failed.SiteIndexA].CenterXZ;
            choices.Sort((a, b) => ScoreBackboneJoin(routing, connected, source, a)
                .CompareTo(ScoreBackboneJoin(routing, connected, source, b)));
            for (var i = 0; i < Mathf.Min(choices.Count, 4); i++)
            {
                var target = choices[i];
                var route = TryMajorRouteWithWorldBounds(routing, failed.SiteIndexA, target);
                if (route.Points is not { Count: >= 2 })
                    continue;

                var edge = new InterCityHighwayEdgeDiagnostic
                {
                    SiteIndexA = failed.SiteIndexA, SiteIndexB = target, PathfindingSucceeded = true
                };
                PublishSettlementRoute(result, routing, (route.Start, route.End, route.Points),
                    edge, terminals, ref roadId);
                detour = ReconstructBackbonePath(connected, target);
                detour.Add(edge);
                return detour;
            }
            return null;
        }

        private static float ScoreBackboneJoin(SettlementRouting input,
            (float Distance, InterCityHighwayEdgeDiagnostic Edge)[] paths, Vector2 source, int target) =>
            Vector2.Distance(source, input.Cities[target].CenterXZ) + paths[target].Distance;

        private static (float Distance, InterCityHighwayEdgeDiagnostic Edge)[] FindRoutedSettlementPaths(
            List<InterCityHighwayEdgeDiagnostic> edges, int cityCount, int origin)
        {
            var paths = new (float Distance, InterCityHighwayEdgeDiagnostic Edge)[cityCount];
            for (var index = 0; index < paths.Length; index++)
                paths[index].Distance = float.PositiveInfinity;
            paths[origin].Distance = 0f;
            for (var pass = 1; pass < cityCount; pass++)
            {
                var updated = false;
                foreach (var edge in edges)
                    updated |= RelaxRoutedBackboneEdge(paths, edge);
                if (!updated)
                    break;
            }
            return paths;
        }

        private static bool RelaxRoutedBackboneEdge((float Distance, InterCityHighwayEdgeDiagnostic Edge)[] paths,
            InterCityHighwayEdgeDiagnostic edge)
        {
            if (!edge.PathfindingSucceeded)
                return false;
            var from = edge.SiteIndexA;
            var to = edge.SiteIndexB;
            if (paths[from].Distance > paths[to].Distance)
                (from, to) = (to, from);
            var distance = paths[from].Distance + edge.EdgeLengthMeters;
            if (distance >= paths[to].Distance)
                return false;
            paths[to] = (distance, edge);
            return true;
        }

        private static List<InterCityHighwayEdgeDiagnostic> ReconstructBackbonePath(
            (float Distance, InterCityHighwayEdgeDiagnostic Edge)[] paths, int site)
        {
            if (float.IsPositiveInfinity(paths[site].Distance))
                return null;
            var result = new List<InterCityHighwayEdgeDiagnostic>();
            while (paths[site].Edge is { } edge)
            {
                result.Add(edge);
                site = edge.SiteIndexA == site ? edge.SiteIndexB : edge.SiteIndexA;
            }
            return result;
        }

        private static void PromoteBackboneDetour(InterCityHighwayPlanResult result, SettlementRouting routing,
            List<InterCityHighwayEdgeDiagnostic> edges, HashSet<int> highwayEntries,
            HashSet<int> primaryEntries, bool assignSiteEntries)
        {
            foreach (var edge in edges)
            {
                edge.IsRegionalConnector = false;
                foreach (var road in result.Network.Roads)
                {
                    if (road.id < edge.FirstRoadId || road.id >= edge.EndRoadId)
                        continue;
                    road.isRegionalConnector = false;
                    road.widthMeters = routing.Settings.highwayWidth;
                }
                if (assignSiteEntries)
                    AssignSettlementEntries(routing, edge, highwayEntries, primaryEntries);
            }
        }
    }
}
