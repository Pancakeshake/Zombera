// P9 (review Q1): street ends that face each other across a river get the bridge an earlier cut dropped.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        private readonly struct FacingEnd
        {
            public readonly Vector2 XZ, Heading;
            public readonly RoadPolyline Road;
            public readonly int RoadIndex, PointIndex;
            public FacingEnd(Vector2 xz, Vector2 heading, RoadPolyline road, int roadIndex, int pointIndex) =>
                (XZ, Heading, Road, RoadIndex, PointIndex) = (xz, heading, road, roadIndex, pointIndex);
        }

        private readonly struct StreetCrossing
        {
            public readonly Vector2 Hit, Split;
            public readonly RoadPolyline Road;
            public readonly int Segment;
            public readonly float U;
            public readonly bool Dry;
            public StreetCrossing(Vector2 hit, Vector2 split, RoadPolyline road, int segment, float u, bool dry) =>
                (Hit, Split, Road, Segment, U, Dry) = (hit, split, road, segment, u, dry);
        }

        public static List<RoadPolyline> BridgeFacingRiverEnds(List<RoadPolyline> roads, HydrologyPlan water,
            IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths = null, IEnumerable<CityGroundLot> lots = null,
            IReadOnlyList<RoadPolyline> regional = null)
        {
            _regionalRoads = regional; // P9 R75c: regional roads count as streets a new piece must not tangle with
            if (roads == null || water?.WaterClass == null)
                return new List<RoadPolyline>();
            mouths ??= MouthsFromPlan(water);
            var ends = new List<FacingEnd>();
            var bridgeMids = new List<Vector2>();
            CollectEnds(roads, water, ends, bridgeMids);
            var added = AcceptBridges(roads, ends, bridgeMids, CollectCandidates(ends, water, mouths), water, out var used);
            BridgeEndsToStreets(roads, ends, used, bridgeMids, water, mouths, lots, added);
            return added;
        }

        private static void CollectEnds(List<RoadPolyline> roads, HydrologyPlan water,
            List<FacingEnd> ends, List<Vector2> bridgeMids)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                if (road.isOrganicRiverBridge)
                {
                    bridgeMids.Add((road.pointsXZ[0] + road.pointsXZ[^1]) * 0.5f);
                    continue;
                }
                if (road.roadClass == RoadClass.Highway || road.isShoreAccess) continue;
                AddEnd(ends, road, i, 0, water);
                AddEnd(ends, road, i, road.pointsXZ.Count - 1, water);
            }
        }

        private static void AddEnd(List<FacingEnd> ends, RoadPolyline road, int roadIndex, int pointIndex,
            HydrologyPlan water)
        {
            var point = road.pointsXZ[pointIndex];
            if (IsWaterCell(water, IndexAt(water, point))) return;
            ends.Add(new FacingEnd(point, HeadingAt(road, pointIndex), road, roadIndex, pointIndex));
        }

        // Walk back along the polyline to the first point at least 5 m from the end; the far end if none is.
        private static Vector2 HeadingAt(RoadPolyline road, int pointIndex)
        {
            var points = road.pointsXZ;
            var step = pointIndex == 0 ? 1 : -1;
            var end = points[pointIndex];
            var cursor = pointIndex + step;
            var travelled = Vector2.Distance(end, points[cursor]);
            while (travelled < 5f && cursor + step >= 0 && cursor + step < points.Count)
            {
                cursor += step;
                travelled += Vector2.Distance(points[cursor - step], points[cursor]);
            }
            return (end - points[cursor]).normalized;
        }

        private static List<(float D, int A, int B)> CollectCandidates(List<FacingEnd> ends, HydrologyPlan water,
            IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths)
        {
            var candidates = new List<(float D, int A, int B)>();
            for (var a = 0; a < ends.Count; a++)
            for (var b = a + 1; b < ends.Count; b++)
                TryCandidate(ends, a, b, water, mouths, candidates);
            candidates.Sort((x, y) => x.D.CompareTo(y.D));
            return candidates;
        }

        private static void TryCandidate(List<FacingEnd> ends, int a, int b, HydrologyPlan water,
            IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths, List<(float D, int A, int B)> candidates)
        {
            var ea = ends[a];
            var eb = ends[b];
            if (ea.RoadIndex == eb.RoadIndex) return;
            var delta = eb.XZ - ea.XZ;
            if (Mathf.Abs(delta.x) > 150f || Mathf.Abs(delta.y) > 150f) return;
            var d = delta.magnitude;
            if (d < 10f || d > 150f) return;
            var direction = delta / d;
            var facingA = Vector2.Dot(ea.Heading, direction);
            var facingB = Vector2.Dot(eb.Heading, -direction);
            if (Mathf.Max(facingA, facingB) < 0.82f || Mathf.Min(facingA, facingB) < 0.5f) return;
            // P9 (lab, s1 Metropolis_1): at a river mouth one street may bend onto the bridge; elsewhere both face it.
            if (Mathf.Min(facingA, facingB) < 0.82f && MouthCap(water, mouths, (ea.XZ + eb.XZ) * 0.5f) <= 0f) return;
            if (CrossesRiver(water, mouths, ea.XZ, eb.XZ, d)) candidates.Add((d, a, b));
        }

        // P15's river-split pass calls this without mouths: it gets the plan's.
        private static bool CrossesRiver(HydrologyPlan water, Vector2 a, Vector2 b, float d) =>
            CrossesRiver(water, MouthsFromPlan(water), a, b, d);

        private static bool CrossesRiver(HydrologyPlan water, IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths,
            Vector2 a, Vector2 b, float d)
        {
            if (!SampleRiverRun(water, a, b, d, out var first, out var last))
                return false;
            // P9: a bridge lands near both banks and crosses the channel: its wet run is no longer than the river is wide across it.
            if (first < 0f || first > MaxBridgeApproachMeters || d - last > MaxBridgeApproachMeters)
                return false;
            return WetRunFits(water, mouths, a, b, d, first, last);
        }

        // Shared by the strict crossing and P9's dry far approach; false when the line touches sea or lake.
        private static bool SampleRiverRun(HydrologyPlan water, Vector2 a, Vector2 b, float d,
            out float first, out float last)
        {
            first = -1f;
            last = -1f;
            var steps = Mathf.CeilToInt(d / 3f);
            for (var s = 0; s <= steps; s++)
            {
                var along = s == steps ? d : s * 3f;
                var cls = water.WaterClass[IndexAt(water, Vector2.Lerp(a, b, along / d))];
                if (cls == WorldWaterClass.Ocean || cls == WorldWaterClass.Lake) return false;
                if (cls != WorldWaterClass.River) continue;
                first = first < 0f ? along : first;
                last = along;
            }
            return true;
        }

        private static bool WetRunFits(HydrologyPlan water, IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths,
            Vector2 a, Vector2 b, float d, float first, float last)
        {
            var direction = (b - a) / d;
            var wetMid = a + direction * ((first + last) * 0.5f);
            var wet = last - first;
            return wet <= RiverExtent(water, wetMid, new Vector2(-direction.y, direction.x)) || wet <= MouthCap(water, mouths, wetMid);
        }

        // P9 (lab): at a mouth the river cells fan out along the lake or sea edge, so a crossing there is longer than the
        // channel upstream; cap its wet run at 1.5x the cell width across the river's last point (mouths only, no confluences).
        private static float MouthCap(HydrologyPlan water, IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths, Vector2 wetMid)
        {
            foreach (var (mouth, flow) in mouths)
            {
                if (Vector2.Distance(mouth, wetMid) > 45f) continue;
                return 1.5f * RiverExtent(water, mouth, new Vector2(-flow.y, flow.x));
            }
            return 0f;
        }

        // The plan's Rivers only hold ocean mouths; these are the same records the mouth rule always read.
        private static List<(Vector2 Mouth, Vector2 Flow)> MouthsFromPlan(HydrologyPlan water)
        {
            var mouths = new List<(Vector2 Mouth, Vector2 Flow)>();
            foreach (var river in water.Rivers)
            {
                var points = river.PointsXZ;
                if (points == null || points.Length < 2 || !(river.HasOceanMouth || river.JoinLakeStableId != 0)) continue;
                mouths.Add((points[^1], (points[^1] - points[^2]).normalized));
            }
            return mouths;
        }

        private const float MaxBridgeApproachMeters = 35f;
        private const float MaxDryApproachMeters = 100f;
        private const float BridgeLandingMeters = 10f;
        private const float MaxDryApproachGrade = 0.115f;

        // The deck is level, so the dry street climbs the whole bank: hold it to the city stamp's 11.5% street grade cap.
        private static bool TooSteep(FacingEnd end, RoadPolyline hitRoad, int segment, float u, float length)
        {
            var ye = end.Road.profileY;
            var yh = hitRoad.profileY;
            if (ye == null || yh == null || ye.Count != end.Road.pointsXZ.Count || yh.Count != hitRoad.pointsXZ.Count) return false;
            return Mathf.Abs(ProfileAt(hitRoad, segment, u) - ye[end.PointIndex]) > MaxDryApproachGrade * length;
        }

        // River cells either side of a point along a direction, out to the 150 m span cap each way.
        private static float RiverExtent(HydrologyPlan water, Vector2 point, Vector2 direction)
        {
            var extent = 0f;
            foreach (var sign in new[] { 1f, -1f })
                for (var t = 3f; t <= 150f && water.WaterClass[IndexAt(water, point + direction * (sign * t))] == WorldWaterClass.River; t += 3f)
                    extent += 3f;
            return extent;
        }

        private static List<RoadPolyline> AcceptBridges(List<RoadPolyline> roads, List<FacingEnd> ends,
            List<Vector2> bridgeMids, List<(float D, int A, int B)> candidates, HydrologyPlan water, out bool[] used)
        {
            var added = new List<RoadPolyline>();
            used = new bool[ends.Count];
            foreach (var candidate in candidates)
            {
                if (used[candidate.A] || used[candidate.B]) continue;
                var ea = ends[candidate.A];
                var eb = ends[candidate.B];
                var mid = (ea.XZ + eb.XZ) * 0.5f;
                if (NearBridge(bridgeMids, mid)) continue;
                if (PieceTangles(roads, ea.XZ, eb.XZ, ea.Road, eb.Road, water)) continue;
                var bridge = NewBridge(added.Count, ea, eb);
                roads.Add(bridge);
                added.Add(bridge);
                bridgeMids.Add(mid);
                used[candidate.A] = used[candidate.B] = true;
            }
            return added;
        }

        // P9 (review Q1): a street that ends at a river facing a street on the far bank (no end there) gets the bridge too.
        private static void BridgeEndsToStreets(List<RoadPolyline> roads, List<FacingEnd> ends, bool[] used,
            List<Vector2> bridgeMids, HydrologyPlan water, IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths,
            IEnumerable<CityGroundLot> lots, List<RoadPolyline> added)
        {
            var outlines = LotOutlines(lots);
            for (var e = 0; e < ends.Count; e++)
            {
                if (used[e]) continue;
                var end = ends[e];
                if (!TryEndToStreet(roads, end, bridgeMids, water, mouths, outlines, out var crossing))
                    continue;
                var k = added.Count;
                var bridge = NewStreetBridge(k, end, crossing, out var hitY);
                roads.Add(bridge);
                added.Add(bridge);
                if (crossing.Dry)
                {
                    var street = NewDryStreet(k, crossing, bridge, hitY);
                    roads.Add(street);
                    added.Add(street);
                }
                bridgeMids.Add((end.XZ + crossing.Split) * 0.5f);
                used[e] = true;
            }
        }

        private static bool TryEndToStreet(List<RoadPolyline> roads, FacingEnd end, List<Vector2> bridgeMids,
            HydrologyPlan water, IReadOnlyList<(Vector2 Mouth, Vector2 Flow)> mouths,
            Dictionary<Vector2Int, List<Vector2[]>> outlines, out StreetCrossing crossing)
        {
            crossing = default;
            if (!RayHit(roads, end, out var hit, out var hitRoad, out var hitSegment, out var hitU, out var t))
                return false;
            if (!SampleRiverRun(water, end.XZ, hit, t, out var first, out var last))
                return false;
            if (first < 0f || first > MaxBridgeApproachMeters || !WetRunFits(water, mouths, end.XZ, hit, t, first, last))
                return false;
            // P9 (lab, s3 City_4): a far-bank street up to 100 m back still lands when the dry approach clears the lots.
            var far = t - last;
            var dry = far > MaxBridgeApproachMeters;
            if (dry && far > MaxDryApproachMeters) return false;
            var direction = (hit - end.XZ) / t;
            var split = dry ? end.XZ + direction * (last + BridgeLandingMeters) : hit;
            if (dry && !DryApproachClear(outlines, end, split, ref hit, hitRoad, hitSegment, hitU, water)) return false;
            if (NearBridge(bridgeMids, (end.XZ + split) * 0.5f)) return false;
            if (LandingRejected(roads, end, split, direction, dry, hitRoad, ref hit, ref hitSegment, ref hitU, water)) return false;
            crossing = new StreetCrossing(hit, split, hitRoad, hitSegment, hitU, dry);
            return true;
        }

        private static bool RayHit(List<RoadPolyline> roads, FacingEnd end, out Vector2 hit,
            out RoadPolyline hitRoad, out int hitSegment, out float hitU, out float hitT)
        {
            var rayEnd = end.XZ + end.Heading * 150f;
            var min = Vector2.Min(end.XZ, rayEnd);
            var max = Vector2.Max(end.XZ, rayEnd);
            hit = default;
            hitRoad = null;
            hitSegment = 0;
            hitU = 0f;
            hitT = float.MaxValue;
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (i == end.RoadIndex || road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                if (road.isOrganicRiverBridge || road.isShoreAccess) continue;
                for (var j = 0; j + 1 < road.pointsXZ.Count; j++)
                {
                    var a = road.pointsXZ[j];
                    var b = road.pointsXZ[j + 1];
                    if (Mathf.Max(a.x, b.x) < min.x || Mathf.Min(a.x, b.x) > max.x ||
                        Mathf.Max(a.y, b.y) < min.y || Mathf.Min(a.y, b.y) > max.y) continue;
                    var t = SegmentHit(end.XZ, end.Heading, a, b, out var u, out var point);
                    if (t < 0f || t >= hitT) continue;
                    hit = point;
                    hitRoad = road;
                    hitSegment = j;
                    hitU = u;
                    hitT = t;
                }
            }
            return hitRoad != null;
        }

        private static float SegmentHit(Vector2 origin, Vector2 dir, Vector2 a, Vector2 b,
            out float u, out Vector2 point)
        {
            var segment = b - a;
            var denom = dir.x * segment.y - dir.y * segment.x;
            point = default;
            u = 0f;
            if (Mathf.Abs(denom) < 1e-6f) return -1f;
            var offset = a - origin;
            var t = (offset.x * segment.y - offset.y * segment.x) / denom;
            u = (offset.x * dir.y - offset.y * dir.x) / denom;
            if (t < 10f || t > 150f || u < 0f || u > 1f) return -1f;
            point = origin + dir * t;
            return t;
        }

        private static RoadPolyline NewStreetBridge(int k, FacingEnd end, StreetCrossing crossing, out float hitY)
        {
            hitY = 0f;
            var bridge = new RoadPolyline
            {
                id = 970000 + k, roadClass = RoadClass.Local, isOrganicRiverBridge = true,
                widthMeters = Mathf.Min(end.Road.widthMeters, crossing.Road.widthMeters),
                pointsXZ = new List<Vector2> { end.XZ, crossing.Split }
            };
            var ye = end.Road.profileY;
            var yh = crossing.Road.profileY;
            if (ye == null || yh == null || ye.Count != end.Road.pointsXZ.Count || yh.Count != crossing.Road.pointsXZ.Count)
                return bridge;
            hitY = ProfileAt(crossing.Road, crossing.Segment, crossing.U);
            var endY = ye[end.PointIndex];
            bridge.profileY = new List<float> { endY, crossing.Dry
                ? Mathf.Lerp(endY, hitY, Vector2.Distance(end.XZ, crossing.Split) / Vector2.Distance(end.XZ, crossing.Hit))
                : hitY };
            return bridge;
        }

        private static RoadPolyline NewDryStreet(int k, StreetCrossing crossing, RoadPolyline bridge, float hitY)
        {
            var street = new RoadPolyline
            {
                id = 975000 + k, roadClass = RoadClass.Local, isOrganicRiverBridge = false,
                widthMeters = bridge.widthMeters, pointsXZ = new List<Vector2> { crossing.Split, crossing.Hit }
            };
            if (bridge.profileY != null)
                street.profileY = new List<float> { bridge.profileY[1], hitY };
            return street;
        }

        private static float ProfileAt(RoadPolyline road, int segment, float u) =>
            Mathf.Lerp(road.profileY[segment], road.profileY[segment + 1], u);

        private static bool NearBridge(List<Vector2> bridgeMids, Vector2 mid)
        {
            foreach (var other in bridgeMids)
                if (Vector2.Distance(other, mid) < WaterBridgeSpacingMeters) return true;
            return false;
        }

        private static RoadPolyline NewBridge(int k, FacingEnd a, FacingEnd b)
        {
            var bridge = new RoadPolyline
            {
                id = 970000 + k, roadClass = RoadClass.Local, isOrganicRiverBridge = true,
                widthMeters = Mathf.Min(a.Road.widthMeters, b.Road.widthMeters),
                pointsXZ = new List<Vector2> { a.XZ, b.XZ }
            };
            var ya = a.Road.profileY;
            var yb = b.Road.profileY;
            if (ya != null && yb != null && ya.Count == a.Road.pointsXZ.Count && yb.Count == b.Road.pointsXZ.Count)
                bridge.profileY = new List<float> { ya[a.PointIndex], yb[b.PointIndex] };
            return bridge;
        }
    }
}
