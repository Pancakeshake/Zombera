#if UNITY_EDITOR
// LandscapingL3Probe.cs
// The ONE play-session probe for the landscaping slot: everything the offline lab cannot answer.
//
// WHY IT IS NOT AN EditorJobQueue JOB. Entering play mode reloads the script domain, which destroys a job's
// delegate. So the arm step only asks PlayTestHarness for a Boot play session (its own EditorJobQueue job),
// and this class picks the session up from SessionState in the new domain - the same pattern
// PlayTestRecorder uses. All measuring then happens on EditorApplication.update, across frames, with no
// MCP request in flight. Start() returns in milliseconds; it never runs a terrain write inline.
//
// BOUNDED AND IDEMPOTENT. A hard 2,000-frame cap and an abort flag (SessionState) stop the dig. Before the
// first write it persists the pre-edit heights/alphamap of the exact rect to artifacts/probes/
// landscaping-l3-baseline.json; every entry point - including a re-run after a crashed run - restores that
// file first. It never saves the scene and never calls AssetDatabase.SaveAssets.
//
// This file owns the state and the small helpers; the driver/tick lives in LandscapingL3Probe.Driver.cs so
// no single file crosses the 500-line ceiling in AGENTS.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Unity.Profiling;
using Zombera.Core;
using Zombera.Editor.PlayTest;
using Zombera.Landscaping;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Landscaping;

namespace Zombera.Editor.Landscaping
{
    /// <summary>Registered, budget-bounded play-session probe for the landscaping L3 slot.</summary>
    public static partial class LandscapingL3Probe
    {
        public const string ProbeName = "landscaping-l3";

        /// <summary>Hard ceiling on measured editor frames. The dig is paced to finish near 1,000.</summary>
        public const int FrameBudget = 2000;

        /// <summary>Pass criterion: every sampled sync must be seen by the collider within this many frames.</summary>
        public const int MaxColliderLagFrames = 2;

        /// <summary>Pass criterion: no frame may spend more than this on landscaping work.</summary>
        public const float MaxLandscapingFrameMs = 50f;

        // The commit-gate thresholds have ONE owner: LandscapeL3Verdicts in Core, so the editor probe and the
        // offline NUnit table cannot drift. These aliases keep the probe's public surface unchanged.
        /// <summary>Strict commit gate: p95 of the whole commit must be &lt;= 1 ms; never weakened.</summary>
        public const float MaxCommitP95Ms = LandscapeL3Verdicts.MaxCommitP95Ms;

        /// <summary>Owner decision: commit p95 &lt;= 3.0 ms is accepted ONLY when the commit is engine-bound.</summary>
        public const float EngineBoundCommitP95Ms = LandscapeL3Verdicts.EngineBoundCommitP95Ms;

        /// <summary>Owner decision: commit p50 &lt;= 1.0 ms is part of the engine-bound acceptance.</summary>
        public const float MaxCommitP50Ms = LandscapeL3Verdicts.MaxCommitP50Ms;

        /// <summary>Owner decision: otherMs p95 &lt;= 0.5 ms; above it the gate stays failed, with no loosening.</summary>
        public const float MaxCommitOtherP95Ms = LandscapeL3Verdicts.MaxCommitOtherP95Ms;

        /// <summary>Engine-bound means setHeightsDelayLodMs p95 &gt; 1 ms; the 3.0 ms acceptance holds only then.</summary>
        public const float EngineBoundSetHeightsP95Ms = LandscapeL3Verdicts.EngineBoundSetHeightsP95Ms;

        /// <summary>Pass criterion: p95 of SyncHeightmap.</summary>
        public const float MaxSyncP95Ms = 4f;

        /// <summary>20 x 20 m, 1 m deep, on the real 0.5 m layer lattice = 2 passes x 9 cells.</summary>
        public const float DigSideMeters = 20f;
        public const float DigDepthMeters = 1f;

        /// <summary>Four virtual workers, each finishing one unit per interval, so 18 units land in ~10-15 s.</summary>
        public const int WorkerCount = 4;
        public const float CommitIntervalSeconds = 2.5f;

        /// <summary>Post-join sampling window requested from PlayTestHarness; the dig needs ~15-20 s.</summary>
        public const int SettleSeconds = 35;

        internal const string StepBegin = "begin";
        internal const string StepBoard = "board";
        internal const string StepPump = "pump";
        internal const string StepDrain = "drain";
        internal const string StepCollider = "collider";
        internal const string StepSaveReload = "saveReload";
        internal const string StepNavMesh = "navmesh";
        internal const string StepRestore = "restore";

        private const string OptInKey = "Zombera.Landscaping.L3.OptIn";
        private const string AbortKey = "Zombera.Landscaping.L3.Abort";
        private const string ArmUtcKey = "Zombera.Landscaping.L3.ArmUtc";
        private const string BaselineFileName = "landscaping-l3-baseline.json";

        private const string SurfacePalettePath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/WorldSurfacePalette.asset";

        internal enum Phase
        {
            Idle,
            Dig,
            PostDig,
            SaveReload,
            NavMesh,
            Done
        }

        private static bool _hooked;
        private static bool _running;
        private static bool _finished;
        private static Phase _phase = Phase.Idle;
        private static string _error;

        // Which call the tick was in when something went wrong, and which named guard fired (if any).
        private static string _step;
        private static string _guard;
        private static string _errorPhase;
        private static string _errorStep;
        private static string _errorStack;

