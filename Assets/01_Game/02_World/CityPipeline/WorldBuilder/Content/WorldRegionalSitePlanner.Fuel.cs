using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Finds a roadside plot for the existing full fuel-station layout.
    public static partial class WorldRegionalSitePlanner
    {
        private const float FuelFrontage = GasStationSiteLayout.MinWidth;
        private const float FuelDepth = GasStationSiteLayout.MinDepth;
        private const float FuelSetback = 9f;
        private const float FuelJunctionBuffer = 12f;
        private const float FuelSampleStep = 23f;
        private const float FuelFootprintMaxRise = 6f;
        private const float FuelDriveMaxGrade = 0.12f;

        private readonly struct FuelPlot
        {
            public readonly RoadPolyline Road;
            public readonly Vector2 Frontage;
            public readonly Vector2 Along;
            public readonly Vector2 Outward;

            public FuelPlot(RoadPolyline road, Vector2 frontage, Vector2 along, Vector2 outward)
            {
                Road = road;
                Frontage = frontage;
                Along = along;
                Outward = outward;
            }

            public Vector2 Position(float x, float z) =>
                Frontage + Along * (x - FuelFrontage * 0.5f) +
                Outward * (z + Road.widthMeters * 0.5f + FuelSetback);
        }

        private static RegionalSite FindFuelStop(in RegionalSiteContext context)
        {
            return FindFuelStop(context, regionalOnly: true) ?? FindFuelStop(context, regionalOnly: false);
        }

        private static RegionalSite FindFuelStop(in RegionalSiteContext context, bool regionalOnly)
        {
            var ranked = new List<(FuelPlot Plot, float Score)>();
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ == null || road.roadClass != RoadClass.Highway ||
                    road.isRegionalConnector != regionalOnly || road.isDirtTrack || road.isOrganicRiverBridge)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    RankFuelFrontages(context, road, road.pointsXZ[i - 1], road.pointsXZ[i], ranked);
            }

            ranked.Sort(CompareFuelPlots);
            foreach (var candidate in ranked)
                if (FuelPlotClearsInfrastructure(context, candidate.Plot))
                    return BuildFuelStop(context.Seed, candidate.Plot);
            return null;
        }

        private static void RankFuelFrontages(in RegionalSiteContext context, RoadPolyline road, Vector2 a, Vector2 b,
            List<(FuelPlot Plot, float Score)> ranked)
        {
            var length = Vector2.Distance(a, b);
            var endBuffer = FuelFrontage * 0.5f + FuelJunctionBuffer;
            if (length < endBuffer * 2f)
                return;

            var along = (b - a) / length;
            var side = new Vector2(-along.y, along.x);
            var usable = length - endBuffer * 2f;
            var count = Mathf.Clamp(Mathf.CeilToInt(usable / FuelSampleStep), 1, 96);
            for (var i = 0; i < count; i++)
            {
                var point = a + along * (endBuffer + (i + 0.5f) / count * usable);
                RankFuelPlot(context, new FuelPlot(road, point, along, side), ranked);
                RankFuelPlot(context, new FuelPlot(road, point, -along, -side), ranked);
            }
        }

        private static void RankFuelPlot(in RegionalSiteContext context, FuelPlot plot,
            List<(FuelPlot Plot, float Score)> ranked)
        {
            var center = plot.Position(FuelFrontage * 0.5f, FuelDepth * 0.5f);
            var proximity = FuelSettlementDistance(context, center);
            if (proximity < 55f || proximity > 1200f || !IsDry(context, center) ||
                !IsDry(context, plot.Frontage, 2f))
                return;

            if (!TryMeasureFuelPlot(context, plot, out var elevationSpread) ||
                !FuelDriveIsDryAndGraded(context, plot, 8f) ||
                !FuelDriveIsDryAndGraded(context, plot, 57f))
                return;

            ranked.Add((plot, elevationSpread + Mathf.Abs(proximity - 210f) / 150f));
        }

        private static float FuelSettlementDistance(in RegionalSiteContext context, Vector2 center)
        {
            var nearest = float.PositiveInfinity;
            foreach (var city in context.Sites.CitySites)
            {
                if (city == null)
                    continue;
                var offset = center - city.CenterXZ;
                var dx = Mathf.Abs(offset.x) - city.HalfWidthMeters;
                var dz = Mathf.Abs(offset.y) - city.HalfDepthMeters;
                var edgeDistance = Mathf.Max(dx, dz);
                nearest = Mathf.Min(nearest, edgeDistance);
            }
            return nearest;
        }

        private static bool TryMeasureFuelPlot(in RegionalSiteContext context, FuelPlot plot, out float rise)
        {
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            rise = 0f;
            for (var z = 0; z <= 8; z++)
            for (var x = 0; x <= 10; x++)
            {
                var point = plot.Position(FuelFrontage * x / 10f, FuelDepth * z / 8f);
                if (!IsDry(context, point, 5.3f))
                    return false;
                var height = HeightAt(context, point);
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
                if (high - low > FuelFootprintMaxRise)
                    return false;
            }

            rise = high - low;
            return true;
        }

        private static bool FuelDriveIsDryAndGraded(in RegionalSiteContext context, FuelPlot plot, float x)
        {
            var start = plot.Frontage + plot.Along * (x - FuelFrontage * 0.5f);
            var end = plot.Position(x, 2f);
            var run = Vector2.Distance(start, end) * 0.25f;
            var previous = HeightAt(context, start);
            for (var i = 0; i <= 4; i++)
            {
                var point = Vector2.Lerp(start, end, i * 0.25f);
                if (!IsDry(context, point, 4f))
                    return false;
                var height = HeightAt(context, point);
                if (Mathf.Abs(height - previous) > run * FuelDriveMaxGrade)
                    return false;
                previous = height;
            }
            return true;
        }

        private static int CompareFuelPlots((FuelPlot Plot, float Score) a, (FuelPlot Plot, float Score) b)
        {
            var comparison = a.Score.CompareTo(b.Score);
            if (comparison != 0)
                return comparison;
            comparison = a.Plot.Road.id.CompareTo(b.Plot.Road.id);
            if (comparison != 0)
                return comparison;
            return CompareFuelPoint(a.Plot.Position(0f, 0f), b.Plot.Position(0f, 0f));
        }

        private static int CompareFuelPoint(Vector2 a, Vector2 b)
        {
            var comparison = a.x.CompareTo(b.x);
            return comparison != 0 ? comparison : a.y.CompareTo(b.y);
        }

        private static bool FuelPlotClearsInfrastructure(in RegionalSiteContext context, FuelPlot plot)
        {
            foreach (var road in context.Roads)
                if (!FuelPlotClearsRoad(plot, road))
                    return false;
            if (context.Railway == null)
                return true;
            foreach (var link in context.Railway.Links)
                if (!FuelPlotClearsRailLink(plot, link.Centerline))
                    return false;
            foreach (var station in context.Railway.Stations)
                if (FuelPlotOverlapsSegment(plot, station.CenterXZ, station.FrontageXZ, 18f))
                    return false;
            return true;
        }

        private static bool FuelPlotClearsRoad(FuelPlot plot, RoadPolyline road)
        {
            if (road?.pointsXZ == null)
                return true;
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                if (FuelPlotOverlapsSegment(plot, road.pointsXZ[i - 1], road.pointsXZ[i], road.widthMeters * 0.5f))
                    return false;
                if (ReferenceEquals(road, plot.Road))
                    continue;
                if (FuelDriveMeetsSegment(plot, road.pointsXZ[i - 1], road.pointsXZ[i], road.widthMeters * 0.5f))
                    return false;
            }
            return true;
        }

        private static bool FuelPlotClearsRailLink(FuelPlot plot, IReadOnlyList<Vector3> points)
        {
            for (var i = 1; i < points.Count; i++)
            {
                var a = new Vector2(points[i - 1].x, points[i - 1].z);
                var b = new Vector2(points[i].x, points[i].z);
                if (FuelPlotOverlapsSegment(plot, a, b, 6f) || FuelDriveMeetsSegment(plot, a, b, 6f))
                    return false;
            }
            return true;
        }

        private static bool FuelDriveMeetsSegment(FuelPlot plot, Vector2 a, Vector2 b, float clearance)
            => FuelDriveMeetsSegment(plot, a, b, clearance, 8f) ||
               FuelDriveMeetsSegment(plot, a, b, clearance, 57f);

        private static bool FuelDriveMeetsSegment(FuelPlot plot, Vector2 a, Vector2 b, float clearance, float x)
        {
            var edge = plot.Position(x, 2f);
            var road = plot.Frontage + plot.Along * (x - FuelFrontage * 0.5f);
            return FuelBoxOverlapsSegment(a, b, (road + edge) * 0.5f, plot,
                4f + clearance, Vector2.Distance(road, edge) * 0.5f + clearance);
        }

        private static bool FuelPlotOverlapsSegment(FuelPlot plot, Vector2 a, Vector2 b, float clearance) =>
            FuelBoxOverlapsSegment(a, b, plot.Position(FuelFrontage * 0.5f, FuelDepth * 0.5f), plot,
                FuelFrontage * 0.5f + clearance, FuelDepth * 0.5f + clearance);

        private static bool FuelBoxOverlapsSegment(Vector2 a, Vector2 b, Vector2 center, FuelPlot plot,
            float halfWidth, float halfDepth)
        {
            a -= center;
            b -= center;
            var enter = 0f;
            var exit = 1f;
            return ClipFuelAxis(Vector2.Dot(a, plot.Along), Vector2.Dot(b, plot.Along), halfWidth, ref enter, ref exit) &&
                   ClipFuelAxis(Vector2.Dot(a, plot.Outward), Vector2.Dot(b, plot.Outward), halfDepth, ref enter, ref exit);
        }

        private static bool ClipFuelAxis(float start, float end, float halfExtent, ref float enter, ref float exit)
        {
            var delta = end - start;
            if (Mathf.Abs(delta) < 0.0001f)
                return Mathf.Abs(start) <= halfExtent;

            var first = (-halfExtent - start) / delta;
            var second = (halfExtent - start) / delta;
            enter = Mathf.Max(enter, Mathf.Min(first, second));
            exit = Mathf.Min(exit, Mathf.Max(first, second));
            return enter <= exit;
        }

        private static RegionalSite BuildFuelStop(int seed, FuelPlot plot)
        {
            var parts = new List<RegionalSitePart>();
            var access = new List<RegionalAccess>(2);
            foreach (var part in GasStationSiteLayout.Build(FuelFrontage, FuelDepth))
            {
                parts.Add(new RegionalSitePart(part.Kind.ToString(), part.Name, BuildFuelOutline(plot, part.Rect)));
                if (part.Kind == GasSitePartKind.CurbCut)
                    access.Add(BuildFuelDrive(plot, part));
            }

            const RegionalSiteKind kind = RegionalSiteKind.FuelStop;
            return new RegionalSite(CreateSiteId(seed, kind, plot.Road.id), kind,
                plot.Position(FuelFrontage * 0.5f, FuelDepth * 0.5f),
                BuildFuelOutline(plot, new Rect(0f, 0f, FuelFrontage, FuelDepth)), parts, access);
        }

        private static RegionalAccess BuildFuelDrive(FuelPlot plot, GasSitePart curbCut)
        {
            var x = curbCut.Rect.center.x;
            var road = plot.Frontage + plot.Along * (x - FuelFrontage * 0.5f);
            return new RegionalAccess(curbCut.Name, plot.Road.id, new[] { road, plot.Position(x, 2f) });
        }

        private static Vector2[] BuildFuelOutline(FuelPlot plot, Rect rect) => new[]
        {
            plot.Position(rect.xMin, rect.yMin),
            plot.Position(rect.xMax, rect.yMin),
            plot.Position(rect.xMax, rect.yMax),
            plot.Position(rect.xMin, rect.yMax)
        };
    }
}
