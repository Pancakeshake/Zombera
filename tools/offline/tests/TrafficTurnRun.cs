// Offline measurement for the "cars turn smoother" brief: runs the real TrafficSimulation over the live
// road export and records heading-rate, pop, speed, join and lateral-cut statistics for each candidate
// rounding window. Reporting only; the entry point that writes the artifact is TrafficTurnReport.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    internal enum TurnKind
    {
        Straight = 0,
        Bend = 1,
        Junction = 2,
        SameRoadOr180 = 3
    }

    internal sealed partial class TurnMeasurement
    {
        private const int ClassCount = 3;
        private const int KindCount = 4;
        private const float WindowSeconds = 0.25f;
        private const float StoppedSpeed = 0.01f;

        private readonly TrafficLaneGraph _graph;
        private readonly IReadOnlyList<RoadPolyline> _roads;
        private readonly float _halfWindow;
        private readonly RoadSegmentIndex _roadIndex;
        private readonly List<float>[] _classRates = NewLists(ClassCount);
        private readonly List<float>[] _kindRates = NewLists(KindCount);
        private readonly float[] _maxCut = new float[ClassCount];
        private readonly float[] _worstBodyMargin = NewInfinities();
        private readonly float[] _worstSourceMargin = NewInfinities();
        private readonly float[] _classSpeedSum = new float[ClassCount];
        private readonly int[] _classSpeedCount = new int[ClassCount];
        private readonly int[] _cornerSamples = new int[ClassCount];
        private readonly int[] _onRoadSamples = new int[ClassCount];
        private readonly List<OffRoadPlace> _offRoad = new();
        private readonly List<EventDetail> _topEvents = new();
        private readonly Dictionary<int, byte> _eventState = new();

        public TurnMeasurement(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph, float halfWindow,
            float rate, float poseRate, string label)
        {
            _roads = roads;
            _graph = graph;
            _halfWindow = halfWindow;
            _roadIndex = new RoadSegmentIndex(roads);
            Rate = rate;
            PoseRate = poseRate;
            Label = label;
        }

        public string Label { get; }
        public float HalfWindow => _halfWindow;
        public float Rate { get; }
        public float PoseRate { get; }

        public long CarSamples;
        public long StoppedSamples;
        public long WaitingSamples;
        public long Joins;
        public long TickCount;
        public double StepMilliseconds;
        public int ActiveMin = int.MaxValue;
        public int ActiveMax;
        public long ActiveSum;
        public double SpeedSum;
        public int SharpestClass;
        public TurnKind SharpestKind;
        public float SharpestRate;
        public float SharpestSpeed;
        public float MaxStepHeadingRate;
        public float MaxPositionJump;
        public float MaxTangentJump;
        public float MaxStoppedPositionJump;
        public float MaxStoppedTangentJump;
        public float MaxJoinPositionJump;
        public float MaxJoinTangentJump;
        public float MaxParkPositionJump;
        public float MaxParkTangentJump;
        public float MaxPoseYawLag;
        public Vector3 MaxPoseYawLagAt;
        public int EventsAbove60;
        public int EventsAbove90;
        public int ReservationTimeouts;
        public int SpawnedTotal;
        public int TargetCount;
        public string RejectionSummary = "";

        public double MeanSpeed => CarSamples == 0 ? 0.0 : SpeedSum / CarSamples;
        public double StoppedFraction => CarSamples == 0 ? 0.0 : (double)StoppedSamples / CarSamples;
        public double WaitingFraction => CarSamples == 0 ? 0.0 : (double)WaitingSamples / CarSamples;
        public double JoinsPerMinute => TickCount == 0 ? 0.0 : Joins / (TickCount * TrafficTurnRun.Dt / 60.0);
        public double StepMicroseconds => TickCount == 0 ? 0.0 : StepMilliseconds * 1000.0 / TickCount;
        public double MeanActive => TickCount == 0 ? 0.0 : (double)ActiveSum / TickCount;

        public void Record(TrafficSimCar car, Pose previous, Pose current, float time)
        {
            var dt = time - previous.Time;
            if (dt <= 0.0001f) return;

            var stepAngle = AngleBetween(previous.Tangent, current.Tangent);
            var trace = TrafficTurnRun.TraceFor(car.Id);
            trace.Push(time, stepAngle);
            var windowRate = trace.WindowRate(time, dt);
            var classIndex = (int)_roads[_graph.Lanes[current.LaneId].RoadIndex].roadClass;
            var kind = Classify(current);
            _classRates[classIndex].Add(windowRate);
            _kindRates[(int)kind].Add(windowRate);

            var stepRate = stepAngle / dt;
            if (stepRate > MaxStepHeadingRate) MaxStepHeadingRate = stepRate;
            RecordMotion(previous, current, stepAngle);
            RecordCornerCut(car, classIndex, kind);
            RecordSharpest(classIndex, kind, windowRate, current.Speed);
            RecordPoseLag(current);
            RecordEvents(car.Id, windowRate, current, classIndex, kind);
        }

        /// <summary>Pose jump on the tick the car changes lane (a graph join or a U-turn completion).</summary>
        public void RecordJoinJump(in Pose previous, in Pose current)
        {
            if (current.LaneId == previous.LaneId) return;
            MaxJoinPositionJump = Mathf.Max(MaxJoinPositionJump,
                Vector3.Distance(previous.Position, current.Position));
            MaxJoinTangentJump = Mathf.Max(MaxJoinTangentJump,
                AngleBetween(previous.Tangent, current.Tangent));
        }

        /// <summary>Pose jump on the tick a directed car switches from driving to parked at the kerb.</summary>
        public void RecordParkJump(in Pose previous, in Pose current)
        {
            if (!current.Parked || previous.Parked) return;
            MaxParkPositionJump = Mathf.Max(MaxParkPositionJump,
                Vector3.Distance(previous.Position, current.Position));
            MaxParkTangentJump = Mathf.Max(MaxParkTangentJump,
                AngleBetween(previous.Tangent, current.Tangent));
        }

        public void RecordSampleCounts(TrafficSimCar car)        {
            CarSamples++;
            SpeedSum += car.Kinematics.Speed;
            if (_graph.IsValidLane(car.Kinematics.LaneId))
            {
                var classIndex = (int)_roads[_graph.Lanes[car.Kinematics.LaneId].RoadIndex].roadClass;
                _classSpeedSum[classIndex] += car.Kinematics.Speed;
                _classSpeedCount[classIndex]++;
            }

            if (car.Kinematics.Speed <= 0.001f) StoppedSamples++;
            if (car.State == TrafficMotionState.WaitingAtJunction) WaitingSamples++;
        }

        public void RecordTick(TrafficSimulation simulation)
        {
            TickCount++;
            var active = simulation.ActiveCount;
            ActiveSum += active;
            if (active < ActiveMin) ActiveMin = active;
            if (active > ActiveMax) ActiveMax = active;
        }

        private void RecordMotion(in Pose previous, in Pose current, float stepAngle)
        {
            var positionJump = Vector3.Distance(previous.Position, current.Position);
            if (positionJump > MaxPositionJump) MaxPositionJump = positionJump;
            if (stepAngle > MaxTangentJump) MaxTangentJump = stepAngle;
            if (current.Speed > StoppedSpeed) return;

            if (positionJump > MaxStoppedPositionJump) MaxStoppedPositionJump = positionJump;
            if (stepAngle > MaxStoppedTangentJump) MaxStoppedTangentJump = stepAngle;
        }

        private void RecordCornerCut(TrafficSimCar car, int classIndex, TurnKind kind)
        {
            if (_halfWindow <= 0f || kind == TurnKind.Straight) return;

            var lane = _graph.Lanes[car.Kinematics.LaneId];
            var cut = DistanceToLanePath(lane, car);
            if (cut > _maxCut[classIndex]) _maxCut[classIndex] = cut;

            var sourceRoad = _roads[lane.RoadIndex];
            var sourceMargin = sourceRoad.widthMeters * 0.5f -
                               (DistanceToRoad(sourceRoad, car.Position) + 1f);
            if (sourceMargin < _worstSourceMargin[classIndex])
                _worstSourceMargin[classIndex] = sourceMargin;

            var contact = _roadIndex.Nearest(car.Position);
            var roadMargin = contact.Found
                ? contact.HalfWidth - (contact.Distance + 1f)
                : float.MinValue;
            if (roadMargin < _worstBodyMargin[classIndex]) _worstBodyMargin[classIndex] = roadMargin;

            _cornerSamples[classIndex]++;
            if (roadMargin >= -0.05f) _onRoadSamples[classIndex]++;
            else RecordOffRoad(roadMargin, classIndex, contact, car.Position);
        }

        private void RecordSharpest(int classIndex, TurnKind kind, float windowRate, float speed)
        {
            if (windowRate <= SharpestRate) return;
            SharpestRate = windowRate;
            SharpestSpeed = speed;
            SharpestClass = classIndex;
            SharpestKind = kind;
        }

        private TurnKind Classify(in Pose current)
        {
            if (!_graph.IsValidLane(current.LaneId)) return TurnKind.Straight;

            var lane = _graph.Lanes[current.LaneId];
            var look = Mathf.Max(2f, _halfWindow + current.Speed * WindowSeconds + 1.5f);
            var kind = ClassifyJoinAhead(current, lane, look);
            kind = MaxKind(kind, ClassifyJoinBehind(current, lane, look));
            if (kind != TurnKind.Straight) return kind;
            return NearInteriorVertex(lane, current.DistanceAlong, look) ? TurnKind.Bend : TurnKind.Straight;
        }

        private TurnKind ClassifyJoinAhead(in Pose current, TrafficLane lane, float look)
        {
            if (!_graph.IsValidLane(current.NextLaneId)) return TurnKind.Straight;
            if (lane.Length - current.DistanceAlong > look) return TurnKind.Straight;
            return KindForJoin(lane, _graph.Lanes[current.NextLaneId]);
        }

        private TurnKind ClassifyJoinBehind(in Pose current, TrafficLane lane, float look)
        {
            if (!_graph.IsValidLane(current.PreviousLaneId) || current.PreviousLaneId == current.LaneId)
                return TurnKind.Straight;
            if (current.DistanceAlong > look) return TurnKind.Straight;
            return KindForJoin(_graph.Lanes[current.PreviousLaneId], lane);
        }

        private TurnKind KindForJoin(TrafficLane from, TrafficLane to)
        {
            var angle = Vector3.Angle(from.EndDirection, to.StartDirection);
            if (angle >= 150f || from.RoadIndex == to.RoadIndex) return TurnKind.SameRoadOr180;

            var nodeId = from.EndNodeId;
            if (nodeId >= 0 && nodeId < _graph.NodeCount && _graph.Nodes[nodeId].Degree >= 3)
                return TurnKind.Junction;
            return TurnKind.Bend;
        }

        private static TurnKind MaxKind(TurnKind left, TurnKind right) =>
            (int)left >= (int)right ? left : right;

        private static bool NearInteriorVertex(TrafficLane lane, float distanceAlong, float look)
        {
            var cumulative = lane.CumulativeDistances;
            for (var i = 1; i + 1 < cumulative.Length; i++)
            {
                if (Mathf.Abs(cumulative[i] - distanceAlong) <= look) return true;
            }

            return false;
        }

        private float DistanceToLanePath(TrafficLane lane, TrafficSimCar car)
        {
            var nearest = DistanceToPoints(lane.Points, car.Position);
            if (car.Kinematics.DistanceAlong <= lane.Length ||
                !_graph.IsValidLane(car.Kinematics.NextLaneId)) return nearest;

            var end = lane.SamplePosition(lane.Length);
            var start = _graph.Lanes[car.Kinematics.NextLaneId].SamplePosition(0f);
            return Mathf.Min(nearest, DistanceToSegment(car.Position, end, start));
        }

        private static float DistanceToRoad(RoadPolyline road, Vector3 position)
        {
            if (road?.pointsXZ == null || road.pointsXZ.Count < 2) return float.MaxValue;

            var nearest = float.MaxValue;
            for (var i = 0; i + 1 < road.pointsXZ.Count; i++)
            {
                var a = new Vector3(road.pointsXZ[i].x, 0f, road.pointsXZ[i].y);
                var b = new Vector3(road.pointsXZ[i + 1].x, 0f, road.pointsXZ[i + 1].y);
                var distance = DistanceToSegment(position, a, b);
                if (distance < nearest) nearest = distance;
            }

            return nearest;
        }

        private static float DistanceToPoints(Vector3[] points, Vector3 position)
        {
            var nearest = float.MaxValue;
            for (var i = 0; i + 1 < points.Length; i++)
            {
                var distance = DistanceToSegment(position, points[i], points[i + 1]);
                if (distance < nearest) nearest = distance;
            }

            return nearest == float.MaxValue ? 0f : nearest;
        }

        private static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            var abX = b.x - a.x;
            var abZ = b.z - a.z;
            var apX = point.x - a.x;
            var apZ = point.z - a.z;
            var lengthSq = abX * abX + abZ * abZ;
            var t = lengthSq > 0.000001f ? Mathf.Clamp01((apX * abX + apZ * abZ) / lengthSq) : 0f;
            var dx = point.x - (a.x + abX * t);
            var dz = point.z - (a.z + abZ * t);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public Stats ClassStats(int classIndex) => new(_classRates[classIndex]);
        public Stats KindStats(int kindIndex) => new(_kindRates[kindIndex]);

        public Stats AllStats()
        {
            var all = new List<float>(_kindRates[0].Count + _kindRates[1].Count + _kindRates[2].Count +
                                      _kindRates[3].Count);
            for (var i = 0; i < KindCount; i++) all.AddRange(_kindRates[i]);
            return new Stats(all);
        }

        public float MaxCut(int classIndex) => _maxCut[classIndex];
        public float WorstBodyMargin(int classIndex) => _worstBodyMargin[classIndex];
        public float WorstSourceMargin(int classIndex) => _worstSourceMargin[classIndex];
        public float ClassMeanSpeed(int classIndex) =>
            _classSpeedCount[classIndex] == 0 ? 0f : _classSpeedSum[classIndex] / _classSpeedCount[classIndex];
        public IReadOnlyList<OffRoadPlace> OffRoadPlaces => _offRoad;
        public IReadOnlyList<EventDetail> TopEvents => _topEvents;
        public int CornerSamples(int classIndex) => _cornerSamples[classIndex];
        public int OnRoadSamples(int classIndex) => _onRoadSamples[classIndex];

        private static float[] NewInfinities()
        {
            var values = new float[ClassCount];
            for (var i = 0; i < values.Length; i++) values[i] = float.MaxValue;
            return values;
        }

        private static List<float>[] NewLists(int count)
        {
            var lists = new List<float>[count];
            for (var i = 0; i < count; i++) lists[i] = new List<float>(4096);
            return lists;
        }

        private static float AngleBetween(Vector3 from, Vector3 to)
        {
            var a = new Vector3(from.x, 0f, from.z);
            var b = new Vector3(to.x, 0f, to.z);
            if (a.sqrMagnitude < 0.000001f || b.sqrMagnitude < 0.000001f) return 0f;
            return Mathf.Abs(Vector3.SignedAngle(a, b, Vector3.up));
        }
    }

    internal static class TrafficTurnRun
    {
        public const float Dt = 1f / 30f;
        private static readonly Dictionary<int, HeadingTrace> Traces = new();

        public static void Reset() => Traces.Clear();

        public static HeadingTrace TraceFor(int carId)
        {
            if (Traces.TryGetValue(carId, out var trace)) return trace;
            trace = new HeadingTrace();
            Traces[carId] = trace;
            return trace;
        }

        public static TurnMeasurement Measure(IReadOnlyList<RoadPolyline> roads, TrafficLaneGraph graph,
            float halfWindow, float rate, float poseRate, string label, int warmupTicks, int ticks,
            IReadOnlyList<TrafficPerson> people = null)
        {
            Reset();
            var settings = BuildSimulationSettings(halfWindow, rate, poseRate);
            if (people != null) settings.Motion.PeopleCorridorHalfWidthMeters = 1.5f;
            var simulation = new TrafficSimulation(graph, roads, settings, TrafficTurnReport.Seed);
            var focus = TrafficTurnReport.Focus(graph);
            var measurement = new TurnMeasurement(roads, graph, halfWindow, rate, poseRate, label);
            var stopwatch = new Stopwatch();

            for (var i = 0; i < warmupTicks; i++)
                simulation.Step(Dt, focus, false, Vector3.zero, 0f);

            var poses = new Dictionary<int, TurnMeasurement.Pose>();
            for (var tick = 0; tick < ticks; tick++)
            {
                var time = (tick + 1) * Dt;
                if (people != null) simulation.SetPeople(people);
                stopwatch.Start();
                simulation.Step(Dt, focus, false, Vector3.zero, 0f);
                stopwatch.Stop();

                measurement.RecordTick(simulation);
                SampleCars(simulation, poses, measurement, time);
            }

            measurement.StepMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
            measurement.ReservationTimeouts = simulation.ReservationTimeouts;
            measurement.SpawnedTotal = simulation.SpawnedTotal;
            measurement.TargetCount = simulation.TargetCount;
            measurement.RejectionSummary = simulation.Rejections.ToSummary();
            return measurement;
        }

        private static void SampleCars(TrafficSimulation simulation, Dictionary<int, TurnMeasurement.Pose> poses,
            TurnMeasurement measurement, float time)
        {
            for (var i = 0; i < simulation.Cars.Count; i++)
            {
                var car = simulation.Cars[i];
                TrafficRoundedPose.TrySampleAt(simulation.Graph, car.Kinematics,
                    car.Kinematics.DistanceAlong - measurement.HalfWindow, out var behind);
                TrafficRoundedPose.TrySampleAt(simulation.Graph, car.Kinematics,
                    car.Kinematics.DistanceAlong + measurement.HalfWindow, out var ahead);
                var chord = ahead - behind;
                var chordTangent = chord.sqrMagnitude > 0.000001f
                    ? chord.normalized
                    : car.Tangent;
                var current = new TurnMeasurement.Pose(car.Position, car.Tangent, car.Kinematics.Speed,
                    car.Kinematics.LaneId, car.Kinematics.NextLaneId, car.Kinematics.PreviousLaneId,
                    car.Kinematics.DistanceAlong, time, car.IsParked, behind, ahead, chordTangent);
                measurement.RecordSampleCounts(car);
                if (poses.TryGetValue(car.Id, out var previous))
                {
                    if (car.Kinematics.LaneId != previous.LaneId) measurement.Joins++;
                    measurement.Record(car, previous, current, time);
                    measurement.RecordJoinJump(previous, current);
                    measurement.RecordParkJump(previous, current);
                }

                poses[car.Id] = current;
            }
        }

        private static TrafficSimulationSettings BuildSimulationSettings(float halfWindow, float rate,
            float poseRate)
        {
            return new TrafficSimulationSettings
            {
                MaxActiveCars = TrafficTurnReport.CarCap,
                SpawnIntervalSeconds = 0.5f,
                SpawnRingInnerMeters = 20f,
                SpawnRingOuterMeters = 300f,
                DespawnSoftRadiusMeters = 100000f,
                DespawnHardRadiusMeters = 100000f,
                SpawnAttemptsPerInterval = 24,
                PrefabCount = 1,
                Motion = new TrafficMotionSettings
                {
                    CornerRoundingHalfWindowMeters = halfWindow,
                    MaxHeadingRateDegreesPerSecond = rate,
                    MaxPoseYawRateDegreesPerSecond = poseRate
                }
            };
        }
    }

    internal sealed class HeadingTrace
    {
        private const int Capacity = 12;
        private readonly float[] _times = new float[Capacity];
        private readonly float[] _deltas = new float[Capacity];
        private int _next;
        private int _count;

        public void Push(float time, float delta)
        {
            _times[_next] = time;
            _deltas[_next] = delta;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        public float WindowRate(float now, float dt)
        {
            var sum = 0f;
            var slots = 0;
            for (var i = 0; i < _count; i++)
            {
                if (_times[i] <= now - 0.25f) continue;
                sum += _deltas[i];
                slots++;
            }

            if (slots == 0) return 0f;
            return sum / Mathf.Max(dt, slots * dt);
        }
    }
}
