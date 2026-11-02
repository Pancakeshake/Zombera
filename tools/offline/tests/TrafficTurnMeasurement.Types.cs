// Data types for the turn measurement. Split from the measurement loop to keep the files under the
// project's 500-line rule.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.OfflineTests
{
    internal sealed partial class TurnMeasurement
    {
        internal readonly struct Pose
        {
            public Pose(Vector3 position, Vector3 tangent, float speed, int laneId, int nextLaneId,
                int previousLaneId, float distanceAlong, float time, bool parked, Vector3 behind,
                Vector3 ahead, Vector3 chordTangent)
            {
                Behind = behind;
                Ahead = ahead;
                ChordTangent = chordTangent;
                Position = position;
                Tangent = tangent;
                Speed = speed;
                LaneId = laneId;
                NextLaneId = nextLaneId;
                PreviousLaneId = previousLaneId;
                DistanceAlong = distanceAlong;
                Time = time;
                Parked = parked;
            }

            public Vector3 Position { get; }
            public Vector3 Tangent { get; }
            public float Speed { get; }
            public int LaneId { get; }
            public int NextLaneId { get; }
            public int PreviousLaneId { get; }
            public float DistanceAlong { get; }
            public float Time { get; }
            public bool Parked { get; }
            public Vector3 Behind { get; }
            public Vector3 Ahead { get; }

            /// <summary>Direction between the two rounded path samples, before the yaw ceiling.</summary>
            public Vector3 ChordTangent { get; }
        }

        internal readonly struct Stats
        {
            public Stats(List<float> values)
            {
                Count = values.Count;
                if (Count == 0)
                {
                    P50 = P95 = P99 = Max = float.NaN;
                    return;
                }

                values.Sort();
                P50 = Percentile(values, 0.50f);
                P95 = Percentile(values, 0.95f);
                P99 = Percentile(values, 0.99f);
                Max = values[values.Count - 1];
            }

            public int Count { get; }
            public float P50 { get; }
            public float P95 { get; }
            public float P99 { get; }
            public float Max { get; }

            private static float Percentile(List<float> sorted, float p)
            {
                var index = (int)Math.Ceiling(p * (sorted.Count - 1));
                if (index < 0) index = 0;
                if (index >= sorted.Count) index = sorted.Count - 1;
                return sorted[index];
            }
        }

        internal readonly struct OffRoadPlace
        {
            public OffRoadPlace(float margin, int classIndex, Vector3 position, RoadClass nearestClass)
            {
                Margin = margin;
                ClassIndex = classIndex;
                Position = position;
                NearestClass = nearestClass;
            }

            public float Margin { get; }
            public int ClassIndex { get; }
            public Vector3 Position { get; }
            public RoadClass NearestClass { get; }
        }

        internal readonly struct EventDetail
        {
            public EventDetail(float rate, TurnKind kind, int classIndex, float angle, float fromLength,
                float toLength, RoadClass fromClass, RoadClass toClass, Vector3 position)
            {
                Rate = rate;
                Kind = kind;
                ClassIndex = classIndex;
                Angle = angle;
                FromLength = fromLength;
                ToLength = toLength;
                FromClass = fromClass;
                ToClass = toClass;
                Position = position;
            }

            public float Rate { get; }
            public TurnKind Kind { get; }
            public int ClassIndex { get; }
            public float Angle { get; }
            public float FromLength { get; }
            public float ToLength { get; }
            public RoadClass FromClass { get; }
            public RoadClass ToClass { get; }
            public Vector3 Position { get; }
        }
    }
}
