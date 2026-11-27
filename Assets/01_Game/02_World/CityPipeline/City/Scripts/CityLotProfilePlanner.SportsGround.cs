// CityLotProfilePlanner partial: open spaces a place cannot fit on its lots (sports ground, cemetery) go on the nearest gentle ground outside it.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        private const float EdgeSportsHalfLength = 40f;
        private const float EdgeSportsHalfWidth = 30f;
        private const float EdgeCemeteryHalfLength = 35f;
        private const float EdgeCemeteryHalfWidth = 30f;
        private const float EdgeSportsSearchMeters = 500f;
        private const float EdgeGreenHalfLength = 20f;
        private const float EdgeGreenHalfWidth = 15f;
        private const float EdgeGreenReachMeters = 150f;
        // A hill town's oval or showground may sit well out of town; a school field or cemetery may not.
        private const float EdgeSportsFarSearchMeters = 900f;

        public static CityGroundLot BuildEdgeSportsGround(CitySiteType siteType, IReadOnlyList<CityGroundLot> lots,
            Vector2 centre, LandformField ground, float seaLevel, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> others = null)
        {
            if (ground == null || lots == null || siteType < CitySiteType.SmallTown)
                return null;
            if (HasUse(lots, "sports ground") || HasGentleOpenLot(lots, ground, seaLevel, SportsSlopePercent))
                return null;
            // A hill town with no room for a full oval still has a small recreation reserve (about 60 x 42 m).
            return FindEdgeLot(ground, roads, centre, seaLevel, lots, others,
                new Vector2(EdgeSportsHalfLength, EdgeSportsHalfWidth),
                new Vector2(EdgeSportsHalfWidth, 0.7f * EdgeSportsHalfWidth), PlayingFieldSlopePercent,
                EdgeSportsFarSearchMeters, "sports ground", planeFit: true);
        }

        /// <summary>Edge open spaces for one place, in order: green, sports ground, cemetery, school fields. Each keeps clear of the ones before it.</summary>
        public static List<CityGroundLot> BuildEdgeOpenSpaces(CitySiteType siteType, IReadOnlyList<CityGroundLot> lots,
            Vector2 centre, LandformField ground, float seaLevel, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> others = null,
            IReadOnlyList<RoadPolyline> streets = null)
        {
            var result = new List<CityGroundLot>();
            if (lots == null)
                return result;
            var all = new List<CityGroundLot>(lots);
            var green = BuildEdgeGreen(siteType, all, centre, ground, seaLevel, roads, others, streets);
            if (green != null)
            {
                result.Add(green);
                all.Add(green);
            }

            var sports = BuildEdgeSportsGround(siteType, all, centre, ground, seaLevel, roads, others);
            if (sports != null)
            {
                result.Add(sports);
                all.Add(sports);
            }

            var cemetery = BuildEdgeCemetery(all, centre, ground, seaLevel, roads, others);
            if (cemetery != null)
            {
                result.Add(cemetery);
                all.Add(cemetery);
            }

            AddEdgeSchoolFields(all, result, ground, seaLevel, roads, others);
            return result;
        }

        // A hamlet whose lots are all services still has a green at its heart: put it on the nearest open ground.
        private static CityGroundLot BuildEdgeGreen(CitySiteType siteType, IReadOnlyList<CityGroundLot> lots,
            Vector2 centre, LandformField ground, float seaLevel, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> others = null,
            IReadOnlyList<RoadPolyline> streets = null)
        {
            // PlaceGreen takes any open lot, so a place with none has no open lot it saw; a row's spare house is not one (R71).
            if (ground == null || siteType > CitySiteType.SmallTown || HasUse(lots, "green"))
                return null;
            var heart = FrameCentre(lots, false, out var count);
            if (count == 0)
                heart = centre;
            var half = new Vector2(EdgeGreenHalfLength, EdgeGreenHalfWidth);
            var blocked = FrontageBlockedMask(ground, roads, lots, others);
            // P12: a green fronting a regional road is within the takeover's reach, so the road is cut off its front
            // (s2 SmallTown_1 on arterials 10016/10017): front the town's own streets; every road still blocks.
            return FindFrontageSite(ground, streets ?? roads, heart, seaLevel, blocked, half,
                    PlayingFieldSlopePercent, EdgeGreenReachMeters, out var site, crossRoads: roads)
                ? MakeEdgeLot(site, half, "green")
                : GreenBesideRow(lots, ground, seaLevel, blocked, roads, others, half);
        }

        // A services-only hamlet whose row fronts no road has its green at a row end, on the row's front line (R69: 15 villages).
        private static CityGroundLot GreenBesideRow(IReadOnlyList<CityGroundLot> lots, LandformField ground, float seaLevel,
            bool[] blocked, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> others, Vector2 half)
        {
            for (var i = 0; i < lots.Count; i++)
            {
                var o = lots[i]?.Outline;
                if (o == null || o.Length != 4 || !CentreOf(lots[i], out var c))
                    continue;
                var axis = (new Vector2(o[1][0], o[1][1]) - new Vector2(o[0][0], o[0][1])).normalized;
                var across = new Vector2(-axis.y, axis.x);
                foreach (var side in new[] { 1f, -1f })
                {
                    var site = new FrontageSite(c + axis * (side * (16f + half.x)) + across * (half.y - 12f), axis, across);
                    if (FrontageFits(ground, site, seaLevel, blocked, half, PlayingFieldSlopePercent) &&
                        !CrossesRoad(site, half, roads) &&
                        !OverlapsPlaced(OutlineBounds(Corners(site.Centre, axis, across, half.x, half.y)), others))
                        return MakeEdgeLot(site, half, "green");
                }
            }

            return null;
        }

        // A hill-town school with no gentle lot within reach gets its field on the nearest gentle ground and moves beside it.
        private static void AddEdgeSchoolFields(List<CityGroundLot> all, List<CityGroundLot> result,
            LandformField ground, float seaLevel, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> others = null)
        {
            if (ground == null)
                return;
            // A school oval (about 60 x 42 m) is smaller than a town sports ground, so it fits nearer the houses.
            var half = new Vector2(EdgeSportsHalfWidth, 0.7f * EdgeSportsHalfWidth);
            for (var s = 0; s < all.Count; s++)
            {
                // A row lot may hold "store, school" (R55 s2 SmallTown_5).
                if (!(all[s]?.Use ?? "").Contains("school") || !CentreOf(all[s], out var school))
                    continue;
                if (NearestPlayingField(all, school, ground, seaLevel) >= 0 || HasFieldNear(result, school))
                    continue;
                // A hill school with no room for a full oval still gets a junior field (about 40 x 30 m).
                var field = FindEdgeLot(ground, roads, school, seaLevel, all, others, half, new Vector2(20f, 15f),
                    PlayingFieldSlopePercent, EdgeSportsSearchMeters, "playing field");
                if (field == null || !CentreOf(field, out var fieldCentre))
                    continue;
                result.Add(field);
                all.Add(field);
                var beside = PlainMainRoadLot(all, fieldCentre, -1f, false);
                if (beside >= 0)
                    SwapProfile(all[s], all[beside]);
            }
        }

        private static bool HasFieldNear(IReadOnlyList<CityGroundLot> lots, Vector2 school,
            float within = PlayingFieldReachMeters)
        {
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (!HasUse(lot, "playing field") || !CentreOf(lot, out var point))
                    continue;
                if (Vector2.Distance(point, school) <= within)
                    return true;
            }

            return false;
        }

        public static CityGroundLot BuildEdgeCemetery(IReadOnlyList<CityGroundLot> lots, Vector2 centre,
            LandformField ground, float seaLevel, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> others = null)
        {
            if (ground == null || lots == null || HasUse(lots, "cemetery"))
                return null;
            // PlanOpenSpaces ran first; a gentle lot it would not take (too near the centre) is no reason to have none
            // (R60: 3 towns).
            SettlementFrame(lots, out var frame, out var radius);
            if (PickOpenLot(lots, ground, seaLevel, frame, radius, OpenKind.Cemetery) >= 0)
                return null;
            // A hill village's churchyard-sized cemetery (about 50 x 40 m) when a full one does not fit.
            return FindEdgeLot(ground, roads, centre, seaLevel, lots, others,
                       new Vector2(EdgeCemeteryHalfLength, EdgeCemeteryHalfWidth), new Vector2(25f, 20f),
                       CemeterySlopePercent, EdgeSportsSearchMeters, "cemetery") ??
                   Churchyard(lots, ground, seaLevel, roads, others);
        }

        // Every village has a church; with no room for a cemetery further out, its churchyard (about 30 x 24 m) is it
        // (R60: 19 of 49 villages had none).
        private static CityGroundLot Churchyard(IReadOnlyList<CityGroundLot> lots, LandformField ground, float seaLevel,
            IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> others)
        {
            for (var i = 0; i < lots.Count; i++)
                if ((lots[i]?.Use ?? "").Contains("church") && CentreOf(lots[i], out var church))
                    return FindEdgeLot(ground, roads, church, seaLevel, lots, others, new Vector2(15f, 12f),
                        new Vector2(15f, 12f), CemeterySlopePercent, EdgeGreenReachMeters, "cemetery",
                        ChurchyardSeaClearanceMeters);
            return null;
        }

        private static bool HasUse(IReadOnlyList<CityGroundLot> lots, string use)
        {
            for (var i = 0; i < lots.Count; i++)
                if (lots[i] != null && lots[i].Use == use)
                    return true;
            return false;
        }

        private static bool HasGentleOpenLot(IReadOnlyList<CityGroundLot> lots, LandformField ground, float seaLevel,
            float slopeLimit)
        {
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (IsOpenCandidate(lot) && Slope(lot, ground, seaLevel) < slopeLimit)
                    return true;
            }

            return false;
        }

        private static CityGroundLot FindEdgeLot(LandformField ground, IReadOnlyList<RoadPolyline> roads, Vector2 target,
            float seaLevel, IReadOnlyList<CityGroundLot> lots, IReadOnlyList<CityGroundLot> others, Vector2 half,
            Vector2 small, float slopeLimit, float reach, string use, float seaClearance = EdgeSeaClearanceMeters,
            bool planeFit = false)
        {
            var blocked = FrontageBlockedMask(ground, roads, lots, others);
            foreach (var size in new[] { half, small })
                if (FindFrontageSite(ground, roads, target, seaLevel, blocked, size, slopeLimit, reach, out var site,
                        null, lots, others, seaClearance, planeFit))
                {
                    var lot = MakeEdgeLot(site, size, use);
                    if (planeFit)
                        lot.Pad = FitPlane(ground, site, seaLevel, blocked, size).CentreHeight;
                    return lot;
                }
            return null;
        }

        // An outlying oval or cemetery keeps off the coast: no town street serves that shore (R54 s3 Village_9 cemetery).
        private const float EdgeSeaClearanceMeters = 110f;
        // A churchyard stands beside its church, whose streets already serve that shore (R61: 9 of 18 misses were coastal).
        private const float ChurchyardSeaClearanceMeters = 40f;

        // shortcut: sea only (height under sea level); lakes are not seen here, pass the hydrology mask if a lake town shows it.
        private static bool NearSea(LandformField ground, float[] bounds, float seaLevel, float clearance)
        {
            if (clearance <= 0f)
                return false;
            var x0 = Mathf.Clamp(GridX(ground, bounds[0] - clearance), 0, ground.Width - 1);
            var x1 = Mathf.Clamp(GridX(ground, bounds[2] + clearance), 0, ground.Width - 1);
            var z0 = Mathf.Clamp(GridZ(ground, bounds[1] - clearance), 0, ground.Height - 1);
            var z1 = Mathf.Clamp(GridZ(ground, bounds[3] + clearance), 0, ground.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
                if (ground.WorldHeights[z * ground.Width + x] < seaLevel)
                    return true;
            return false;
        }

        private static CityGroundLot MakeEdgeLot(FrontageSite site, Vector2 half, string use)
        {
            var outline = Corners(site.Centre, site.Axis, site.Across, half.x, half.y);
            return new CityGroundLot
            {
                Bounds = OutlineBounds(outline),
                Outline = outline,
                Street = new[] { outline[0], outline[1] },
                Use = use,
                DistrictType = CityDistrictType.Park,
                Pad = VacantPad,
                Floors = 0,
                HeightMeters = 0f
            };
        }
    }
}
