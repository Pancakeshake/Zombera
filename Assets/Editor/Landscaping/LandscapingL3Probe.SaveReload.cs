#if UNITY_EDITOR
// LandscapingL3Probe.SaveReload.cs
// The honest save/reload question the lab cannot answer: after a real dig, capture LandscapeSaveData, revert
// the tile to the baseline this probe persisted, reload the record into a FRESH LandscapeTileRegistry, and
// let OnTileApplied write it back through the real TerrainTileSurface. Then compare the whole-tile height
// hashes. The delta store is Int16 millimetres, so a millimetre-grid hash is reported beside the raw one.

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Landscaping;
using Zombera.World.Landscaping;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        private static float[] _heightsAfterDig;
        private static float[] _heightsAfterReapply;
        private static long _hashAfterDigMm;
        private static long _hashReappliedMm;
        private static bool _rawHashEqual;
        private static bool _mmHashEqual;
        private static bool _revertedToBaseline;
        private static bool _runtimeAdoptedReapply;
        private static int _runtimeReapplyTiles;
        private static int _postRestoreRebakeRequests;
        private static float _runtimeReapplyMaxAbsDiffM;
        private static bool _runtimeReapplyEqual;
        private static string _runtimeReapplyError;

        private static bool RunSaveReload()
        {
            _error = null;
            _step = StepSaveReload;
            _runtimeInstancesAtSave = RuntimeInstanceCount();
            try
            {
                for (var i = 0; i < 100 && _queue.PendingCount > 0; i++)
                    _queue.Pump(EditorApplication.timeSinceStartup);

                _save = new LandscapeSaveData();
                _registry.CopyRecords(_save.tiles);
                _recordCount = _save.tiles.Count;
                _payloadChars = 0;
                for (var i = 0; i < _save.tiles.Count; i++)
                    _payloadChars += _save.tiles[i]?.payload?.Length ?? 0;
                if (_recordCount == 0)
                {
                    _error = "the dig committed no tile record, so there is nothing to reload.";
                    return false;
                }

                _heightsAfterDig = ReadWholeTile();
                _hashAfterDig = HashBits(_heightsAfterDig);
                _hashAfterDigMm = HashMillimetres(_heightsAfterDig);

                // Revert to the exact pre-edit ground the probe captured, then apply the saved record to it.
                _surface.Collect = false;
                if (!RestoreBaselineWith(_surface, _data, _baseline, out var revertError))
                {
                    _surface.Collect = true;
                    _error = "could not revert to the baseline before the reload: " + revertError;
                    return false;
                }

                _surface.Collect = true;
                _hashReverted = HashWholeTile();
                _revertedToBaseline = _baseline != null && _hashReverted == _baseline.preHeightHash;

                var reload = new LandscapeTileRegistry(_source, _worldSeed);
                for (var i = 0; i < _save.tiles.Count; i++)
                    reload.LoadRecord(_save.tiles[i]);

                var writesBefore = _surface.WriteCount;
                var syncsBefore = _surface.SyncCount;
                _surface.Collect = false;
                for (var i = 0; i < _save.tiles.Count; i++)
                {
                    var record = _save.tiles[i];
                    if (record == null || record.tileX != _tileX || record.tileZ != _tileZ)
                    {
                        _error = "the save contains a record for tile " + (record != null
                                    ? record.tileX + "," + record.tileZ
                                    : "<null>") + " but the probe only bound tile " + _tileX + "," + _tileZ + ".";
                        _surface.Collect = true;
                        return false;
                    }

                    reload.OnTileApplied(record.tileX, record.tileZ, record.fingerprint, _surface);
                }

                _surface.Collect = true;
                _reapplyWrites = _surface.WriteCount - writesBefore;
                _reapplySyncs = _surface.SyncCount - syncsBefore;
                _lastSyncCount = _surface.SyncCount;
                _heightsAfterReapply = ReadWholeTile();
                _hashReapplied = HashBits(_heightsAfterReapply);
                _hashReappliedMm = HashMillimetres(_heightsAfterReapply);
                _reapplyMaxAbsDiffM = MaxAbsDiff(_heightsAfterDig, _heightsAfterReapply);
                _rawHashEqual = _hashAfterDig == _hashReapplied;
                _mmHashEqual = _hashAfterDigMm == _hashReappliedMm;

                // Exercise the shipped trigger, not a stand-in: revert again and let
                // LandscapingRuntime.ReapplyAdoptedTiles write the same record back.
                RunRuntimeAdoptedReapply();
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                RecordFailure(exception, StepSaveReload);
                _surface.Collect = true;
                _error = exception.GetType().Name + ": " + exception.Message;
                return false;
            }
        }

        /// <summary>
        ///     Drives the RUNTIME's adopted trigger after a second revert: load the saved records into the
        ///     live LandscapingRuntime, then call ReapplyAdoptedTiles. A shipped adopted session takes this
        ///     path because TileAppliedForGameplay never fires, so the slot proves the real trigger.
        /// </summary>
        private static void RunRuntimeAdoptedReapply()
        {
            _runtimeAdoptedReapply = false;
            _runtimeReapplyTiles = 0;
            _postRestoreRebakeRequests = 0;
            _runtimeReapplyMaxAbsDiffM = float.MaxValue;
            _runtimeReapplyEqual = false;
            _runtimeReapplyError = null;
            _step = StepSaveReload;
            try
            {
                var runtime = ResolveOrCreateRuntime();
                if (runtime == null)
                {
                    if (string.IsNullOrEmpty(_runtimeReapplyError))
                        _runtimeReapplyError = "no LandscapingRuntime in the play session and one could not be created";
                    return;
                }

                _surface.Collect = false;
                if (!RestoreBaselineWith(_surface, _data, _baseline, out var revertError))
                {
                    _runtimeReapplyError = "could not revert before the runtime adopted pass: " + revertError;
                    return;
                }

                _surface.Collect = true;
                runtime.LoadFrom(_save);
                _runtimeReapplyTiles = runtime.ReapplyAdoptedTiles();
                _postRestoreRebakeRequests = runtime.LastAdoptedRebakeRequests;
                var heights = ReadWholeTile();
                _runtimeReapplyMaxAbsDiffM = MaxAbsDiff(_heightsAfterDig, heights);
                _runtimeAdoptedReapply = _runtimeReapplyTiles > 0;
                // The store is Int16 millimetres, so 1 mm is exact agreement with the dig.
                _runtimeReapplyEqual = _runtimeAdoptedReapply && _runtimeReapplyMaxAbsDiffM <= 0.001f;
                if (_runtimeReapplyTiles == 0)
                    _runtimeReapplyError = "the runtime adopted pass found no tile to reapply";
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                RecordFailure(exception, StepSaveReload);
                _runtimeReapplyError = exception.GetType().Name + ": " + exception.Message;
            }
            finally
            {
                _surface.Collect = true;
                // The game's bootstrap owns the real host; only the probe's fallback instance is destroyed
                // (Finish/FailBeforeRun also destroy it as a safety net).
                DestroyProbeRuntime();
            }
        }

        /// <summary>
        ///     Uses the game's own bootstrap-created host. Only when none exists does it create ONE temporary
        ///     fallback instance on a visible GameObject named LandscapingL3Runtime, report
        ///     runtimeSource=probe (which fails the "runtime bootstrapped by the game" check), and destroy it
        ///     on every exit path. The component is added while the GameObject is INACTIVE so its serialized
        ///     seed/palette are set before the real Awake runs; activation then goes through the component's
        ///     own EnsureInitialized + stream lookup, and InitializeForSessionProbe re-runs the same
        ///     initialization idempotently. It stays gated by WorldSessionGate (both here and inside
        ///     ReapplyAdoptedTiles).
        /// </summary>
        private static LandscapingRuntime ResolveOrCreateRuntime()
        {
            var existing = LandscapingRuntime.Instance;
            if (existing == null)
                existing = UnityEngine.Object.FindFirstObjectByType<LandscapingRuntime>(
                    FindObjectsInactive.Include);
            if (existing != null)
            {
                // There is no scene wiring by owner decision; the one host the game's bootstrap creates is
                // named LandscapingRuntimeBootstrap.HostName. Anything else is not proof of the game's own
                // bootstrap, so it is reported as probe and fails that check rather than being flattered.
                var bootstrapHost = string.Equals(existing.gameObject.name,
                    LandscapingRuntimeBootstrap.HostName, StringComparison.Ordinal);
                _runtimeCreatedByProbe = !bootstrapHost;
                _runtimeSource = bootstrapHost ? "bootstrap" : "probe";
                return existing;
            }

            if (!WorldSessionGate.IsAllowed)
            {
                _runtimeReapplyError = "WorldSessionGate.IsAllowed is false; refusing to create a runtime";
                _runtimeSource = "none";
                return null;
            }

            var go = new GameObject("LandscapingL3Runtime");
            go.SetActive(false);
            var created = go.AddComponent<LandscapingRuntime>();
            var serialized = new SerializedObject(created);
            var seed = serialized.FindProperty("worldSeed");
            if (seed != null)
                seed.intValue = _worldSeed;
            var palette = serialized.FindProperty("surfacePalette");
            if (palette != null && _palette != null)
                palette.objectReferenceValue = _palette;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            go.SetActive(true);
            created.InitializeForSessionProbe();

            _probeRuntime = created;
            _runtimeCreatedByProbe = true;
            _runtimeSource = "probe";
            return created;
        }

        private static void DestroyProbeRuntime()
        {
            var runtime = _probeRuntime;
            _probeRuntime = null;
            if (runtime == null)
                return;

            var go = runtime.gameObject;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(go);
            else
                UnityEngine.Object.DestroyImmediate(go);
        }

        private static float[] ReadWholeTile()
        {
            var resolution = _data.heightmapResolution;
            var heights = _data.GetHeights(0, 0, resolution, resolution);
            var flat = new float[resolution * resolution];
            var cursor = 0;
            for (var z = 0; z < resolution; z++)
                for (var x = 0; x < resolution; x++)
                    flat[cursor++] = heights[z, x];
            return flat;
        }

        private static long HashBits(float[] values)
        {
            if (values == null)
                return 0L;
            ulong hash = 1469598103934665603UL;
            for (var i = 0; i < values.Length; i++)
            {
                hash ^= (uint)BitConverter.SingleToInt32Bits(values[i]);
                hash *= 1099511628211UL;
            }

            return (long)hash;
        }

        /// <summary>Hash on the save format's own resolution: the delta store is Int16 millimetres.</summary>
        private static long HashMillimetres(float[] values)
        {
            if (values == null)
                return 0L;
            ulong hash = 1469598103934665603UL;
            for (var i = 0; i < values.Length; i++)
            {
                var mm = (long)Math.Round(values[i] * 1000.0, MidpointRounding.AwayFromZero);
                hash ^= (uint)(mm & 0xFFFFFFFFL);
                hash ^= (uint)((mm >> 32) & 0xFFFFFFFFL) << 16;
                hash *= 1099511628211UL;
            }

            return (long)hash;
        }

        private static float MaxAbsDiff(float[] a, float[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return float.MaxValue;
            var max = 0f;
            for (var i = 0; i < a.Length; i++)
            {
                var diff = Mathf.Abs(a[i] - b[i]);
                if (diff > max)
                    max = diff;
            }

            return max;
        }

        private static void ReleaseReloadArrays()
        {
            _heightsAfterDig = null;
            _heightsAfterReapply = null;
        }
    }
}
#endif
