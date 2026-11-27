// CityLotProfilePlanner partial: open spaces scaled to size: a green or square, school playing fields, sports grounds and cemeteries. Open spaces span several touching lots to reach a realistic area.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        private const float PlayingFieldNearMeters = 120f;
        private const float PlayingFieldReachMeters = 300f;
        private const float PlayingFieldHaveMeters = 150f;
        private const float PlayingFieldSlopePercent = 10f;
        private const float SportsSlopePercent = 8f;
        private const float CemeterySlopePercent = 15f;
        private const float CemeteryMinSpread = 0.5f;
        private const float OpenTouchMeters = 2f;
        private const int OpenMaxLots = 8;

        private enum OpenKind
        {
            Sports,
            Cemetery
        }

        public static void PlanOpenSpaces(IReadOnlyList<CityGroundLot> lots, int seed, CitySiteType siteType,
            LandformField ground, float seaLevel)
        {
            if (lots == null || lots.Count == 0)
                return;

            var built = 0;
            for (var i = 0; i < lots.Count; i++)
                if (HasBuilding(lots[i]))
                    built++;

            SettlementFrame(lots, out var centre, out var radius);
            PlaceGreen(lots, siteType, ground, seaLevel, SquareAnchor(lots, siteType, centre));
            PlacePlayingFields(lots, ground, seaLevel, 0f);
            // A playing field is levelled like a pad: a school with none near tries the ground before pads, whose batters read steep (R83: 10 schools had flat lots near; natural-only lost 11 fields in R85).
            if (_naturalGround != null)
                PlacePlayingFields(lots, _naturalGround, seaLevel, PlayingFieldHaveMeters);
            if (siteType >= CitySiteType.SmallTown)
                PlaceMany(lots, "sports ground", 1 + built / 3000, ground, seaLevel, centre, radius,
                    OpenKind.Sports);
            // A cemetery is not graded: judge its slope on the ground before house pads, where there is a lot gentle enough.
            PlaceMany(lots, "cemetery", 1 + built / 10000, _naturalGround ?? ground, seaLevel, centre, radius, OpenKind.Cemetery);
            if (!HasUse(lots, "cemetery"))
                PlaceMany(lots, "cemetery", 1 + built / 10000, ground, seaLevel, centre, radius, OpenKind.Cemetery);
        }

        private static LandformField _naturalGround;

        /// <summary>The ground before house pads, for open spaces that are not graded. Pass null to clear.</summary>
        public static void UseNaturalGround(LandformField natural) => _naturalGround = natural;

        private static void PlaceGreen(IReadOnlyList<CityGroundLot> lots, CitySiteType siteType,
            LandformField ground, float seaLevel, Vector2 centre)
        {
            var best = -1;
            var bestScore = float.MinValue;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (!IsOpenCandidate(lot) || Slope(lot, ground, seaLevel) >= float.MaxValue ||
                    !CentreOf(lot, out var point))
                    continue;
                var score = -Vector2.Distance(point, centre) + VacantBonus(lot);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = i;
            }

            if (best >= 0)
                PlaceOpen(lots, best, siteType <= CitySiteType.SmallTown ? "green" : "square", float.MaxValue,
                    ground, seaLevel);
        }

        // A town or city square faces its town hall (R58 s1 City_6: the tall-building cluster stood 250 m from the civic core).
        private static Vector2 SquareAnchor(IReadOnlyList<CityGroundLot> lots, CitySiteType siteType, Vector2 centre)
        {
            if (siteType <= CitySiteType.SmallTown)
                return centre;
            for (var i = 0; i < lots.Count; i++)
                if ((lots[i]?.Use ?? "").Contains("town hall") && CentreOf(lots[i], out var hall))
                    return hall;
            return siteType >= CitySiteType.City ? DowntownCentre(lots, centre) : centre;
        }

        private const int DowntownTallLots = 40;
        private const float DowntownClusterMeters = 250f;

        // A city square belongs downtown, in the densest cluster of its tallest buildings, not at the centroid its sprawl
        // drags 200-1050 m off (R57: 16 of 20 city squares more than 250 m from the centre).
        private static Vector2 DowntownCentre(IReadOnlyList<CityGroundLot> lots, Vector2 fallback)
        {
            var tall = new List<CityGroundLot>();
            for (var i = 0; i < lots.Count; i++)
                if (HasBuilding(lots[i]) && CentreOf(lots[i], out _))
                    tall.Add(lots[i]);
            tall.Sort((a, b) => b.Floors.CompareTo(a.Floors));
            var points = new List<Vector2>();
            for (var i = 0; i < tall.Count && i < DowntownTallLots; i++)
            {
                CentreOf(tall[i], out var c);
                points.Add(c);
            }
            var peak = -1;
            var peakCount = 0;
            for (var i = 0; i < points.Count; i++)
            {
                var count = ClusterSum(points, points[i], out _);
                if (count > peakCount)
                    (peak, peakCount) = (i, count);
            }
            if (peak < 0)
                return fallback;
            ClusterSum(points, points[peak], out var sum);
            return sum / peakCount;
        }

        private static int ClusterSum(List<Vector2> points, Vector2 at, out Vector2 sum)
        {
            sum = Vector2.zero;
            var count = 0;
            foreach (var p in points)
                if (Vector2.Distance(p, at) < DowntownClusterMeters)
                    (sum, count) = (sum + p, count + 1);
            return count;
        }

        // A school with a field within haveMeters is skipped.
        private static void PlacePlayingFields(IReadOnlyList<CityGroundLot> lots, LandformField ground,
            float seaLevel, float haveMeters)
        {
            for (var s = 0; s < lots.Count; s++)
            {
                if (!HasUse(lots[s], "school") || !CentreOf(lots[s], out var school) ||
                    (haveMeters > 0f && HasFieldNear(lots, school, haveMeters)))
                    continue;
                // Beside the school first; a vacant lot 200 m off outbid a house lot next door (R82: 20 of 149 schools had no field within 150 m).
                var best = NearestPlayingField(lots, school, ground, seaLevel, PlayingFieldNearMeters);
                if (best < 0)
                    best = NearestPlayingField(lots, school, ground, seaLevel, PlayingFieldReachMeters);
                if (best >= 0)
                    PlaceOpen(lots, best, "playing field", PlayingFieldSlopePercent, ground, seaLevel);
            }
        }

        private static int NearestPlayingField(IReadOnlyList<CityGroundLot> lots, Vector2 school,
            LandformField ground, float seaLevel, float reach = PlayingFieldReachMeters)
        {
            var best = -1;
            var bestScore = float.MinValue;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (!IsOpenCandidate(lot) || Slope(lot, ground, seaLevel) >= PlayingFieldSlopePercent ||
                    !CentreOf(lot, out var point))
                    continue;
                var distance = Vector2.Distance(point, school);
                if (distance > reach)
                    continue;
                var score = -distance + VacantBonus(lot);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = i;
            }

            return best;
        }

        private static void PlaceMany(IReadOnlyList<CityGroundLot> lots, string use, int target,
            LandformField ground, float seaLevel, Vector2 centre, float radius, OpenKind kind)
        {
            for (var n = 0; n < target; n++)
            {
                var pick = PickOpenLot(lots, ground, seaLevel, centre, radius, kind);
                if (pick < 0)
                    return;
                var limit = kind == OpenKind.Sports ? SportsSlopePercent : CemeterySlopePercent;
                PlaceOpen(lots, pick, use, limit, ground, seaLevel);
            }
        }

        private static int PickOpenLot(IReadOnlyList<CityGroundLot> lots, LandformField ground, float seaLevel,
            Vector2 centre, float radius, OpenKind kind)
        {
            var limit = kind == OpenKind.Sports ? SportsSlopePercent : CemeterySlopePercent;
            var best = -1;
            var bestScore = float.MinValue;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (!IsOpenCandidate(lot) || (kind == OpenKind.Cemetery && lot.Floodplain) ||
                    !CentreOf(lot, out var point))
                    continue;

                var slope = Slope(lot, ground, seaLevel);
                if (slope >= limit)
                    continue;
                var t = Mathf.Clamp01(Vector2.Distance(point, centre) / radius);
                if (kind == OpenKind.Cemetery && t < CemeteryMinSpread)
                    continue;

                var score = OpenScore(kind, lot, t, slope) + VacantBonus(lot);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = i;
            }

            return best;
        }

        private static float OpenScore(OpenKind kind, CityGroundLot lot, float t, float slope) =>
            kind == OpenKind.Sports
                ? AreaOf(lot) / 100f + 40f * t
                : 60f * t - 5f * slope + AreaOf(lot) / 200f;

        private static bool IsOpenCandidate(CityGroundLot lot) =>
            lot != null && lot.Bounds != null && lot.Bounds.Length == 4 &&
            (lot.Use == "vacant" || lot.Use == "house");

        private static float Slope(CityGroundLot lot, LandformField ground, float seaLevel)
        {
            if (ground == null || !CentreOf(lot, out var point))
                return 0f;
            return CellSlopePercent(ground, point, seaLevel);
        }

        private static float VacantBonus(CityGroundLot lot) => lot.Use == "vacant" ? 50f : 0f;

        private static float OpenTargetArea(string use) => use switch
        {
            "green" => 1500f,
            "square" => 1200f,
            "playing field" => 3000f,
            "sports ground" => 6000f,
            "cemetery" => 4000f,
            _ => 0f
        };

        private static void PlaceOpen(IReadOnlyList<CityGroundLot> lots, int index, string use, float slopeLimit,
            LandformField ground, float seaLevel)
        {
            MakeOpenUse(lots[index], use);
            var group = new List<CityGroundLot> { lots[index] };
            var target = OpenTargetArea(use);
            var area = AreaOf(lots[index]);
            while (area < target && group.Count < OpenMaxLots)
            {
                var next = NextOpenLot(lots, group, use, slopeLimit, ground, seaLevel);
                if (next < 0)
                    return;
                MakeOpenUse(lots[next], use);
                area += AreaOf(lots[next]);
                group.Add(lots[next]);
            }
        }

        private static int NextOpenLot(IReadOnlyList<CityGroundLot> lots, List<CityGroundLot> group, string use,
            float slopeLimit, LandformField ground, float seaLevel)
        {
            if (!CentreOf(group[0], out var first))
                return -1;
            var best = -1;
            var bestScore = float.MinValue;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                // Grow over empty lots only: a park fills vacant ground, it does not clear houses.
                if (!IsOpenCandidate(lot) || lot.Use != "vacant" || (use == "cemetery" && lot.Floodplain) ||
                    Slope(lot, ground, seaLevel) >= slopeLimit || !TouchesGroup(group, lot) ||
                    !CentreOf(lot, out var point))
                    continue;
                var score = VacantBonus(lot) - Vector2.Distance(point, first);
                if (score <= bestScore)
                    continue;
                bestScore = score;
                best = i;
            }

            return best;
        }

        private static bool TouchesGroup(List<CityGroundLot> group, CityGroundLot lot)
        {
            foreach (var member in group)
                if (Touches(member.Bounds, lot.Bounds))
                    return true;
            return false;
        }

        private static bool Touches(float[] a, float[] b)
        {
            var dx = Mathf.Max(0f, Mathf.Max(a[0] - b[2], b[0] - a[2]));
            var dz = Mathf.Max(0f, Mathf.Max(a[1] - b[3], b[1] - a[3]));
            return dx <= OpenTouchMeters && dz <= OpenTouchMeters;
        }

        private static void MakeOpenUse(CityGroundLot lot, string use)
        {
            lot.Use = use;
            lot.Building = null;
            lot.Outline = null;
            lot.Pad = VacantPad;
            lot.FootDrop = 0f;
            lot.Floors = 0;
            lot.HeightMeters = 0f;
        }
    }
}
