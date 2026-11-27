using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Fits roadside compounds and their access to existing paved corridors.
    public static partial class WorldRegionalSitePlanner
    {
        private sealed class RoadsideProgram
        {
            public RegionalSiteKind Kind;
            public float Width;
            public float Depth;
            public float MaximumRise;
            public float TargetTownDistance;
            public float MinimumSpacing;
            public float AccessLength;
            public (string Kind, string Name, float X, float Z, float Width, float Depth)[] Parts;
        }

        private readonly struct RoadsidePlot
        {
            public readonly RoadPolyline Road;
            public readonly Vector2 Frontage;
            public readonly Vector2 Along;
            public readonly Vector2 Inward;
            public readonly float FrontSetback;

            public RoadsidePlot(RoadPolyline road, Vector2 frontage, Vector2 along, float accessLength)
            {
                Road = road;
                Frontage = frontage;
                Along = along;
                Inward = SideOf(along);
                FrontSetback = road.widthMeters * 0.5f + accessLength;
            }

            public Vector2 Project(float x, float z) => Frontage + Along * x + Inward * (FrontSetback + z);

            public Vector2[] Outline(float x, float z, float width, float depth) => new[]
            {
                Project(x - width * 0.5f, z), Project(x + width * 0.5f, z),
                Project(x + width * 0.5f, z + depth), Project(x - width * 0.5f, z + depth)
            };
        }

        private static void AddHighwayServices(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            AddRoadsideProgram(context, sites, new RoadsideProgram
            {
                Kind = RegionalSiteKind.TruckStop, Width = 80f, Depth = 54f, MaximumRise = 6f,
                TargetTownDistance = 550f, MinimumSpacing = 300f, AccessLength = 10f,
                Parts = new[]
                {
                    ("TruckParking", "Long-vehicle pull-through", -19f, 5f, 34f, 42f),
                    ("RepairGarage", "Roadside repair garage", 20f, 27f, 26f, 17f),
                    ("ServiceApron", "Workshop staging apron", 20f, 7f, 28f, 18f)
                }
            });
            AddRoadsideProgram(context, sites, new RoadsideProgram
            {
                Kind = RegionalSiteKind.RestArea, Width = 56f, Depth = 47f, MaximumRise = 6f,
                TargetTownDistance = 950f, MinimumSpacing = 280f, AccessLength = 10f,
                Parts = new[]
                {
                    ("CarParking", "Rest area parking", 0f, 3f, 44f, 13f),
                    ("Motel", "Roadside motel", -12f, 27f, 27f, 12f),
                    ("Amenities", "Picnic shelter and toilets", 16f, 26f, 13f, 10f)
                }
            });
        }

        private static void AddRoadsideProgram(in RegionalSiteContext context, List<RegionalSite> sites, RoadsideProgram program)
        {
            var options = new List<(RoadsidePlot Plot, float Score)>();
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ is not { Count: >= 2 } || road.roadClass != RoadClass.Highway ||
                    road.isDirtTrack || road.isOrganicRiverBridge)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    CollectProgramOptions(context, sites, program, road, i, options);
            }

            options.Sort(CompareProgramOptions);
            foreach (var option in options)
            {
                if (!RoadsideProgramClearsTraffic(context, option.Plot, program))
                    continue;
                sites.Add(BuildRoadsideProgram(context.Seed, option.Plot, program));
                return;
            }
        }

        private static void CollectProgramOptions(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadsideProgram program, RoadPolyline road, int segment, List<(RoadsidePlot Plot, float Score)> options)
        {
            var a = road.pointsXZ[segment - 1];
            var axis = road.pointsXZ[segment] - a;
            var length = axis.magnitude;
            var endGap = program.Width * 0.5f + 16f;
            if (length <= endGap * 2f)
                return;

            var forward = axis / length;
            var interior = length - endGap * 2f;
            var count = Mathf.Clamp(Mathf.CeilToInt(interior / 27f), 1, 96);
            for (var i = 0; i < count; i++)
            {
                var position = a + forward * (endGap + (i + 0.5f) * interior / count);
                ScoreRoadsideProgram(context, sites, program, new RoadsidePlot(road, position, forward, program.AccessLength), options);
                ScoreRoadsideProgram(context, sites, program, new RoadsidePlot(road, position, -forward, program.AccessLength), options);
            }
        }

        private static void ScoreRoadsideProgram(in RegionalSiteContext context, List<RegionalSite> sites, RoadsideProgram program,
            RoadsidePlot plot, List<(RoadsidePlot Plot, float Score)> options)
        {
            var center = plot.Project(0f, program.Depth * 0.5f);
            var townDistance = FuelSettlementDistance(context, center);
            var radius = Mathf.Sqrt(program.Width * program.Width + program.Depth * program.Depth) * 0.5f;
            if (townDistance < radius + 16f || townDistance > program.TargetTownDistance + 1600f ||
                !RoadsideProgramClearsSites(sites, center, program.MinimumSpacing) ||
                !IsDry(context, center, 4f) || !IsDry(context, plot.Frontage, 3f))
                return;
            if (!MeasureRoadsideGround(context, plot, program, out var rise) ||
                !CampSegmentIsWalkable(context, plot.Frontage, plot.Project(0f, 1f), 0.14f, 3f))
                return;

            var distancePenalty = Mathf.Abs(townDistance - program.TargetTownDistance) / 230f;
            var roadPenalty = plot.Road.isRegionalConnector ? 0f : 3f;
            options.Add((plot, rise + distancePenalty + roadPenalty));
        }

        private static bool RoadsideProgramClearsSites(List<RegionalSite> sites, Vector2 point, float spacing)
        {
            foreach (var site in sites)
            {
                if ((site.CenterXZ - point).sqrMagnitude < spacing * spacing)
                    return false;
                foreach (var vertex in site.Outline)
                    if ((vertex - point).sqrMagnitude < spacing * spacing)
                        return false;
            }
            return true;
        }

        private static bool MeasureRoadsideGround(in RegionalSiteContext context, RoadsidePlot plot, RoadsideProgram program,
            out float rise)
        {
            rise = 0f;
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            var stations = Mathf.CeilToInt(program.Depth / 8f);
            for (var z = 0; z <= stations; z++)
            {
                if (!MeasureRoadsideRow(context, plot, program, z * program.Depth / stations, ref low, ref high))
                    return false;
            }
            rise = high - low;
            return true;
        }

        private static bool MeasureRoadsideRow(in RegionalSiteContext context, RoadsidePlot plot, RoadsideProgram program,
            float depth, ref float low, ref float high)
        {
            var columns = Mathf.CeilToInt(program.Width / 8f);
            for (var x = 0; x <= columns; x++)
            {
                var sample = plot.Project(program.Width * (x / (float)columns - 0.5f), depth);
                if (!IsDry(context, sample, 6f))
                    return false;
                var height = HeightAt(context, sample);
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
                if (high - low > program.MaximumRise)
                    return false;
            }

            return true;
        }

        private static bool RoadsideProgramClearsTraffic(in RegionalSiteContext context, RoadsidePlot plot, RoadsideProgram program)
        {
            foreach (var road in context.Roads)
                if (!RoadsideProgramClearsRoad(plot, program, road))
                    return false;

            if (context.Railway == null)
                return true;
            foreach (var route in context.Railway.Links)
                if (!RoadsideProgramClearsRail(plot, program, route.Centerline))
                    return false;
            foreach (var station in context.Railway.Stations)
                if (RoadsideBoxOverlaps(plot, program, station.FrontageXZ, station.TrackXZ, 22f, false))
                    return false;
            return true;
        }

        private static bool RoadsideProgramClearsRoad(RoadsidePlot plot, RoadsideProgram program, RoadPolyline road)
        {
            if (road?.pointsXZ == null)
                return true;
            for (var i = 1; i < road.pointsXZ.Count; i++)
                if (RoadsideBoxOverlaps(plot, program, road.pointsXZ[i - 1], road.pointsXZ[i],
                        road.widthMeters * 0.5f + 2f, !ReferenceEquals(road, plot.Road)))
                    return false;
            return true;
        }

        private static bool RoadsideProgramClearsRail(RoadsidePlot plot, RoadsideProgram program, IReadOnlyList<Vector3> line)
        {
            for (var i = 1; i < line.Count; i++)
            {
                var a = new Vector2(line[i - 1].x, line[i - 1].z);
                var b = new Vector2(line[i].x, line[i].z);
                if (RoadsideBoxOverlaps(plot, program, a, b, 8f, true))
                    return false;
            }
            return true;
        }

        private static bool RoadsideBoxOverlaps(RoadsidePlot plot, RoadsideProgram program, Vector2 a,
            Vector2 b, float margin, bool includeAccess)
        {
            if (RoadsideClipSegment(plot, a, b, plot.Project(0f, program.Depth * 0.5f),
                    program.Width * 0.5f + margin, program.Depth * 0.5f + margin))
                return true;
            var access = plot.Project(0f, 1f);
            return includeAccess && RoadsideClipSegment(plot, a, b, (plot.Frontage + access) * 0.5f,
                3f + margin, Vector2.Distance(plot.Frontage, access) * 0.5f + margin);
        }

        private static bool RoadsideClipSegment(RoadsidePlot plot, Vector2 a, Vector2 b, Vector2 center,
            float halfWidth, float halfDepth)
        {
            a -= center;
            b -= center;
            var enter = 0f;
            var exit = 1f;
            return ClipFuelAxis(Vector2.Dot(a, plot.Along), Vector2.Dot(b, plot.Along), halfWidth, ref enter, ref exit) &&
                   ClipFuelAxis(Vector2.Dot(a, plot.Inward), Vector2.Dot(b, plot.Inward), halfDepth, ref enter, ref exit);
        }

        private static int CompareProgramOptions((RoadsidePlot Plot, float Score) a, (RoadsidePlot Plot, float Score) b)
        {
            var score = a.Score.CompareTo(b.Score);
            if (score != 0)
                return score;
            var road = a.Plot.Road.id.CompareTo(b.Plot.Road.id);
            return road != 0 ? road : CompareFuelPoint(a.Plot.Project(0f, 0f), b.Plot.Project(0f, 0f));
        }

        private static RegionalSite BuildRoadsideProgram(int seed, RoadsidePlot plot, RoadsideProgram program)
        {
            var parts = new List<RegionalSitePart>(program.Parts.Length);
            foreach (var part in program.Parts)
                parts.Add(new RegionalSitePart(part.Kind, part.Name, plot.Outline(part.X, part.Z, part.Width, part.Depth)));

            return new RegionalSite(CreateSiteId(seed, program.Kind, plot.Road.id), program.Kind,
                plot.Project(0f, program.Depth * 0.5f), plot.Outline(0f, 0f, program.Width, program.Depth),
                parts.AsReadOnly(), new[]
                {
                    new RegionalAccess("Driveway", plot.Road.id, new[] { plot.Frontage, plot.Project(0f, 1f) })
                });
        }
    }
}
