// StreamingNavMeshTileService.SeamLinks.Plan.cs
// Pure planning half of the runtime seam links. It merges contiguous accepted edge stations into
// runs and splits a run into NavMeshLink segments no wider than the configured limit.
//
// Deliberately free of UnityEngine types: the callers do the sampling, this only decides where the
// links go, so the segment rules can be exercised by the offline test host without Unity.

using System;
using System.Collections.Generic;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        ///     One straight link segment along a shared tile edge. <see cref="StartAlong" /> and
        ///     <see cref="EndAlong" /> are positions along the edge in world X or Z, so the segment's
        ///     width is exactly the distance between its two stations and can never exceed the configured
        ///     maximum.
        /// </summary>
        public readonly struct SeamLinkSegment
        {
            public SeamLinkSegment(
                float startAlong,
                float endAlong,
                float startAY,
                float startBY,
                float endAY,
                float endBY)
            {
                StartAlong = startAlong;
                EndAlong = endAlong;
                StartAY = startAY;
                StartBY = startBY;
                EndAY = endAY;
                EndBY = endBY;
            }

            public float StartAlong { get; }
            public float EndAlong { get; }
            public float StartAY { get; }
            public float StartBY { get; }
            public float EndAY { get; }
            public float EndBY { get; }

            /// <summary>Segment length in metres, which becomes the link's width.</summary>
            public float Width => EndAlong - StartAlong;

            public float MidAlong => (StartAlong + EndAlong) * 0.5f;
            public float MidAY => (StartAY + EndAY) * 0.5f;
            public float MidBY => (StartBY + EndBY) * 0.5f;
        }

        /// <summary>
        ///     Incremental run/segment planner for one edge.
        /// </summary>
        /// <remarks>
        ///     A run is a contiguous sequence of accepted stations (station N followed by station N + 1).
        ///     A rejected station, a height rejection or a station-index gap closes the current run, so a
        ///     missing stretch of NavMesh never produces a link straight across it. A run longer than
        ///     <c>maxWidth</c> is emitted as consecutive segments that overlap at their end station, keeping
        ///     the coverage continuous while every segment stays within the width limit.
        /// </remarks>
        public sealed class SeamLinkRunPlanner
        {
            public readonly List<SeamLinkSegment> Segments = new(8);

            private bool _inRun;
            private int _segmentStartIndex;
            private int _lastIndex;
            private float _segmentStartAlong;
            private float _lastAlong;
            private float _segmentStartAY;
            private float _segmentStartBY;
            private float _lastAY;
            private float _lastBY;

            /// <summary>
            ///     Offers one station. Returns true when the station was accepted into the current run.
            ///     Segments produced by this call (a run break or a width split) are appended to
            ///     <see cref="Segments" />.
            /// </summary>
            public bool AddStation(
                int stationIndex,
                float along,
                bool sidesValid,
                float aY,
                float bY,
                float maxHeightDelta,
                float maxWidth)
            {
                if (!sidesValid || Math.Abs(aY - bY) > maxHeightDelta)
                {
                    FlushRun();
                    return false;
                }

                if (!_inRun || stationIndex != _lastIndex + 1)
                {
                    FlushRun();
                    StartRun(stationIndex, along, aY, bY);
                    return true;
                }

                if (along - _segmentStartAlong > maxWidth && _lastIndex > _segmentStartIndex)
                {
                    EmitSegment(
                        _segmentStartIndex, _segmentStartAlong, _segmentStartAY, _segmentStartBY,
                        _lastIndex, _lastAlong, _lastAY, _lastBY);

                    // The next segment starts where the emitted one ends, so no station is skipped.
                    _segmentStartIndex = _lastIndex;
                    _segmentStartAlong = _lastAlong;
                    _segmentStartAY = _lastAY;
                    _segmentStartBY = _lastBY;
                }

                _lastIndex = stationIndex;
                _lastAlong = along;
                _lastAY = aY;
                _lastBY = bY;
                return true;
            }

            /// <summary>Emits the final segment of the current run. Safe to call on an empty planner.</summary>
            public void Complete()
            {
                FlushRun();
            }

            public void Reset()
            {
                _inRun = false;
                _segmentStartIndex = 0;
                _lastIndex = 0;
                _segmentStartAlong = 0f;
                _lastAlong = 0f;
                _segmentStartAY = 0f;
                _segmentStartBY = 0f;
                _lastAY = 0f;
                _lastBY = 0f;
                Segments.Clear();
            }

            private void StartRun(int stationIndex, float along, float aY, float bY)
            {
                _inRun = true;
                _segmentStartIndex = stationIndex;
                _segmentStartAlong = along;
                _segmentStartAY = aY;
                _segmentStartBY = bY;
                _lastIndex = stationIndex;
                _lastAlong = along;
                _lastAY = aY;
                _lastBY = bY;
            }

            private void FlushRun()
            {
                if (_inRun && _lastIndex > _segmentStartIndex)
                {
                    EmitSegment(
                        _segmentStartIndex, _segmentStartAlong, _segmentStartAY, _segmentStartBY,
                        _lastIndex, _lastAlong, _lastAY, _lastBY);
                }

                _inRun = false;
            }

            private void EmitSegment(
                int startIndex,
                float startAlong,
                float startAY,
                float startBY,
                int endIndex,
                float endAlong,
                float endAY,
                float endBY)
            {
                if (endIndex <= startIndex || endAlong <= startAlong) return;

                Segments.Add(new SeamLinkSegment(startAlong, endAlong, startAY, startBY, endAY, endBY));
            }
        }
    }
}
