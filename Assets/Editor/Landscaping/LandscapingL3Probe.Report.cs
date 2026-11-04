#if UNITY_EDITOR
// LandscapingL3Probe.Report.cs
// The artifact: artifacts/probes/landscaping-l3.json plus the .txt summary the Unity Queue reads. The
// standard probe directory is WorldProbeRunner.ProbeDirectory ("artifacts/probes"), not a private folder.
// Every PASS/FAIL line is computed here from the samples, so the summary cannot claim more than was measured.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;
using Zombera.Editor.PlayTest;
using Zombera.Landscaping;
using Zombera.World.Landscaping;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        [Serializable]
        private sealed class LandscapingL3Report
        {
            public string probe;
            public string generatedUtc;
            public string unityVersion;
            public string runId;
            public string runDirectory;
            public string outcome;
            public string error;
            public string errorPhase;
            public string errorStep;
            public string errorStack;
            public string guard;
            public int guardCount;
            public bool complete;
            public bool isPlaying;
            public int frameBudget;
            public int frames;
            public int unitCount;
            public int completedUnits;
            public int passes;
            public int workerCount;
            public float digMs;
            public bool frameCapHit;
            public string tile;
            public string player;
            public string spot;
            public SessionInfo session = new();
            public SpotInfo spotFacts = new();
            public Distribution commits;
            public Distribution commitSetHeights;
            public Distribution commitOther;
            public CommitGateInfo commitGate = new();
            /// <summary>True when the Profiler is live AND deep profiling is on; timing lines are inflated then.</summary>
            public bool deepProfile;
            public Distribution syncs;
            public Distribution paints;
            public Distribution landscapingFrames;
            public Distribution mainThreadFrames;
            public Distribution frameMs;
            public int commitsQueued;
            public int colliderSamples;
            public int colliderResolved;
            public int colliderTimeouts;
            public int colliderMaxLagFrames;
            public float colliderMaxLagMs;
            public ColliderDiagInfo colliderDiag = new();
            public float maxLandscapingFrameMs;
            public float meanLandscapingFrameMs;
            public AlphaInfo alphamap = new();
            public SaveInfo save = new();
            public NavInfo navmesh = new();
            public HashInfo hashes = new();
            public string restore;
            public int runtimeInstancesInPlay;
            public int runtimeInstancesAtSave;
            public List<string> passLines = new();
            public List<string> notes = new();
        }

        private static void WriteReport(bool success, string outcome, string restore)
        {
            var report = new LandscapingL3Report
            {
                probe = ProbeName,
                generatedUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                unityVersion = Application.unityVersion,
                runId = SessionState.GetString(PlayTestHarness.RunIdKey, string.Empty),
                outcome = outcome,
                error = _error ?? string.Empty,
                errorPhase = _errorPhase ?? string.Empty,
                errorStep = _errorStep ?? string.Empty,
                errorStack = _errorStack ?? string.Empty,
                guard = _guard ?? string.Empty,
                guardCount = LandscapeGuards.Count,
                complete = success && _phase == Phase.Done,
                isPlaying = Application.isPlaying,
                frameBudget = FrameBudget,
                frames = _frame,
                unitCount = _job != null ? _job.UnitCount : 0,
                completedUnits = _completedUnits,
                passes = _passes,
                workerCount = WorkerCount,
                digMs = _beginAtMs > 0d ? (float)(NowMs() - _beginAtMs) : 0f,
                frameCapHit = _frame >= FrameBudget,
                deepProfile = DeepProfilingActive(),
                restore = restore
            };

            FillSession(report);
            FillMeasurements(report);
            FillPassLines(report, success);
            FillNotes(report);

            var dir = ArtifactDirectory();
            Directory.CreateDirectory(dir);
            var jsonPath = Path.Combine(dir, ProbeName + ".json");
            var txtPath = Path.Combine(dir, ProbeName + ".txt");
            try
            {
                File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true),
                    new UTF8Encoding(false));
                File.WriteAllText(txtPath, FormatSummary(report), new UTF8Encoding(false));
                WriteFramesCsv(dir);
                Debug.Log("[LandscapingL3] wrote " + jsonPath + " and " + txtPath);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                RecordFailure(exception, StepRestore);
                Debug.LogError("[LandscapingL3] could not write artifacts: " + exception);
            }
        }

        private static void FillSession(LandscapingL3Report report)
        {
            if (_lastResolved != null)
            {
                report.session = new SessionInfo
                {
                    tileX = _tileX,
                    tileZ = _tileZ,
                    playerSource = _lastResolved.playerSource,
                    playerX = _player.x,
                    playerY = _player.y,
                    playerZ = _player.z,
                    contentReadyTiles = _lastResolved.tileCount,
                    triggerPath = _lastResolved.triggerPath,
                    worldOriginX = _lastResolved.worldOriginX,
                    worldOriginZ = _lastResolved.worldOriginZ,
                    tilesPerSide = _lastResolved.tilesPerSide,
                    tileSizeMeters = _lastResolved.tileSizeMeters,
                    playerToTileM = _lastResolved.distanceM,
                    terrainX = _lastResolved.terrainPosition.x,
                    terrainY = _lastResolved.terrainPosition.y,
                    terrainZ = _lastResolved.terrainPosition.z,
                    terrainSizeX = _lastResolved.terrainSize.x,
                    terrainSizeY = _lastResolved.terrainSize.y,
                    terrainSizeZ = _lastResolved.terrainSize.z,
                    heightmapResolution = _lastResolved.heightmapResolution,
                    alphamapResolution = _lastResolved.alphamapResolution,
                    alphamapLayers = _lastResolved.alphamapLayers,
                    treeInstances = _lastResolved.treeCount,
                    worldSeed = _worldSeed,
                    fingerprint = _fingerprint ?? string.Empty,
                    palettePath = _lastResolved.palettePath,
                    paletteDirtIndex = _lastResolved.paletteDirtIndex,
                    defaultDirtLayer = _lastResolved.defaultDirtLayer
                };
            }

            if (_lastSpot != null)
            {
                report.spotFacts = new SpotInfo
                {
                    x = _lastSpot.x,
                    z = _lastSpot.z,
                    candidates = _lastSpot.candidateCount,
                    evaluated = _lastSpot.evaluatedCount,
                    strictPass = _lastSpot.strictPass,
                    slopeDeg = _lastSpot.slopeDeg,
                    roadDistanceM = _lastSpot.roadDistanceM,
                    heightM = _lastSpot.heightM,
                    roadSamples = _lastSpot.roadSampleCount,
                    roadMeshes = _lastSpot.roadMeshCount,
                    namedAreas = _lastSpot.namedAreaCount
                };
            }

            report.tile = _tileX + "," + _tileZ;
            report.player = F(_player.x) + "," + F(_player.y) + "," + F(_player.z);
            report.spot = _spot == Vector2.zero ? "<none>" : F(_spot.x) + "," + F(_spot.y);
            if (!string.IsNullOrEmpty(report.runId))
                report.runDirectory = Path.Combine(
                    Path.Combine(Path.GetDirectoryName(ArtifactDirectory()) ?? "artifacts", "playtest"),
                    report.runId);
        }

        private static void FillMeasurements(LandscapingL3Report report)
        {
            report.commits = Stats(_commitMs);
            report.commitSetHeights = Stats(_setHeightsMs);
            report.commitOther = Stats(_commitOtherMs);
            report.syncs = Stats(_syncMs);
            report.paints = Stats(_paintMs);
            report.commitsQueued = _commitsQueued;
            report.maxLandscapingFrameMs = _maxLandscapingFrameMs;
            report.meanLandscapingFrameMs = _landscapingFrameCount > 0
                ? _sumLandscapingFrameMs / _landscapingFrameCount
                : 0f;

            report.landscapingFrames = StatsFrames(false);
            report.mainThreadFrames = StatsFrames(true);
            report.frameMs = StatsFrameDelta();

            report.colliderSamples = _collider.Samples;
            report.colliderResolved = _collider.Resolved;
            report.colliderTimeouts = _collider.Timeouts;
            report.colliderMaxLagFrames = _collider.MaxLagFrames;
            report.colliderMaxLagMs = _collider.MaxLagMs;
            report.colliderDiag = new ColliderDiagInfo
            {
                timeouts = _colliderDiag.timeouts,
                terrainColliderMisses = _colliderDiag.terrainColliderMisses,
                oldMethodHit = _colliderDiag.oldMethodHit ?? string.Empty,
                oldMethodLayer = _colliderDiag.oldMethodLayer,
                oldMethodY = Finite(_colliderDiag.oldMethodY),
                terrainColliderY = Finite(_colliderDiag.terrainColliderY),
                expectedY = Finite(_colliderDiag.expectedY),
                oldDeltaM = Finite(_colliderDiag.oldDeltaM),
                terrainDeltaM = Finite(_colliderDiag.terrainDeltaM)
            };

            var layers = _data != null ? _data.alphamapLayers : 0;
            var paletteDirt = _lastResolved != null ? _lastResolved.paletteDirtIndex : -1;
            var dirt = paletteDirt >= 0 ? paletteDirt : TerrainTileSurface.DefaultDirtLayer;
            report.alphamap = new AlphaInfo
            {
                layers = layers,
                resolution = _data != null ? _data.alphamapResolution : 0,
                defaultDirtLayer = TerrainTileSurface.DefaultDirtLayer,
                paletteDirtIndex = paletteDirt,
                canPaintDirt = _surface != null && _surface.CanPaintDirt,
                dirtResolves = layers > 0 && dirt >= 0 && dirt < layers,
                resolvedBy = paletteDirt >= 0 ? "palette" : "default",
                paintCallsDuringDig = _paintMs.Count
            };

            report.save = new SaveInfo
            {
                records = _recordCount,
                payloadChars = _payloadChars,
                hashAfterDig = _hashAfterDig,
                hashAfterDigMm = _hashAfterDigMm,
                hashReverted = _hashReverted,
                hashReapplied = _hashReapplied,
                hashReappliedMm = _hashReappliedMm,
                rawHashEqual = _rawHashEqual,
                millimetreHashEqual = _mmHashEqual,
                maxAbsDiffM = _reapplyMaxAbsDiffM,
                revertedToBaseline = _revertedToBaseline,
                reapplyWrites = _reapplyWrites,
                reapplySyncs = _reapplySyncs,
                runtimeAdoptedReapply = _runtimeAdoptedReapply,
                runtimeReapplyTiles = _runtimeReapplyTiles,
                postRestoreRebakeRequests = _postRestoreRebakeRequests,
                runtimeReapplyMaxAbsDiffM = _runtimeReapplyMaxAbsDiffM,
                runtimeReapplyEqual = _runtimeReapplyEqual,
                runtimeReapplyError = _runtimeReapplyError ?? string.Empty,
                runtimeCreatedByProbe = _runtimeCreatedByProbe,
                runtimeSource = _runtimeSource ?? "none"
            };

            var nav = _navFacts ?? CreateFacts();
            var navStatus = nav.status ?? string.Empty;
            if (!nav.requested && navStatus.Length == 0)
                navStatus = nav.apiPresent ? "not reached (step not run)" : "skipped (API absent)";
            report.navmesh = new NavInfo
            {
                apiPresent = nav.apiPresent,
                servicePresent = nav.servicePresent,
                serviceAssembly = nav.serviceAssembly ?? string.Empty,
                apiSignature = nav.apiSignature ?? string.Empty,
                status = navStatus,
                serviceType = nav.serviceType ?? string.Empty,
                eventSignature = nav.eventSignature ?? string.Empty,
                digRebakeRequests = nav.digRebakeRequests,
                requested = nav.requested,
                rebakeCompleted = nav.rebakeCompleted,
                latencyMs = nav.latencyMs,
                sampleComplete = nav.sampleComplete,
                sampleHeight = nav.sampleHeight,
                terrainHeight = nav.terrainHeight,
                sampleDeltaM = nav.sampleDeltaM,
                pathStatus = nav.pathStatus ?? string.Empty
            };

            report.hashes = new HashInfo
            {
                terrainName = _baseline != null
                    ? _baseline.terrainName
                    : (_terrain != null ? _terrain.name : string.Empty),
                tileX = _tileX,
                tileZ = _tileZ,
                preHeightHash = _baseline != null ? _baseline.preHeightHash : 0L,
                preAlphaHash = _baseline != null ? _baseline.preAlphaHash : 0L,
                postHeightHash = _postHeightHash,
                postAlphaHash = _postAlphaHash,
                heightEqual = _heightHashEqual,
                alphaEqual = _alphaHashEqual,
                equal = _hashesEqual,
                heightSamples = _postHeightSamples,
                alphaSamples = _postAlphaSamples
            };

            // Counted at report time as well as at the start of the save step; never per frame.
            report.runtimeInstancesInPlay = RuntimeInstanceCount();
            report.runtimeInstancesAtSave = _runtimeInstancesAtSave;
        }

        private static void FillPassLines(LandscapingL3Report report, bool success)
        {
            var originOk = _lastResolved != null &&
                           Math.Abs(_lastResolved.worldOriginX) <= SupportedOriginToleranceM &&
                           Math.Abs(_lastResolved.worldOriginZ) <= SupportedOriginToleranceM;
            LandscapeL3Verdicts.CommitVerdict verdict = LandscapeL3Verdicts.Commit(
                report.commits.count, report.commits.p50, report.commits.p95,
                report.commitSetHeights.count, report.commitSetHeights.p95,
                report.commitOther.count, report.commitOther.p95);
            var rule = LandscapeL3Verdicts.Name(verdict.Rule);
            report.commitGate = new CommitGateInfo
            {
                rule = rule,
                commitP95Ms = Finite(report.commits.p95),
                commitP50Ms = Finite(report.commits.p50),
                setHeightsDelayLodP95Ms = Finite(report.commitSetHeights.p95),
                otherP95Ms = Finite(report.commitOther.p95),
                strict = verdict.Strict,
                engineBound = verdict.EngineBound,
                pass = verdict.Pass
            };
            var commitOk = verdict.Pass;
            var syncOk = report.syncs.count > 0 && report.syncs.p95 <= MaxSyncP95Ms;
            var colliderOk = report.colliderResolved > 0 && report.colliderTimeouts == 0 &&
                             report.colliderMaxLagFrames <= MaxColliderLagFrames;
            var frameOk = report.landscapingFrames.count > 0 &&
                          report.maxLandscapingFrameMs <= MaxLandscapingFrameMs;
            var deltaOk = report.save.records > 0 &&
                          (report.save.millimetreHashEqual || report.save.rawHashEqual);
            var navOk = report.navmesh.status.StartsWith("skipped", StringComparison.Ordinal) ||
                        report.navmesh.status.StartsWith("not reached", StringComparison.Ordinal) ||
                        report.navmesh.status.StartsWith("complete", StringComparison.Ordinal);

            report.passLines.Add(Line("world origin is 0,0 (landscaping frame)", originOk,
                "worldOrigin=" + F(report.session.worldOriginX) + "," + F(report.session.worldOriginZ) +
                " m, tilesPerSide=" + report.session.tilesPerSide +
                ", tileSize=" + F(report.session.tileSizeMeters) + " m"));
            report.passLines.Add(Line("commit p95 <= 1 ms (or <= 3 ms if engine-bound)", commitOk,
                "rule=" + rule +
                ", commit p95=" + F(report.commits.p95) + " ms" +
                ", commit p50=" + F(report.commits.p50) + " ms" +
                ", setHeightsDelayLodMs p95=" + F(report.commitSetHeights.p95) + " ms" +
                ", otherMs p95=" + F(report.commitOther.p95) + " ms" +
                ", n=" + report.commits.count +
                ", breakdownN=" + report.commitSetHeights.count));
            // A timing gate is unreadable unless the profiler state is beside it: PASS iff deep profiling is off.
            report.passLines.Add(Line("timing measured without deep profile", !report.deepProfile,
                "deepProfile=" + Bool(report.deepProfile) +
                " (Profiler.enabled && ProfilerDriver.deepProfiling)"));
            report.passLines.Add(Line("SyncHeightmap p95 <= 4 ms", syncOk,
                "p95=" + F(report.syncs.p95) + " ms, n=" + report.syncs.count +
                ", max=" + F(report.syncs.max) + " ms"));
            report.passLines.Add(Line("collider sees new height <= 2 frames after sync", colliderOk,
                "max=" + report.colliderMaxLagFrames + " frames (" + F(report.colliderMaxLagMs) +
                " ms), n=" + report.colliderResolved + ", timeouts=" + report.colliderTimeouts));
            report.passLines.Add(Line("no frame > 50 ms attributable to landscaping", frameOk,
                "max=" + F(report.maxLandscapingFrameMs) + " ms, mean=" +
                F(report.meanLandscapingFrameMs) + " ms, frames=" + report.frames));
            report.passLines.Add(Line("delta reapply hash equal", deltaOk,
                "raw=" + report.save.rawHashEqual + ", 1mm=" + report.save.millimetreHashEqual +
                ", maxAbsDiff=" + F(report.save.maxAbsDiffM) + " m, records=" + report.save.records));
            report.passLines.Add(Line("runtime adopted reapply equals the dig",
                report.save.runtimeReapplyEqual,
                "trigger=" + _triggerPath + ", tiles=" + report.save.runtimeReapplyTiles +
                ", maxAbsDiff=" + F(report.save.runtimeReapplyMaxAbsDiffM) + " m, error=" +
                (string.IsNullOrEmpty(report.save.runtimeReapplyError)
                    ? "<none>"
                    : report.save.runtimeReapplyError)));
            report.passLines.Add(Line("runtime bootstrapped by the game",
                string.Equals(report.save.runtimeSource, "bootstrap", StringComparison.Ordinal),
                "runtimeSource=" + report.save.runtimeSource +
                ", runtimeCreatedByProbe=" + report.save.runtimeCreatedByProbe +
                ", trigger=" + _triggerPath));
            report.passLines.Add(Line("exactly one LandscapingRuntime in play (bootstrap)",
                report.runtimeInstancesInPlay == 1 &&
                string.Equals(report.save.runtimeSource, "bootstrap", StringComparison.Ordinal),
                "runtimeInstancesInPlay=" + report.runtimeInstancesInPlay +
                ", runtimeInstancesAtSave=" + report.runtimeInstancesAtSave +
                ", runtimeSource=" + report.save.runtimeSource));
            report.passLines.Add(Line("navmesh Complete (or skipped)", navOk,
                report.navmesh.status));
            report.passLines.Add(Line("tile height+alpha hashes equal after restore",
                report.hashes.equal,
                "heightEqual=" + report.hashes.heightEqual + ", alphaEqual=" + report.hashes.alphaEqual +
                ", preHeight=" + report.hashes.preHeightHash + ", postHeight=" + report.hashes.postHeightHash +
                ", preAlpha=" + report.hashes.preAlphaHash + ", postAlpha=" + report.hashes.postAlphaHash));

            var all = success;
            for (var i = 0; i < report.passLines.Count; i++)
                if (report.passLines[i].StartsWith("FAIL", StringComparison.Ordinal))
                    all = false;
            report.complete = all;
            report.passLines.Add("OVERALL: " + (all ? "PASS" : "FAIL"));
        }

        private static string Line(string criterion, bool pass, string detail) =>
            (pass ? "PASS " : "FAIL ") + criterion + " (" + detail + ")";

        // The commit rule itself lives in LandscapeL3Verdicts (Core) so it has an offline table test.

        private static void FillNotes(LandscapingL3Report report)
        {
            report.notes.Add("artifactsDirectory=" + ArtifactDirectory() +
                             " (WorldProbeRunner.ProbeDirectory, the probe framework's standard output dir)");
            report.notes.Add("perFrameCsv=" + Path.Combine(ArtifactDirectory(), ProbeName + "-frames.csv"));
            report.notes.Add("harnessRunId=" + (string.IsNullOrEmpty(report.runId) ? "<none>" : report.runId));
            report.notes.Add("harnessCounters=mainThreadMs is in " +
                             (string.IsNullOrEmpty(report.runDirectory)
                                 ? "artifacts/playtest/<runId>/run.json"
                                 : report.runDirectory + "/run.json") +
                             "; gpuMs is in profile-gameplay.txt or a deep capture for the same run");
            report.notes.Add("baseline=" + Path.Combine(ArtifactDirectory(), BaselineFileName) +
                             " is written before the first edit and KEPT after the in-play restore so the " +
                             "edit-mode VerifyRestored() can compare the same pre hashes");
            report.notes.Add("editModeGate=" + Path.Combine(ArtifactDirectory(), ProbeName + "-verify.txt") +
                             "; VerifyRestored() must report equal=true after play exits, else " +
                             "RestoreFromBaseline() then VerifyRestored() again");
            report.notes.Add("mainThreadMs is informational until Weather's frame fix lands; the >50 ms " +
                             "gate uses landscapingMs only");
            report.notes.Add("workerCommitIntervalSeconds=" + F(CommitIntervalSeconds) +
                             ", workers=" + WorkerCount + ", frameBudget=" + FrameBudget);
            report.notes.Add("noisePulses=" + (_noise != null ? _noise.Pulses : 0) +
                             ", xpGrants=" + (_xp != null ? _xp.Grants : 0) +
                             ", dirtTakeCalls=" + (_material != null ? _material.DirtTakeCalls : 0));
            report.notes.Add("the probe never saves the scene and never calls AssetDatabase.SaveAssets; " +
                             "a tile edit is memory only and is restored on every exit path");
            report.notes.Add("elapsedMs=" + F(report.digMs) + ", frameCapHit=" + report.frameCapHit);
        }

        /// <summary>JsonUtility emits non-standard NaN/Infinity; a sentinel keeps the artifact parseable.</summary>
        private static float Finite(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? -1e9f : value;

        /// <summary>Deep profiling only costs time while the Profiler is enabled, so both flags must be on.</summary>
        private static bool DeepProfilingActive() => Profiler.enabled && ProfilerDriver.deepProfiling;

        private static Distribution StatsFrames(bool mainThread)        {
            var values = new List<float>(_frames.Count);
            for (var i = 0; i < _frames.Count; i++)
            {
                var value = mainThread ? _frames[i].mainThreadMs : _frames[i].landscapingMs;
                if (value >= 0f)
                    values.Add(value);
            }

            return Stats(values);
        }

        private static Distribution StatsFrameDelta()
        {
            var values = new List<float>(_frames.Count);
            for (var i = 0; i < _frames.Count; i++)
                values.Add(_frames[i].frameMs);
            return Stats(values);
        }
    }
}
#endif
