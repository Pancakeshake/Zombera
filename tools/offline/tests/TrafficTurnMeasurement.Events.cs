// Event accounting half of TurnMeasurement: pose lag, separate >60/>90 episodes and the worst-five event
// geometry. Split out only to keep every file under the project's 500-line rule.

using UnityEngine;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    internal sealed partial class TurnMeasurement
    {
        private void RecordPoseLag(in Pose current)
        {
            if (_halfWindow <= 0f) return;
            var lag = AngleBetween(current.ChordTangent, current.Tangent);
            if (lag <= MaxPoseYawLag) return;
            MaxPoseYawLag = lag;
            MaxPoseYawLagAt = current.Position;
        }

        private void RecordEvents(int carId, float windowRate, in Pose current, int classIndex,
            TurnKind kind)
        {
            _eventState.TryGetValue(carId, out var state);
            if (windowRate > 60f && (state & 1) == 0)
            {
                EventsAbove60++;
                state |= 1;
            }
            else if (windowRate <= 60f)
            {
                state &= 0xFE;
            }

            if (windowRate > 90f && (state & 2) == 0)
            {
                EventsAbove90++;
                state |= 2;
            }
            else if (windowRate <= 90f)
            {
                state &= 0xFD;
            }

            _eventState[carId] = state;
            if (windowRate > 20f) RecordTopEvent(current, windowRate, classIndex, kind);
        }

        private void RecordTopEvent(in Pose current, float windowRate, int classIndex, TurnKind kind)
        {
            if (_topEvents.Count >= 5 && windowRate <= _topEvents[_topEvents.Count - 1].Rate) return;
            var detail = DescribeGeometry(current, classIndex, kind, windowRate);
            var insert = _topEvents.Count;
            while (insert > 0 && _topEvents[insert - 1].Rate < windowRate) insert--;
            _topEvents.Insert(insert, detail);
            if (_topEvents.Count > 5) _topEvents.RemoveAt(5);
        }

        private EventDetail DescribeGeometry(in Pose current, int classIndex, TurnKind kind, float rate)
        {
            var lane = _graph.Lanes[current.LaneId];
            var angle = 0f;
            var fromLength = lane.Length;
            var toLength = lane.Length;
            var fromClass = _roads[lane.RoadIndex].roadClass;
            var toClass = fromClass;
            if (kind == TurnKind.Bend)
            {
                angle = InteriorAngle(lane, current.DistanceAlong);
            }
            else if (_graph.IsValidLane(current.NextLaneId))
            {
                var next = _graph.Lanes[current.NextLaneId];
                angle = Vector3.Angle(lane.EndDirection, next.StartDirection);
                toLength = next.Length;
                toClass = _roads[next.RoadIndex].roadClass;
            }
            else if (_graph.IsValidLane(current.PreviousLaneId))
            {
                var previous = _graph.Lanes[current.PreviousLaneId];
                angle = Vector3.Angle(previous.EndDirection, lane.StartDirection);
                fromLength = previous.Length;
                fromClass = _roads[previous.RoadIndex].roadClass;
            }

            return new EventDetail(rate, kind, classIndex, angle, fromLength, toLength, fromClass, toClass,
                current.Position);
        }

        private static float InteriorAngle(TrafficLane lane, float distanceAlong)
        {
            var points = lane.Points;
            var cumulative = lane.CumulativeDistances;
            var best = 0f;
            var bestDistance = float.MaxValue;
            for (var i = 1; i + 1 < points.Length; i++)
            {
                var distance = Mathf.Abs(cumulative[i] - distanceAlong);
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = Vector3.Angle(points[i] - points[i - 1], points[i + 1] - points[i]);
            }

            return best;
        }

        private void RecordOffRoad(float margin, int classIndex, in RoadContact contact, Vector3 position)
        {
            if (_offRoad.Count >= 5 && margin >= _offRoad[_offRoad.Count - 1].Margin) return;
            var place = new OffRoadPlace(margin, classIndex, position, contact.RoadClass);
            var insert = _offRoad.Count;
            while (insert > 0 && _offRoad[insert - 1].Margin > margin) insert--;
            _offRoad.Insert(insert, place);
            if (_offRoad.Count > 5) _offRoad.RemoveAt(5);
        }
    }
}
