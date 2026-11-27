using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Fits campground facilities to the end of a dry regional dirt spur.
    public static partial class WorldRegionalSitePlanner
    {
        private static readonly float[] ParkingOffsets = { 6f, 9f, 12f, 15f, 18f, 22f, 26f };
        private static readonly float[] TentDistances = { 13f, 18f, 23f, 28f, 34f, 42f };

        private readonly struct CampPad
        {
            public readonly Vector2 Center;
            public readonly Vector2 Forward;
            public readonly float Width;
            public readonly float Length;
            public readonly float Rise;

            public CampPad(Vector2 center, Vector2 forward, float width, float length, float rise)
            {
                Center = center;
                Forward = forward;
                Width = width;
                Length = length;
                Rise = rise;
            }

            public Vector2[] Outline => GroundOutline(Center, Forward, Width, Length);
        }

        private static void AddCampgrounds(in RegionalSiteContext context, List<RegionalSite> sites, RegionalSite fuelStop)
        {
            var field = context.Field;
            var target = WorldRoadPlanner.ResolveCampTrackTarget(
                (field.Width - 1) * field.CellSize, (field.Height - 1) * field.CellSize);
            var camps = new List<RegionalSite>(target);
            var (primary, overlook) = FindCampAndOverlook(in context, fuelStop, camps, target);
            if (primary == null)
                return;

            sites.Add(primary);
            if (overlook != null)
                sites.Add(overlook);
            if (target == 1)
                return;

            foreach (var camp in camps)
                if (camp != primary)
                    sites.Add(camp);
        }

        private static (RegionalSite Camp, RegionalSite Overlook) FindCampAndOverlook(
            in RegionalSiteContext context, RegionalSite fuelStop, List<RegionalSite> camps, int target)
        {
            RegionalSite primary = null;
            RegionalSite fallback = null;
            RegionalSite overlook = null;
            foreach (var road in context.Roads)
            {
                var camp = FindRoadCamp(in context, road, fuelStop, camps, target, ref overlook);
                if (camp == null)
                    continue;

                fallback ??= camp;
                if (overlook != null)
                    primary ??= camp;
                if (target == 1 && overlook != null)
                    break;
                if (target == 1)
                    continue;
                camps.Add(camp);
                if (camps.Count >= target)
                    break;
            }

            return (primary ?? fallback, overlook);
        }

        private static RegionalSite FindRoadCamp(in RegionalSiteContext context, RoadPolyline road, RegionalSite fuelStop,
            List<RegionalSite> camps, int target, ref RegionalSite overlook)
        {
            if (road?.isDirtTrack != true || road.pointsXZ is not { Count: >= 2 })
                return null;
            var terminal = road.pointsXZ[^1];
            var forward = (terminal - road.pointsXZ[^2]).normalized;
            var obstacles = CollectCampObstacles(in context, terminal);
            var camp = FindCamp(in context, road, terminal, forward, obstacles, fuelStop);
            if (camp == null || (target > 1 && !ClearsRegionalSites(camp.CenterXZ, camps, 80f)))
                return null;

            overlook ??= FindCampOverlook(in context, camp, road.id, obstacles);
            return camp;
        }

        private static RegionalSite FindCamp(in RegionalSiteContext context, RoadPolyline road,
            Vector2 terminal, Vector2 forward, List<CampBarrier> obstacles, RegionalSite fuelStop)
        {
            if (forward.sqrMagnitude < 0.5f || !IsDry(in context, terminal, 3f))
                return null;
            if (fuelStop != null && (terminal - fuelStop.CenterXZ).sqrMagnitude < 100f * 100f)
                return null;
            if (!FindCampParking(in context, terminal, forward, obstacles, out var parking))
                return null;

            var tents = FindTentPads(in context, terminal, forward, parking, obstacles);
            if (tents.Count < 2)
                return null;

            var parts = new List<RegionalSitePart>
            {
                new("Parking", "Gravel pull-in", parking.Outline)
            };
            foreach (var tent in tents)
                parts.Add(new RegionalSitePart("TentPad", "Walk-in tent pad", tent.Outline));
            return new RegionalSite(CreateSiteId(context.Seed, RegionalSiteKind.Campground, road.id),
                RegionalSiteKind.Campground, parking.Center, Envelope(parts),
                parts.AsReadOnly(), new[] { new RegionalAccess("Driveway", road.id, new[] { terminal, parking.Center }) });
        }

        private static bool FindCampParking(in RegionalSiteContext context, Vector2 terminal, Vector2 forward,
            List<CampBarrier> obstacles, out CampPad parking)
        {
            parking = default;
            var best = float.PositiveInfinity;
            var side = SideOf(forward);
            foreach (var offset in ParkingOffsets)
            {
                for (var lane = -2; lane <= 2; lane++)
                {
                    var point = terminal + forward * offset + side * (lane * 4f);
                    if (!IsCampGround(in context, point) || !CampSegmentIsWalkable(in context, terminal, point, 0.18f, 3f))
                        continue;
                    RateParkingRotations(in context, point, forward, obstacles, ref best, ref parking);
                }
            }

            return !float.IsPositiveInfinity(best);
        }

        private static void RateParkingRotations(in RegionalSiteContext context, Vector2 center, Vector2 forward,
            List<CampBarrier> obstacles, ref float best, ref CampPad parking)
        {
            for (var angle = -3; angle <= 4; angle++)
            {
                var direction = RotateCampAxis(forward, angle, 8);
                if (!TryFitCampPad(in context, center, direction, 8f, 11f, 2.10f, out var candidate))
                    continue;
                if (candidate.Rise >= best || !CampClearsTraffic(center, obstacles, 4f))
                    continue;
                best = candidate.Rise;
                parking = candidate;
            }
        }

        private static List<CampPad> FindTentPads(in RegionalSiteContext context, Vector2 terminal, Vector2 forward,
            CampPad parking, List<CampBarrier> obstacles)
        {
            var candidates = new List<CampPad>();
            foreach (var distance in TentDistances)
                CollectTentPads(in context, terminal, forward, parking.Center, obstacles, distance, candidates);
            candidates.Sort(CompareCampPads);
            var tents = new List<CampPad>(4);
            foreach (var candidate in candidates)
            {
                if (!ClearsTentPads(candidate.Center, tents))
                    continue;
                tents.Add(candidate);
                if (tents.Count == 4)
                    break;
            }
            return tents;
        }

        private static void CollectTentPads(in RegionalSiteContext context, Vector2 terminal, Vector2 forward,
            Vector2 parking, List<CampBarrier> obstacles, float distance, List<CampPad> candidates)
        {
            for (var sector = 0; sector < 16; sector++)
            {
                var center = terminal + RotateCampAxis(forward, sector, 8) * distance;
                if ((center - parking).sqrMagnitude < 11f * 11f || !IsCampGround(in context, center) ||
                    !CampClearsTraffic(center, obstacles, 6f) ||
                    !CampSegmentIsWalkable(in context, parking, center, 0.34f, 1.5f))
                    continue;
                for (var angle = 0; angle < 4; angle++)
                {
                    var direction = RotateCampAxis(forward, angle, 4);
                    if (TryFitCampPad(in context, center, direction, 5.5f, 6.5f, 1.10f, out var tent))
                        candidates.Add(tent);
                }
            }
        }

        private static bool TryFitCampPad(in RegionalSiteContext context, Vector2 center, Vector2 forward,
            float width, float length, float riseLimit, out CampPad pad)
        {
            pad = default;
            var side = SideOf(forward);
            var low = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            for (var z = -2; z <= 2; z++)
            for (var x = -2; x <= 2; x++)
            {
                var point = center + side * (x * width * 0.25f) + forward * (z * length * 0.25f);
                if (!IsDry(in context, point, 2.5f))
                    return false;
                var height = HeightAt(in context, point);
                low = Mathf.Min(low, height);
                high = Mathf.Max(high, height);
            }

            var rise = high - low;
            if (rise > riseLimit)
                return false;
            pad = new CampPad(center, forward, width, length, rise);
            return true;
        }

        private static int CompareCampPads(CampPad a, CampPad b)
        {
            var quality = a.Rise.CompareTo(b.Rise);
            if (quality != 0)
                return quality;
            var x = a.Center.x.CompareTo(b.Center.x);
            return x == 0 ? a.Center.y.CompareTo(b.Center.y) : x;
        }

        private static bool ClearsTentPads(Vector2 point, List<CampPad> pads)
        {
            foreach (var pad in pads)
                if ((point - pad.Center).sqrMagnitude < 9.5f * 9.5f)
                    return false;
            return true;
        }

        private static bool IsCampGround(in RegionalSiteContext context, Vector2 point)
        {
            foreach (var site in context.Sites.CitySites)
            {
                if (site == null)
                    continue;
                var offset = point - site.CenterXZ;
                if (Mathf.Abs(offset.x) <= site.HalfWidthMeters + 15f &&
                    Mathf.Abs(offset.y) <= site.HalfDepthMeters + 15f)
                    return false;
            }

            return true;
        }

        private static Vector2[] Envelope(IReadOnlyList<RegionalSitePart> parts)
        {
            var low = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var high = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var part in parts)
            foreach (var point in part.Outline)
            {
                low = Vector2.Min(low, point);
                high = Vector2.Max(high, point);
            }
            return new[] { low, new Vector2(low.x, high.y), high, new Vector2(high.x, low.y) };
        }

        private static Vector2[] GroundOutline(Vector2 center, Vector2 forward, float width, float length)
        {
            var side = SideOf(forward) * (width * 0.5f);
            var along = forward * (length * 0.5f);
            return new[] { center - side - along, center + side - along, center + side + along, center - side + along };
        }

        private static Vector2 SideOf(Vector2 forward) => new(-forward.y, forward.x);

        private static Vector2 RotateCampAxis(Vector2 forward, int steps, int halfCircleSteps)
        {
            var angle = steps * Mathf.PI / halfCircleSteps;
            return forward * Mathf.Cos(angle) + SideOf(forward) * Mathf.Sin(angle);
        }
    }
}
