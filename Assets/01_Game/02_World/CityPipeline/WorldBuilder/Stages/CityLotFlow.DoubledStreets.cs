using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: a short street running beside another is dropped when no built lot would lose its only frontage, re-hanging any street that ends on it (P9 R77, R77b: re-hang, R78: built-lot frontage, R79: snap onto a nearby junction).
    public static partial class CityLotFlow
    {
        private const float DoubledAlongMeters = 8f;
        private const float DoubledShare = 0.8f;
        private const float DoubledMinLengthMeters = 15f;
        private const float DoubledSampleMeters = 2f;
        private const float DoubledJoinMeters = 1f;
        // the near-miss check counts an end within 4 m as joined, so such an end hangs on the dropped street too
        private const float HangingEndMeters = 4f;
        private const float RehangJunctionGapMeters = 12f;
        private const float SnapMinAngleDegrees = 30f;
        private const float SnapMaxTurnDegrees = 20f;
        private const float FrontageTouchMeters = 6f;
        public static int LateDoubledStreetsDropped;
        public static int LateDoubledRehung, LateDoubledKeptLocked, LateDoubledKeptLot, LateDoubledKeptHolds;
        public static int LateDoubledSnapped, LateDoubledSnapCrossroads;
        public static int LateSnapSkipMove, LateSnapSkipJunction, LateSnapSkipArms, LateSnapSkipAngle, LateSnapSkipTurn;
        public static readonly List<float> LateDoubledSnapMoves = new List<float>();
        private static readonly List<float> SnapMovesPending = new List<float>();
        private static int _snapCrossroadsPending;
        public static int LateDoubledLotsRefronted;

        public static void DropLateDoubledStreets(List<RoadPolyline> roads, List<CityGroundLot> lots)
        {
            LateDoubledStreetsDropped = 0;
            LateDoubledRehung = 0;
            LateDoubledKeptLocked = 0;
            LateDoubledKeptLot = 0;
            LateDoubledKeptHolds = 0;
            LateDoubledSnapped = 0;
            LateDoubledSnapCrossroads = 0;
            LateDoubledSnapMoves.Clear();
            LateSnapSkipMove = LateSnapSkipJunction = LateSnapSkipArms = LateSnapSkipAngle = LateSnapSkipTurn = 0;
            LateDoubledLotsRefronted = 0;
            if (roads == null)
                return;
            var candidates = new List<RoadPolyline>();
            foreach (var road in roads)
                if (road?.pointsXZ != null && road.pointsXZ.Count >= 2 &&
                    LatePolylineLength(road.pointsXZ) >= DoubledMinLengthMeters)
                    candidates.Add(road);
            candidates.Sort((a, b) => LatePolylineLength(a.pointsXZ).CompareTo(LatePolylineLength(b.pointsXZ)));
            foreach (var road in candidates)
            {
                if (!roads.Contains(road))
                    continue;
                if (LateEndLocked(road))
                {
                    if (DoubledBy(road, roads) != null)
                        LateDoubledKeptLocked++;
                    continue;
                }
                var other = DoubledBy(road, roads);
                if (other == null)
                    continue;
                if (LosesFrontage(road, roads, lots, out var fronting))
                {
                    LateDoubledKeptLot++;
                    continue;
                }
                if (!TryRehang(roads, road, other, lots, out var moved, out var snapped))
                    continue;
                LateDoubledRehung += moved;
                LateDoubledSnapped += snapped;
                LateDoubledSnapMoves.AddRange(SnapMovesPending);
                LateDoubledSnapCrossroads += _snapCrossroadsPending;
                roads.Remove(road);
                LateDoubledStreetsDropped++;
                LateDoubledLotsRefronted += fronting;
            }
        }

        private static RoadPolyline DoubledBy(RoadPolyline road, List<RoadPolyline> roads)
        {
            foreach (var other in roads)
                if (DoubledBy(road, other))
                    return other;
            return null;
        }

        private static bool DoubledBy(RoadPolyline road, RoadPolyline other)
        {
            if (other == null || other == road || other.pointsXZ == null || other.pointsXZ.Count < 2 ||
                other.widthMeters + 0.5f < road.widthMeters)
                return false;
            var points = road.pointsXZ;
            if (DistanceToRoad(other.pointsXZ, points[0]) > DoubledAlongMeters ||
                DistanceToRoad(other.pointsXZ, points[^1]) > DoubledAlongMeters)
                return false;
            // a perpendicular connector's far end is far from each side, so it fails the share
            return SampleShareNear(other.pointsXZ, points) >= DoubledShare;
        }

        private static float DistanceToRoad(List<Vector2> other, Vector2 point)
        {
            var best = float.MaxValue;
            for (var i = 1; i < other.Count; i++)
                best = Mathf.Min(best, DistanceToSegment(point, other[i - 1], other[i]));
            return best;
        }

        private static Vector2 NearestOnRoad(List<Vector2> road, Vector2 point)
        {
            var best = point;
            var bestDistance = float.MaxValue;
            for (var i = 1; i < road.Count; i++)
            {
                var candidate = NearestOnSegment(point, road[i - 1], road[i]);
                var distance = Vector2.Distance(point, candidate);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
            return best;
        }

        private static Vector2 NearestOnSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return a + delta * t;
        }

        private static float SampleShareNear(List<Vector2> other, List<Vector2> points)
        {
            var total = 0;
            var near = 0;
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / DoubledSampleMeters));
                for (var s = 0; s < steps; s++)
                {
                    total++;
                    if (DistanceToRoad(other, Vector2.Lerp(a, b, s / (float)steps)) <= DoubledAlongMeters)
                        near++;
                }
            }
            total++;
            if (DistanceToRoad(other, points[^1]) <= DoubledAlongMeters)
                near++;
            return near / (float)total;
        }

        // A built lot keeps the candidate only when the candidate is its only road within reach.
        private static bool LosesFrontage(RoadPolyline candidate, List<RoadPolyline> roads, List<CityGroundLot> lots,
            out int fronting)
        {
            var loses = false;
            fronting = 0;
            if (lots == null)
                return false;
            var reach = Expanded(RoadBounds(candidate.pointsXZ), FrontageTouchMeters + candidate.widthMeters / 2f + 1f);
            foreach (var lot in lots)
            {
                if (!TryFrontageMidpoint(lot, out var mid) || !BoundsContain(reach, mid) ||
                    GapToRoad(candidate, mid) > FrontageTouchMeters)
                    continue;
                fronting++;
                if (!OtherRoadFronts(roads, candidate, mid))
                    loses = true;
            }
            return loses;
        }

        private static bool TryFrontageMidpoint(CityGroundLot lot, out Vector2 mid)
        {
            mid = default;
            if (lot?.Building == null || lot.Building.Length < 3 || lot.Street == null || lot.Street.Length < 2)
                return false;
            var a = lot.Street[0];
            var b = lot.Street[lot.Street.Length - 1];
            if (a == null || b == null || a.Length < 2 || b.Length < 2)
                return false;
            mid = new Vector2((a[0] + b[0]) * 0.5f, (a[1] + b[1]) * 0.5f);
            return true;
        }

        private static float GapToRoad(RoadPolyline road, Vector2 point) =>
            DistanceToRoad(road.pointsXZ, point) - road.widthMeters / 2f;

        private static bool OtherRoadFronts(List<RoadPolyline> roads, RoadPolyline candidate, Vector2 mid)
        {
            foreach (var other in roads)
                if (other != null && other != candidate && other.pointsXZ != null && other.pointsXZ.Count >= 2 &&
                    GapToRoad(other, mid) <= FrontageTouchMeters)
                    return true;
            return false;
        }

        private static List<KeyValuePair<RoadPolyline, int>> HangingEnds(List<RoadPolyline> roads, RoadPolyline road)
        {
            var ends = new List<KeyValuePair<RoadPolyline, int>>();
            foreach (var h in roads)
            {
                if (h == null || h == road || h.pointsXZ == null || h.pointsXZ.Count < 2)
                    continue;
                if (HangingEnd(roads, road, h, h.pointsXZ[0]))
                    ends.Add(new KeyValuePair<RoadPolyline, int>(h, 0));
                // a closed ring lists both ends; their shared landing then sits under 12 m apart and holds the street
                if (HangingEnd(roads, road, h, h.pointsXZ[^1]))
                    ends.Add(new KeyValuePair<RoadPolyline, int>(h, h.pointsXZ.Count - 1));
            }
            return ends;
        }

        // P9 R78: a re-hung end can pull its road away from a lot it fronted; undo the move and keep the street then
        private static bool TryRehang(List<RoadPolyline> roads, RoadPolyline road, RoadPolyline other,
            List<CityGroundLot> lots, out int moved, out int snapped)
        {
            var ends = HangingEnds(roads, road);
            var saved = ends.ConvertAll(end => end.Key.pointsXZ[end.Value]);
            moved = RehangWithin(roads, road, ends, other.pointsXZ, out snapped);
            if (moved < 0)
            {
                LateDoubledKeptHolds++;
                return false;
            }
            if (!LosesFrontage(road, roads, lots, out _))
                return true;
            for (var i = 0; i < ends.Count; i++)
                ends[i].Key.pointsXZ[ends[i].Value] = saved[i];
            LateDoubledKeptLot++;
            return false;
        }

        // -1 means at least one end is too far or lands too near a junction, so nothing was moved.
        private static int RehangWithin(List<RoadPolyline> roads, RoadPolyline dropped,
            List<KeyValuePair<RoadPolyline, int>> ends, List<Vector2> target, out int snapped)
        {
            snapped = 0;
            SnapMovesPending.Clear();
            _snapCrossroadsPending = 0;
            var junctions = JunctionsOn(roads, dropped, target);
            var landings = new List<Vector2>(ends.Count);
            var moved = new List<Vector2>(ends.Count);
            var used = new List<Vector2>();
            var snapCount = 0;
            foreach (var end in ends)
            {
                var point = end.Key.pointsXZ[end.Value];
                var landing = NearestOnRoad(target, point);
                if (Vector2.Distance(point, landing) > DoubledAlongMeters + DoubledJoinMeters)
                    return -1;
                if (TooCloseToJunction(landing, landings))
                    return -1;
                if (!TooCloseToJunction(landing, junctions))
                {
                    landings.Add(landing);
                    moved.Add(landing);
                    continue;
                }
                if (!TrySnap(roads, dropped, target, end, point, landing, junctions, used, landings,
                        out var junction))
                    return -1;
                used.Add(junction);
                moved.Add(junction);
                snapCount++;
            }
            for (var i = 0; i < ends.Count; i++)
                ends[i].Key.pointsXZ[ends[i].Value] = moved[i];
            snapped = snapCount;
            return ends.Count;
        }

        private static bool TrySnap(List<RoadPolyline> roads, RoadPolyline dropped, List<Vector2> target,
            KeyValuePair<RoadPolyline, int> end, Vector2 point, Vector2 landing, List<Vector2> junctions,
            List<Vector2> used, List<Vector2> landings, out Vector2 junction)
        {
            if (!TryNearestJunction(landing, junctions, out junction))
                return false;
            if (Vector2.Distance(point, junction) > RehangJunctionGapMeters)
                return Skip(ref LateSnapSkipMove);
            if (used.Contains(junction) || TooCloseToJunction(junction, landings))
                return Skip(ref LateSnapSkipJunction);
            var arms = ArmsAt(roads, dropped, end.Key, target, junction);
            if (arms > 4)
                return Skip(ref LateSnapSkipArms);
            if (AcuteAt(roads, dropped, end.Key, target, junction, end.Value))
                return Skip(ref LateSnapSkipAngle);
            if (TurnsTooFar(end.Key.pointsXZ, end.Value, point, junction))
                return Skip(ref LateSnapSkipTurn);
            SnapMovesPending.Add(Vector2.Distance(point, junction));
            if (arms == 4)
                _snapCrossroadsPending++;
            return true;
        }

        // P3 R79 report: why snaps were skipped (counted per attempt, also when the drop is later undone)
        private static bool Skip(ref int counter)
        {
            counter++;
            return false;
        }

        private static bool TryNearestJunction(Vector2 landing, List<Vector2> junctions, out Vector2 nearest)
        {
            nearest = default;
            var best = RehangJunctionGapMeters;
            var found = false;
            foreach (var junction in junctions)
            {
                var distance = Vector2.Distance(landing, junction);
                if (distance >= best)
                    continue;
                best = distance;
                nearest = junction;
                found = true;
            }
            return found;
        }

        // arms a snap onto `junction` would leave: the target's sides, other roads' ends, the moving end
        private static int ArmsAt(List<RoadPolyline> roads, RoadPolyline dropped, RoadPolyline moving,
            List<Vector2> target, Vector2 junction)
        {
            var arms = JoinsAt(target, junction) ? 1 : 2;
            foreach (var road in roads)
                if (LeavesAt(road, dropped, moving, target) && JoinsAt(road.pointsXZ, junction))
                    arms++;
            return arms + 1;
        }

        private static bool LeavesAt(RoadPolyline road, RoadPolyline dropped, RoadPolyline moving,
            List<Vector2> target) =>
            road != null && road != dropped && road != moving && road.pointsXZ != null &&
            road.pointsXZ.Count >= 2 && road.pointsXZ != target;

        private static bool JoinsAt(List<Vector2> road, Vector2 junction) =>
            Vector2.Distance(road[0], junction) <= DoubledJoinMeters ||
            Vector2.Distance(road[^1], junction) <= DoubledJoinMeters;

        private static bool AcuteAt(List<RoadPolyline> roads, RoadPolyline dropped, RoadPolyline moving,
            List<Vector2> target, Vector2 junction, int endIndex)
        {
            var points = moving.pointsXZ;
            var neighbour = endIndex == 0 ? points[1] : points[points.Count - 2];
            var leg = neighbour - junction;
            if (leg.sqrMagnitude < 1e-6f)
                return false;
            var arms = new List<Vector2>();
            AddTargetArms(target, junction, arms);
            foreach (var road in roads)
                if (LeavesAt(road, dropped, moving, target))
                    AddRoadArm(road.pointsXZ, junction, arms);
            foreach (var arm in arms)
                if (arm.sqrMagnitude > 1e-6f && Vector2.Angle(leg, arm) < SnapMinAngleDegrees)
                    return true;
            return false;
        }

        // P3 R79b: a snap that swings the moving street's last leg more than 20 deg kinks it (R79 roadZigzag rose)
        private static bool TurnsTooFar(List<Vector2> points, int endIndex, Vector2 point, Vector2 junction)
        {
            var neighbour = endIndex == 0 ? points[1] : points[points.Count - 2];
            var before = point - neighbour;
            var after = junction - neighbour;
            return before.sqrMagnitude > 1e-6f && after.sqrMagnitude > 1e-6f
                && Vector2.Angle(before, after) > SnapMaxTurnDegrees;
        }

        // the target leaves the junction along itself on each side it reaches
        private static void AddTargetArms(List<Vector2> target, Vector2 junction, List<Vector2> arms)
        {
            var vertex = NearestVertex(target, junction);
            if (Vector2.Distance(junction, target[vertex]) <= DoubledJoinMeters)
            {
                if (vertex > 0) arms.Add(target[vertex - 1] - target[vertex]);
                if (vertex < target.Count - 1) arms.Add(target[vertex + 1] - target[vertex]);
                return;
            }
            var segment = NearestSegment(target, junction);
            var tangent = target[segment] - target[segment - 1];
            arms.Add(tangent);
            arms.Add(-tangent);
        }

        private static void AddRoadArm(List<Vector2> points, Vector2 junction, List<Vector2> arms)
        {
            if (Vector2.Distance(points[0], junction) <= DoubledJoinMeters)
                arms.Add(points[1] - points[0]);
            if (Vector2.Distance(points[^1], junction) <= DoubledJoinMeters)
                arms.Add(points[^2] - points[^1]);
        }

        private static int NearestVertex(List<Vector2> points, Vector2 junction)
        {
            var best = 0;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < points.Count; i++)
            {
                var distance = Vector2.Distance(junction, points[i]);
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
            }
            return best;
        }

        private static int NearestSegment(List<Vector2> points, Vector2 junction)
        {
            var best = 1;
            var bestDistance = float.MaxValue;
            for (var i = 1; i < points.Count; i++)
            {
                var distance = Vector2.Distance(junction, NearestOnSegment(junction, points[i - 1], points[i]));
                if (distance >= bestDistance)
                    continue;
                bestDistance = distance;
                best = i;
            }
            return best;
        }

        // P3: a moved end must not make a junction too close to one already on the doubling road
        private static List<Vector2> JunctionsOn(List<RoadPolyline> roads, RoadPolyline dropped, List<Vector2> target)
        {
            var junctions = new List<Vector2> { target[0], target[^1] };
            foreach (var road in roads)
            {
                if (road == null || road == dropped || road.pointsXZ == null || road.pointsXZ.Count < 2 || road.pointsXZ == target)
                    continue;
                if (DistanceToRoad(target, road.pointsXZ[0]) <= DoubledJoinMeters) junctions.Add(road.pointsXZ[0]);
                if (DistanceToRoad(target, road.pointsXZ[^1]) <= DoubledJoinMeters) junctions.Add(road.pointsXZ[^1]);
            }
            return junctions;
        }

        private static bool TooCloseToJunction(Vector2 landing, List<Vector2> junctions)
        {
            foreach (var junction in junctions)
                if (Vector2.Distance(landing, junction) < RehangJunctionGapMeters)
                    return true;
            return false;
        }

        private static bool HangingEnd(List<RoadPolyline> roads, RoadPolyline road, RoadPolyline other, Vector2 end)
        {
            if (DistanceToRoad(road.pointsXZ, end) > HangingEndMeters)
                return false;
            foreach (var third in roads)
                if (third != null && third != road && third != other && third.pointsXZ != null &&
                    third.pointsXZ.Count >= 2 && DistanceToRoad(third.pointsXZ, end) <= DoubledJoinMeters)
                    return false;
            return true;
        }
    }
}
