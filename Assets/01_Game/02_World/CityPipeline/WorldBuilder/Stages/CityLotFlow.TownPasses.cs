using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: the town street passes that run after PlanTown, shared by the lab pipeline and the game,
    // in the order the lab measures them. The ground carve between Pre and Post stays with the caller.
    public static partial class CityLotFlow
    {
        static bool MajorTown(TownInput input) => input.SiteType == CitySiteType.City || input.SiteType == CitySiteType.Metropolis;

        /// <summary>Before the ground carve: side streets, major-town frame cleanup, steep lotless tails. Returns tails trimmed.</summary>
        public static int PreGroundPasses(List<CityNamedArea> blocks, List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned,
            List<CityGroundLot> groundLots, List<RoadPolyline> roads, TownInput input, Action<string> trace = null)
        {
            var major = MajorTown(input);
            // R185a: side streets exist before grading, so footprints keep off them and the ground stamps them.
            AddBlockSideStreets(blocks, roads, input.Field, input.Water, input.SeaLevel, major);
            // R5 (P15): a major town drops its frame and isolated blocks before the carve, with the streets that
            // served only them, so the ground never stamps a street web with no lots (review Q3).
            if (major)
            {
                ConnectDanglingStreetEnds(blocks, roads, input.Field, input.Water, input.SeaLevel);
                trace?.Invoke("dangle");
                DropUnborderedBlocks(blocks, planned, roads, input.Water?.SourcePlan);
                trace?.Invoke("unbordered");
                DropIsolatedBlocks(blocks, planned);
                trace?.Invoke("isolated");
                TrimRoadsToBlocks(blocks, roads);
                var keptLots = new HashSet<CityGroundLot>(planned.SelectMany(entry => entry.Lots));
                groundLots.RemoveAll(lot => !keptLots.Contains(lot));
            }

            trace?.Invoke("pre");
            // P15 R13: a steep dead end past the last lot is cut back before its grade is stamped into the rock.
            return CityGroundModel.TrimSteepLotlessTails(roads, groundLots, input.Natural, input.Water?.SourcePlan);
        }

        /// <summary>After the ground carve: network cleanup, second side-street round, major-town trims. Returns the road list (the water trim replaces it).</summary>
        public static List<RoadPolyline> PostGroundPasses(List<CityNamedArea> blocks, List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned,
            List<RoadPolyline> roads, TownInput input, Action<string> trace = null)
        {
            var major = MajorTown(input);
            DropDisconnectedComponents(blocks, roads);
            trace?.Invoke("carve");
            AddBlockSideStreets(blocks, roads, input.Field, input.Water, input.SeaLevel, major);
            if (major)
            {
                ConnectDanglingStreetEnds(blocks, roads, input.Field, input.Water, input.SeaLevel);
                roads = CityGroundModel.TrimWaterRoads(roads, input.Water); // P9: joins added after the first trim stop at the water too
                DropUnborderedBlocks(blocks, planned, roads, input.Water?.SourcePlan);
                trace?.Invoke("unbordered2");
                DropIsolatedBlocks(blocks, planned);
                trace?.Invoke("isolated2");
                TrimRoadsToBlocks(blocks, roads);
                TrimLotlessStreets(planned.SelectMany(entry => entry.Lots).ToList(), roads); // P12 R102: city streets that front no lot
            }

            trace?.Invoke("post");
            return roads;
        }

        /// <summary>Towns and small towns are the layout the review gates: node every street meeting there.</summary>
        public static void TownLayoutPasses(List<CityNamedArea> blocks, List<RoadPolyline> roads, TownInput input, float streetGradeLimit)
        {
            if (!input.TownLayout)
                return;
            StraightenDetourLinks(blocks, roads, input.Field, input.Water, input.SeaLevel, streetGradeLimit);
            SplitStreetCrossings(roads, 0);
        }

        // P9 R71: a lot needs a street of its own town within this reach, or it has no access.
        const float StreetAccessMeters = 60f;
        // P9 R71d: a deep lot's centre lies far behind its street; a corner this close is frontage.
        const float FrontageMeters = 15f;

        /// <summary>Drops planned lots with no street of the town within reach, from both lists; returns how many.</summary>
        public static int DropStreetlessLots(List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned,
            List<CityGroundLot> groundLots, IReadOnlyList<RoadPolyline> roads)
        {
            var dropped = new HashSet<CityGroundLot>(planned.SelectMany(e => e.Lots).Where(lot => !HasStreetAccess(lot, roads)));
            if (dropped.Count == 0)
                return 0;
            for (var i = 0; i < planned.Count; i++)
                planned[i] = (planned[i].Block, planned[i].Lots.Where(lot => !dropped.Contains(lot)).ToList());
            groundLots.RemoveAll(dropped.Contains);
            return dropped.Count;
        }

        /// <summary>True when the lot's centre lies within reach of any road, or a corner fronts one (a lot with no bounds passes).</summary>
        public static bool HasStreetAccess(CityGroundLot lot, IReadOnlyList<RoadPolyline> roads)
        {
            if (lot?.Bounds == null || lot.Bounds.Length != 4 || roads == null)
                return true;
            var centre = new UnityEngine.Vector2((lot.Bounds[0] + lot.Bounds[2]) * 0.5f, (lot.Bounds[1] + lot.Bounds[3]) * 0.5f);
            foreach (var road in roads)
            {
                var points = road?.pointsXZ;
                for (var i = 1; points != null && i < points.Count; i++)
                    if (PointSegmentDistance(centre, points[i - 1], points[i]) <= StreetAccessMeters ||
                        CornerWithin(lot.Bounds, points[i - 1], points[i]))
                        return true;
            }
            return false;
        }

        // Bounds corners: many lots carry no outline. A corner of the box can lie off the lot, which only errs toward access.
        static bool CornerWithin(float[] bounds, UnityEngine.Vector2 a, UnityEngine.Vector2 b)
        {
            for (var c = 0; c < 4; c++)
                if (PointSegmentDistance(new UnityEngine.Vector2(bounds[c % 2 * 2], bounds[1 + c / 2 * 2]), a, b) <= FrontageMeters)
                    return true;
            return false;
        }
    }
}
