using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Runs one pure road-graph build on a worker thread and publishes its result exactly once on the
    ///     main thread. The 1,013 ms live lane-graph build (and the sidewalk build beside it) used to block
    ///     the frame that discovered the road source; with this job the frame only starts the task, and
    ///     later frames pay a completed-task check until <see cref="TryPublish" /> swaps the graph in.
    /// </summary>
    /// <remarks>
    ///     THREAD SAFETY, by inspection. <see cref="Start" /> deep-copies the polyline list and every
    ///     point list on the calling (main) thread, so the task never reads an object the builder can
    ///     mutate afterwards. The build function is the pure <c>TrafficLaneGraphBuilder</c> /
    ///     <c>SidewalkGraphBuilder</c> path: no GameObject, Transform, scene, Resources, Time or other
    ///     Unity object API is touched — only <c>Vector2</c>/<c>Vector3</c>/<c>Mathf</c> value math. The
    ///     result is stored in a local <see cref="Outcome" /> and only read after the task reports
    ///     completed; <see cref="TryPublish" /> flips <c>_published</c> before returning, so a second call
    ///     cannot publish again. Exceptions are caught inside the task and surfaced as
    ///     <see cref="Error" /> instead of faulting an unobserved Task.
    /// </remarks>
    public sealed class BackgroundGraphBuild<T> where T : class
    {
        private readonly Func<RoadPolyline[], T> _build;
        private Task<Outcome> _task;
        private int _requestedVersion = -1;
        private bool _published = true;

        public BackgroundGraphBuild(Func<RoadPolyline[], T> build)
        {
            _build = build ?? throw new ArgumentNullException(nameof(build));
        }

        /// <summary>True while the worker is still building.</summary>
        public bool IsRunning => _task != null && !_task.IsCompleted;

        /// <summary>True when a finished build is waiting to be published on the main thread.</summary>
        public bool HasPendingResult => _task != null && _task.IsCompleted && !_published;

        /// <summary>Version of the polyline set the current/last build was started from.</summary>
        public int RequestedVersion => _requestedVersion;

        /// <summary>Background wall time of the last published build, milliseconds.</summary>
        public double BuildMilliseconds { get; private set; }

        /// <summary>The exception the worker caught, or null. Set when <see cref="TryPublish" /> returns true.</summary>
        public Exception Error { get; private set; }

        /// <summary>
        ///     Copies the input and starts the build. False when a build is already running or an
        ///     unpublished result is still waiting; the caller must publish or wait first.
        /// </summary>
        public bool Start(IReadOnlyList<RoadPolyline> polylines, int version)
        {
            if (IsRunning) return false;
            if (_task != null && !_published) return false;

            var snapshot = Snapshot(polylines);
            _requestedVersion = version;
            _published = false;
            BuildMilliseconds = 0;
            Error = null;
            _task = Task.Run(() => Run(snapshot, version));
            return true;
        }

        /// <summary>
        ///     Main-thread publication. Returns true exactly once per started build; then
        ///     <paramref name="graph" /> is the built graph (null on error, with <see cref="Error" /> set) and
        ///     <paramref name="version" /> is the polyline version it was built from.
        /// </summary>
        public bool TryPublish(out T graph, out int version)
        {
            graph = null;
            version = _requestedVersion;
            if (_task == null || !_task.IsCompleted || _published) return false;

            _published = true;
            var outcome = _task.Result;
            BuildMilliseconds = outcome.Milliseconds;
            Error = outcome.Error;
            graph = outcome.Graph;
            version = outcome.Version;
            return true;
        }

        private Outcome Run(RoadPolyline[] snapshot, int version)
        {
            var watch = Stopwatch.StartNew();
            try
            {
                var graph = _build(snapshot);
                watch.Stop();
                return new Outcome(graph, version, watch.Elapsed.TotalMilliseconds, null);
            }
            catch (Exception exception)
            {
                watch.Stop();
                return new Outcome(null, version, watch.Elapsed.TotalMilliseconds, exception);
            }
        }

        /// <summary>Deep copy: the task owns its input, so the builder may replace or mutate its cache.</summary>
        private static RoadPolyline[] Snapshot(IReadOnlyList<RoadPolyline> polylines)
        {
            if (polylines == null || polylines.Count == 0) return Array.Empty<RoadPolyline>();

            var copy = new RoadPolyline[polylines.Count];
            for (var i = 0; i < polylines.Count; i++)
            {
                var source = polylines[i];
                if (source == null) continue;

                var points = source.pointsXZ;
                copy[i] = new RoadPolyline
                {
                    id = source.id,
                    roadClass = source.roadClass,
                    widthMeters = source.widthMeters,
                    preserveWorldPath = source.preserveWorldPath,
                    curvedMarkers = source.curvedMarkers,
                    isRegionalConnector = source.isRegionalConnector,
                    isDirtTrack = source.isDirtTrack,
                    pointsXZ = points == null ? new List<UnityEngine.Vector2>() : new List<UnityEngine.Vector2>(points)
                };
            }

            return copy;
        }

        private readonly struct Outcome
        {
            public Outcome(T graph, int version, double milliseconds, Exception error)
            {
                Graph = graph;
                Version = version;
                Milliseconds = milliseconds;
                Error = error;
            }

            public T Graph { get; }
            public int Version { get; }
            public double Milliseconds { get; }
            public Exception Error { get; }
        }
    }
}
