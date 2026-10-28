using System.Collections.Generic;
using UnityEngine;
using Zombera.Debugging;
using Zombera.World.Roads;

namespace Zombera.World.Traffic
{
    // Lane-graph lifecycle: one shared road source, an off-thread build per polyline version, and a
    // main-thread swap only when the worker has finished.
    public sealed partial class TrafficSystem
    {
        private BackgroundGraphBuild<TrafficGraphBuildResult> _graphBuild;
        private int _failedBuildVersion = int.MinValue;

        /// <summary>
        ///     True once a non-empty lane graph and its simulation are ready. The shared
        ///     <see cref="CityRoadSource" /> owns the source resolution, so this method no longer searches
        ///     the scene itself or insists on a non-empty <c>RoadGameplayService.RoadGraph</c> (the runtime
        ///     EasyRoads bridge wipes that graph to zero segments, which used to strand traffic with no log).
        /// </summary>
        private bool TryEnsureGraph()
        {
            if (!_roadSource.TryGetPolylines(out var polylines, out var version))
            {
                LogWaitReasonOnce(_roadSource.WaitReason);
                return false;
            }

            if (_graph != null && version == _graphVersion) return !_graph.IsEmpty;

            if (_graphBuild == null) _graphBuild = CreateGraphBuild();

            if (_graphBuild.HasPendingResult)
            {
                TrafficGraphBuildResult built;
                int builtVersion;
                using (PerfTrace.Measure("Traffic: publish lane-graph build", this, log: false))
                {
                    if (!_graphBuild.TryPublish(out built, out builtVersion))
                    {
                        LogWaitReasonOnce(CityRoadWaitReason.Building);
                        return false;
                    }
                }

                if (_graphBuild.Error != null)
                {
                    _failedBuildVersion = builtVersion;
                    Debug.LogWarning($"[TrafficSystem] lane graph build failed: {_graphBuild.Error.Message}.", this);
                    return false;
                }

                if (builtVersion == version)
                {
                    AdoptGraph(built, polylines, version);
                    return _graph != null && !_graph.IsEmpty && _simulation != null;
                }

                // The source changed while the worker was building; drop that result and build again.
            }

            if (_graphBuild.IsRunning)
            {
                LogWaitReasonOnce(CityRoadWaitReason.Building);
                return false;
            }

            if (version == _failedBuildVersion)
            {
                LogWaitReasonOnce(CityRoadWaitReason.Building);
                return false;
            }

            // Tear the old graph down only when its replacement is actually about to start, so a failed
            // or superseded build never leaves traffic with no graph.
            _simulation?.Reset();
            ReturnAllCars();
            _simulation = null;
            _graph = null;
            _polylines = polylines;

            if (!_graphBuild.Start(polylines, version))
            {
                LogWaitReasonOnce(CityRoadWaitReason.Building);
                return false;
            }

            LogWaitReasonOnce(CityRoadWaitReason.Building);
            return false;
        }

        private BackgroundGraphBuild<TrafficGraphBuildResult> CreateGraphBuild()
        {
            // Capture the serialized flag here, not inside the worker: the task must not read a
            // MonoBehaviour field. The worker builds the spawn index too, so no O(lanes x segments) grid
            // runs on the frame that adopts the graph.
            var leftHand = leftHandTraffic;
            return new BackgroundGraphBuild<TrafficGraphBuildResult>(roads => TrafficGraphBuildResult.Build(
                roads, new TrafficLaneGraphSettings { LeftHandTraffic = leftHand }));
        }

        /// <summary>Logs the shared source's reason once per change, so a stuck system always names its blocker.</summary>
        private void LogWaitReasonOnce(CityRoadWaitReason reason)
        {
            if (reason == _lastWaitReason) return;

            _lastWaitReason = reason;
            Debug.Log($"[TrafficSystem] waiting: {reason}.", this);
        }

        /// <summary>
        ///     Main-thread publication of a finished worker build: swaps the graph, creates the pure
        ///     simulation over the worker-built spawn index and logs the background build time. Nothing here
        ///     runs inside the task, and nothing here is O(cars) or O(lanes) any more.
        /// </summary>
        private void AdoptGraph(TrafficGraphBuildResult built, IReadOnlyList<RoadPolyline> polylines, int version)
        {
            using (PerfTrace.Measure("Traffic: adopt lane graph", this, log: false))
            {
                _graph = built != null ? built.Graph : null;
                _polylines = polylines;
                _graphVersion = version;
            }

            if (_graph == null || _graph.IsEmpty)
            {
                if (!_loggedNoLanes)
                {
                    _loggedNoLanes = true;
                    Debug.Log("[TrafficSystem] Road polylines produced no vehicle lanes - traffic stays idle.", this);
                }

                return;
            }

            var seed = System.Environment.TickCount ^ GetInstanceID();
            using (PerfTrace.Measure("Traffic: adopt simulation", this, log: false))
            {
                _simulation = TrafficAdoption.CreateSimulation(built, _polylines, BuildSimulationSettings(), seed);
                if (_simulation != null) _simulation.DesiredCount = _desiredCount;
            }

            // The frame that adopts the graph never runs a spawn tick: the first tick (and the prefab
            // instantiation a spawn triggers) waits for the next frame.
            _adoptFrame = Time.frameCount;

            if (_started) return;

            _started = true;
            _readySince = Time.unscaledTime;
            Debug.Log($"[TrafficSystem] started: lanes={_graph.LaneCount} junctions={_graph.NodeCount} " +
                      $"build={_graphBuild.BuildMilliseconds:F1} ms (off-thread) " +
                      $"spawnIndexCells={_simulation?.SpawnIndexCellCount ?? 0}.", this);
        }
    }
}