        private static int _frame;
        private static double _beginAtMs;
        private static double _waitingForTilesSince;

        // Resolved session objects.
        private static Terrain _terrain;
        private static TerrainData _data;
        private static TerrainCollider _terrainCollider;
        private static WorldSurfacePalette _palette;
        private static int _tileX;
        private static int _tileZ;
        private static string _fingerprint;
        private static Vector3 _player;
        private static Vector2 _spot;
        private static int _worldSeed;

        private static MeasuredSurface _surface;
        private static SingleTileSource _source;
        private static TerrainEditQueue _queue;
        private static LandscapeTileRegistry _registry;
        private static LandscapeJob _job;
        private static LandscapeWorkHandler _handler;
        private static RecordingMaterial _material;
        private static RecordingNoise _noise;
        private static RecordingXp _xp;
        private static NavRegionForwarder _nav;

        // A runtime the probe had to create for the save step; destroyed on every exit path.
        private static LandscapingRuntime _probeRuntime;
        private static bool _runtimeCreatedByProbe;
        private static string _runtimeSource = "none";
        private static int _runtimeInstancesAtSave;

        // Baseline, captured before the first write and persisted so a re-run can restore it.
        private static LandscapeBaseline _baseline;
        private static long _postHeightHash;
        private static long _postAlphaHash;
        private static int _postHeightSamples;
        private static int _postAlphaSamples;
        private static bool _heightHashEqual;
        private static bool _alphaHashEqual;
        private static bool _hashesEqual;

        // Measurement buffers and stats.
        private static readonly List<float> _commitMs = new(64);
        private static readonly List<float> _setHeightsMs = new(64);
        private static readonly List<float> _commitOtherMs = new(64);
        private static readonly List<float> _syncMs = new(64);
        private static readonly List<float> _paintMs = new(64);
        private static readonly List<FrameSample> _frames = new(FrameBudget);
        private static readonly double[] _nextCommitAt = new double[WorkerCount];
        private static readonly RaycastHit[] _rayHits = new RaycastHit[16];
        private static ColliderProbe _collider = new();
        private static ColliderDiag _colliderDiag = new();

        private static ProfilerRecorder _mainThreadRecorder;
        private static bool _recorderValid;

        private static int _commitsQueued;
        private static float _maxLandscapingFrameMs;
        private static float _sumLandscapingFrameMs;
        private static int _landscapingFrameCount;

        // Save/reload facts, filled by the SaveReload step.
        private static LandscapeSaveData _save;
        private static long _hashAfterDig;
        private static long _hashReverted;
        private static long _hashReapplied;
        private static float _reapplyMaxAbsDiffM;
        private static int _recordCount;
        private static int _payloadChars;
        private static int _reapplyWrites;
        private static int _reapplySyncs;

        // NavMesh facts, filled by the direct-call region-rebake step.
        private static NavMeshFacts _navFacts;

        private static int _completedUnits;
        private static int _passes;

        // ---------------------------------------------------------------- shared helpers

        private static double NowMs() => EditorApplication.timeSinceStartup * 1000d;

        private static string F(float value) => value.ToString("F2", CultureInfo.InvariantCulture);

        internal static string ArtifactDirectory() => WorldProbeRunner.ProbeDirectory;

        /// <summary>
        ///     Every LandscapingRuntime in the session, active or inactive. Called once at the start of the
        ///     save step and once at report time - never per frame (AGENTS.md section 4).
        /// </summary>
        private static int RuntimeInstanceCount() =>
            UnityEngine.Object.FindObjectsByType<LandscapingRuntime>(
                FindObjectsInactive.Include, FindObjectsSortMode.None).Length;

        /// <summary>Records the first guard to fire so the report can name the path that was defended.</summary>
        private static void NoteGuard(string name)
        {
            if (!string.IsNullOrEmpty(name) && string.IsNullOrEmpty(_guard))
                _guard = name;
        }

        /// <summary>Pulls a guard recorded by Core/World (they cannot see probe state) into the report.</summary>
        private static void CollectCoreGuard()
        {
            if (LandscapeGuards.Count > 0)
                NoteGuard(LandscapeGuards.Last);
        }

        /// <summary>Called from every catch in the driver: keeps the phase, sub-step and first 3 frames.</summary>
        private static void RecordFailure(Exception exception, string step)
        {
            if (exception == null)
                return;

            _errorPhase = _phase.ToString().ToLowerInvariant();
            _errorStep = step ?? _step ?? "<none>";
            _errorStack = FirstFrames(exception, 3);
        }

        private static string FirstFrames(Exception exception, int count)
        {
            var text = exception != null ? exception.ToString() : string.Empty;
            var lines = text.Split('\n');
            var frames = new List<string>(count);
            for (var i = 1; i < lines.Length && frames.Count < count; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0)
                    continue;
                frames.Add(line.StartsWith("at ", StringComparison.Ordinal) ? line : "at " + line);
            }

            return string.Join(" | ", frames);
        }
    }

    /// <summary>
    ///     Re-subscribes the probe after the play-mode domain reload. The opt-in flag lives in SessionState,
    ///     which is the only state that survives the reload.
    /// </summary>
    [InitializeOnLoad]
    internal static class LandscapingL3Bootstrap
    {
        static LandscapingL3Bootstrap() => LandscapingL3Probe.OnDomainReload();
    }
}
#endif
