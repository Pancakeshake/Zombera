#if UNITY_EDITOR
// LandscapingL3Probe.Driver.cs
// The play-session driver: the domain-reload hook, Begin(), the per-frame tick, and the crash attribution
// that makes the next slot readable. Every catch here logs the exception with a Unity stack trace and puts
// the phase, sub-step and the first three stack frames into the report - the r2 slot only had
// exception.Message, which is why its NRE was invisible.
//
// A sub-step string is set immediately before each call the tick makes (board|pump|drain|collider|
// saveReload|navmesh), so an exception can never be attributed to "somewhere in TickFrame".

using System;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Unity.Profiling;
using Zombera.Core;
using Zombera.Landscaping;
using Zombera.World;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        // ---------------------------------------------------------------- domain reload / driver

        /// <summary>Called by the [InitializeOnLoad] bootstrap in the new domain.</summary>
        internal static void OnDomainReload()
        {
            if (SessionState.GetBool(OptInKey, false))
                EnsureHooked();
        }

        private static void EnsureHooked()
        {
            if (_hooked)
                return;

            EditorApplication.update += DriverTick;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            _hooked = true;
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingPlayMode)
                return;

            if (_running && !_finished)
                Finish("play mode exiting", false);
        }

        private static void DriverTick()
        {
            if (!SessionState.GetBool(OptInKey, false))
            {
                if (_running && !_finished)
                    Finish("opt-in cleared", false);
                return;
            }

            if (SessionState.GetBool(AbortKey, false))
            {
                if (!_finished)
                    Finish("aborted by flag", true);
                return;
            }

            if (!EditorApplication.isPlaying)
            {
                if (_running && !_finished)
                {
                    Finish("play mode ended before the dig finished", false);
                    return;
                }

                if (!_finished && SecondsSinceArm() > 180d)
                    FailBeforeRun("play mode was never entered within 180 s of Start()");
                return;
            }

            if (!GameManager.HasInstance || GameManager.Instance.CurrentState != GameState.Playing)
                return;

            if (!_running && !HasSessionTiles())
            {
                if (_waitingForTilesSince <= 0d)
                    _waitingForTilesSince = NowMs();
                if (NowMs() - _waitingForTilesSince < 15000d)
                    return;
            }

            if (!_running)
            {
                try
                {
                    if (!Begin())
                        return;
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    RecordFailure(exception, StepBegin);
                    FailBeforeRun("Begin threw " + exception.GetType().Name + ": " + exception.Message +
                                  " (step=" + _errorStep + ")");
                    return;
                }
            }

            try
            {
                TickFrame();
            }
            catch (Exception exception)
            {
                // The r2 slot could only print exception.Message. Log the full trace AND keep the first
                // three frames in the artifact so the next slot can see the real call site.
                Debug.LogException(exception);
                CollectCoreGuard();
                RecordFailure(exception, _step);
                Finish("exception: " + exception.GetType().Name + ": " + exception.Message +
                       " (phase=" + _errorPhase + " step=" + _errorStep +
                       (string.IsNullOrEmpty(_guard) ? string.Empty : " guard=" + _guard) + ")", true);
            }
        }

        private static double SecondsSinceArm()
        {
            var text = SessionState.GetString(ArmUtcKey, string.Empty);
            if (!DateTime.TryParse(text, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var armed))
                return 0d;
            return (DateTime.UtcNow - armed).TotalSeconds;
        }

        /// <summary>
        ///     A catalog session exposes ContentReady tiles; an ADOPTED session exposes none, only the
        ///     standing terrains. Waiting on ContentReady alone skipped the shipped world entirely.
        /// </summary>
        private static bool HasSessionTiles() =>
            StreamedWorldMetrics.ContentReadyTiles > 0 || Terrain.activeTerrains.Length > 0;

        // ---------------------------------------------------------------- begin

        private static bool Begin()
        {
            _step = StepBegin;
            _error = null;
            _frame = 0;
            _waitingForTilesSince = 0d;
            _lastResolved = null;
            _lastSpot = null;
            _save = null;
            _navFacts = null;
            _baseline = null;
            _terrain = null;
            _data = null;
            _terrainCollider = null;
            _surface = null;
            _queue = null;
            _registry = null;
            _job = null;
            _handler = null;
            _phase = Phase.Dig;
            _beginAtMs = NowMs();
            _step = null;
            _guard = null;
            _errorPhase = null;
            _errorStep = null;
            _errorStack = null;
            _probeRuntime = null;
            _runtimeCreatedByProbe = false;
            _runtimeSource = "none";
            _runtimeInstancesAtSave = 0;
            LandscapeGuards.Reset();

            if (!ResolveSession(out var reason))
            {
                FailBeforeRun(reason);
                return false;
            }

            // A previous run's persisted baseline is restored BEFORE anything is measured, so this run -
            // and a re-run after a crash - always starts from the ground that existed before the first dig.
            if (!RestorePersistedBaseline(out reason))
            {
                FailBeforeRun(reason);
                return false;
            }

            if (!SelectSpot(out reason))
            {
                FailBeforeRun(reason);
                return false;
            }

            if (!BuildBoard(out reason))
            {
                FailBeforeRun(reason);
                return false;
            }

            if (!CaptureBaseline(out reason))
            {
                FailBeforeRun(reason);
                return false;
            }

            _running = true;
            _finished = false;

            var rec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            if (rec.Valid)
            {
                _mainThreadRecorder = rec;
                _recorderValid = true;
            }

            Debug.Log("[LandscapingL3] started tile=" + _tileX + "," + _tileZ +
                      " spot=" + F(_spot.x) + "," + F(_spot.y) +
                      " units=" + _job.UnitCount + " passes=" + _job.Plan.MaxLayers +
                      " frameBudget=" + FrameBudget);
            return true;
        }

        // ---------------------------------------------------------------- per-frame tick

        private static void TickFrame()
        {
            if (_finished)
                return;

            if (_frame >= FrameBudget)
            {
                Finish("frame budget exhausted (" + FrameBudget + ")", true);
                return;
            }

            _frame++;
            var landscapingMs = 0f;

            RequireTickObjects();

            if (_phase == Phase.Dig)
            {
                _step = StepBoard;
                landscapingMs += TickBoard();
                CollectCoreGuard();
                _completedUnits = _handler.DoneCount;
                if (_job.Completed || _handler.DoneCount >= _job.UnitCount)
                {
                    _phase = Phase.PostDig;
                    _collider.BeginSettleWindow(_frame);
                }
            }

            _step = StepPump;
            var pumpStart = NowMs();
            _queue.Pump(EditorApplication.timeSinceStartup);
            var pumpMs = (float)(NowMs() - pumpStart);
            landscapingMs += pumpMs;
            CollectCoreGuard();

            // The queue's wrapper recorded every write/sync; pull the new ones into the stats.
            _step = StepDrain;
            DrainSurfaceMeasurements();
            CollectCoreGuard();

            var probeStart = NowMs();
            _step = StepCollider;
            if (_phase == Phase.Dig || _phase == Phase.PostDig)
            {
                landscapingMs += MeasureCollider();
            }
            else
            {
                _lastSyncCount = _surface.SyncCount;
            }

            var probeMs = (float)(NowMs() - probeStart);
            RecordFrame(landscapingMs, pumpMs, probeMs);

            if (_phase == Phase.PostDig && _collider.SettledOrTimedOut(_frame))
            {
                _phase = Phase.SaveReload;
                _step = StepSaveReload;
                if (!RunSaveReload())
                {
                    Finish("save/reload step failed: " + _error, true);
                    return;
                }

                _phase = Phase.NavMesh;
                _step = StepNavMesh;
                _navFacts = NavMeshBegin();
                if (_navFacts != null && _navFacts.done)
                {
                    _phase = Phase.Done;
                    Finish("completed", false);
                }

                return;
            }

            if (_phase == Phase.NavMesh)
            {
                _step = StepNavMesh;
                NavMeshTick();
                if (_navFacts != null && _navFacts.done)
                {
                    _phase = Phase.Done;
                    Finish("completed", false);
                }
            }
        }

        /// <summary>
        ///     A null here would be an NRE a few lines later with no clue which object was missing. Name the
        ///     guard, then throw a descriptive exception: the catch reports step + guard + stack.
        /// </summary>
        private static void RequireTickObjects()
        {
            var missing = _handler == null ? "handler"
                : _queue == null ? "queue"
                : _surface == null ? "surface"
                : _job == null ? "job"
                : _terrain == null ? "terrain"
                : _data == null ? "terrainData"
                : null;
            if (missing == null)
                return;

            NoteGuard(missing + "-null");
            throw new InvalidOperationException("landscaping probe tick object '" + missing +
                                                "' is null (phase=" + _phase + ")");
        }

        /// <summary>Ticks the four virtual workers when their interval is due. Returns the tick cost.</summary>
        private static float TickBoard()
        {
            var start = NowMs();
            var now = EditorApplication.timeSinceStartup;
            var committedThisFrame = 0;
            for (var i = 0; i < WorkerCount; i++)
            {
                if (now < _nextCommitAt[i])
                    continue;

                _nextCommitAt[i] = now + CommitIntervalSeconds;
                var before = _handler.UnitCommitCount;
                // dtWork is deliberately large: the interval, not the work rate, is the pacing knob.
                _handler.Tick(i + 1, 1e6f, 0f, 0f, 0f);
                if (_handler.UnitCommitCount != before)
                    committedThisFrame++;
            }

            _commitsQueued += committedThisFrame;
            return (float)(NowMs() - start);
        }

        private static void DrainSurfaceMeasurements()
        {
            _surface.Drain(_commitMs, _syncMs, _paintMs, _setHeightsMs, _commitOtherMs);
        }

        private static void RecordFrame(float landscapingMs, float pumpMs, float probeMs)
        {
            if (_frame < 3)
                return;

            var frameMs = Time.unscaledDeltaTime * 1000f;
            var mainMs = -1f;
            if (_recorderValid && _mainThreadRecorder.Valid)
            {
                var ns = _mainThreadRecorder.LastValue;
                if (ns > 0)
                    mainMs = (float)(ns / 1e6);
            }

            _frames.Add(new FrameSample
            {
                frame = _frame,
                frameMs = frameMs,
                mainThreadMs = mainMs,
                landscapingMs = landscapingMs,
                pumpMs = pumpMs,
                probeMs = probeMs,
                commitsQueued = _commitsQueued
            });

            if (landscapingMs > _maxLandscapingFrameMs)
                _maxLandscapingFrameMs = landscapingMs;
            _sumLandscapingFrameMs += landscapingMs;
            _landscapingFrameCount++;
        }
    }
}
#endif
