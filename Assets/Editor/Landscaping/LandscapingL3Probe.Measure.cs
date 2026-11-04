#if UNITY_EDITOR
// LandscapingL3Probe.Measure.cs
// The only place the probe touches Unity timing. The real TerrainTileSurface is wrapped so the two calls
// that cannot exist offline - SetHeightsDelayLOD and SyncHeightmap - are measured at the call site, while the
// data path underneath stays the production implementation.
//
// The collider check samples the dug height through the TILE'S OWN TerrainCollider.Raycast from above, down,
// so a road, prop or tree mesh can never intercept the ray. When it times out the report records what the old
// Physics.Raycast approach found (collider name/layer/height) beside the tile-collider height and the
// expected TerrainData height - so the next slot can see WHY it did not resolve.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.Landscaping;
using Zombera.World.Landscaping;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        [Serializable]
        internal struct FrameSample
        {
            public int frame;
            public float frameMs;
            public float mainThreadMs;
            public float landscapingMs;
            public float pumpMs;
            public float probeMs;
            public int commitsQueued;
        }

        /// <summary>Why a collider sample timed out: the old ray's hit versus the tile collider's own height.</summary>
        [Serializable]
        internal struct ColliderDiag
        {
            public int timeouts;
            public int terrainColliderMisses;
            public string oldMethodHit;
            public int oldMethodLayer;
            public float oldMethodY;
            public float terrainColliderY;
            public float expectedY;
            public float oldDeltaM;
            public float terrainDeltaM;
        }

        /// <summary>Delegates to the real TerrainTileSurface and records the cost of the two engine calls.</summary>
        private sealed class MeasuredSurface : ITerrainTileSurface
        {
            private readonly TerrainTileSurface _inner;
            private readonly List<float> _writes = new(32);
            private readonly List<float> _setHeights = new(32);
            private readonly List<float> _other = new(32);
            private readonly List<float> _syncs = new(32);
            private readonly List<float> _paints = new(32);

            public MeasuredSurface(TerrainTileSurface inner)
            {
                _inner = inner ?? throw new ArgumentNullException(nameof(inner));
                _inner.ProfileWrites = true;
            }

            /// <summary>False while the probe restores a baseline or replays a save, so those calls are not stats.</summary>
            public bool Collect = true;

            public int WriteCount { get; private set; }
            public int SyncCount { get; private set; }

            /// <summary>The local rect of the most recent SetHeightsDelayLOD, for the collider probe point.</summary>
            public int LastWriteX0 { get; private set; }
            public int LastWriteZ0 { get; private set; }
            public int LastWriteWidth { get; private set; }
            public int LastWriteHeight { get; private set; }

            public int Resolution => _inner.Resolution;
            public bool CanPaintDirt => _inner.CanPaintDirt;

            public void ReadHeights(int x0, int z0, int width, int height, float[] metres) =>
                _inner.ReadHeights(x0, z0, width, height, metres);

            public void WriteHeightsDelayLod(int x0, int z0, int width, int height, float[] metres)
            {
                var start = Stopwatch.GetTimestamp();
                _inner.WriteHeightsDelayLod(x0, z0, width, height, metres);
                var ms = ElapsedMs(start);
                WriteCount++;
                LastWriteX0 = x0;
                LastWriteZ0 = z0;
                LastWriteWidth = width;
                LastWriteHeight = height;
                if (!Collect)
                    return;

                _writes.Add(ms);
                // The one engine call vs everything else in the same commit (normalised conversion + copy).
                var setHeights = _inner.LastSetHeightsMs;
                _setHeights.Add(setHeights);
                var other = ms - setHeights;
                _other.Add(other < 0f ? 0f : other);
            }

            public void SyncHeightmap()
            {
                var start = Stopwatch.GetTimestamp();
                _inner.SyncHeightmap();
                var ms = ElapsedMs(start);
                SyncCount++;
                if (Collect)
                    _syncs.Add(ms);
            }

            public void PaintDirt(int x0, int z0, int width, int height)
            {
                var start = Stopwatch.GetTimestamp();
                _inner.PaintDirt(x0, z0, width, height);
                var ms = ElapsedMs(start);
                if (Collect)
                    _paints.Add(ms);
            }

            public int RemoveTreesInside(WorldRectXZ rect) => _inner.RemoveTreesInside(rect);

            public void Drain(List<float> writes, List<float> syncs, List<float> paints,
                              List<float> setHeights, List<float> other)
            {
                Move(_writes, writes);
                Move(_syncs, syncs);
                Move(_paints, paints);
                Move(_setHeights, setHeights);
                Move(_other, other);
            }

            private static void Move(List<float> from, List<float> to)
            {
                if (from.Count == 0)
                    return;

                to.AddRange(from);
                from.Clear();
            }
        }

        private static float ElapsedMs(long startTicks) =>
            (float)((Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency);

        // ---------------------------------------------------------------- collider timing

        private sealed class ColliderProbe
        {
            public int Samples;
            public int Resolved;
            public int Timeouts;
            public int MaxLagFrames;
            public float MaxLagMs;
            public readonly List<int> Lags = new(32);
            public readonly List<float> LagMs = new(32);

            private bool _pending;
            private int _syncFrame;
            private double _syncAtMs;
            private float _x;
            private float _z;
            private float _expectedY;

            public bool HasPending => _pending;

            public void OnSync(int frame, double nowMs, float x, float z, float expectedY)
            {
                if (_pending)
                    Timeout();
                _pending = true;
                _syncFrame = frame;
                _syncAtMs = nowMs;
                _x = x;
                _z = z;
                _expectedY = expectedY;
                Samples++;
            }

            public bool TryResolve(int frame, double nowMs, out int lagFrames, out float lagMs)
            {
                lagFrames = 0;
                lagMs = 0f;
                if (!_pending)
                    return false;

                if (!TryRaycastTerrainCollider(_x, _z, out var hitY))
                {
                    if (frame - _syncFrame > 30)
                        Timeout();
                    return false;
                }

                if (!LandscapeL3Verdicts.ColliderResolved(hitY, _expectedY))
                {
                    if (frame - _syncFrame > 30)
                        Timeout();
                    return false;
                }

                lagFrames = frame - _syncFrame;
                lagMs = (float)(nowMs - _syncAtMs);
                if (lagFrames < 0)
                    lagFrames = 0;
                if (lagMs < 0f)
                    lagMs = 0f;
                Lags.Add(lagFrames);
                LagMs.Add(lagMs);
                if (lagFrames > MaxLagFrames)
                    MaxLagFrames = lagFrames;
                if (lagMs > MaxLagMs)
                    MaxLagMs = lagMs;
                Resolved++;
                _pending = false;
                return true;
            }

            public bool SettledOrTimedOut(int frame) => !_pending || frame - _syncFrame > 30;

            public void BeginSettleWindow(int frame)
            {
                if (_pending && frame - _syncFrame > 30)
                    Timeout();
            }

            private void Timeout()
            {
                Timeouts++;
                Lags.Add(999);
                _pending = false;
                ExplainTimeout();
            }

            /// <summary>Records why the sample did not resolve: the old ray's hit vs the tile collider.</summary>
            private void ExplainTimeout()
            {
                var diag = _colliderDiag;
                diag.timeouts = Timeouts;
                diag.expectedY = _expectedY;

                if (TryRaycastTerrainCollider(_x, _z, out var ownY))
                {
                    diag.terrainColliderY = ownY;
                    diag.terrainDeltaM = Mathf.Abs(ownY - _expectedY);
                }
                else
                {
                    diag.terrainColliderMisses++;
                    diag.terrainColliderY = float.NaN;
                    diag.terrainDeltaM = float.NaN;
                }

                if (TryRaycastOldMethod(_x, _z, out var collider, out var oldY) && collider != null)
                {
                    diag.oldMethodHit = collider.name;
                    diag.oldMethodLayer = collider.gameObject.layer;
                    diag.oldMethodY = oldY;
                    diag.oldDeltaM = Mathf.Abs(oldY - _expectedY);
                }
                else
                {
                    diag.oldMethodHit = "<no collider>";
                    diag.oldMethodLayer = -1;
                    diag.oldMethodY = float.NaN;
                    diag.oldDeltaM = float.NaN;
                }

                _colliderDiag = diag;
            }
        }

        /// <summary>
        ///     The tile's OWN collider, from above and straight down. Roads, props and trees cannot intercept
        ///     this ray because it is handed to the TerrainCollider itself, not to Physics.
        /// </summary>
        private static bool TryRaycastTerrainCollider(float x, float z, out float y)
        {
            y = 0f;
            if (_terrainCollider == null || _terrain == null || _data == null)
                return false;

            var origin = new Vector3(x, _terrain.transform.position.y + _data.size.y + 20f, z);
            var ray = new Ray(origin, Vector3.down);
            if (!_terrainCollider.Raycast(ray, out var hit, _data.size.y + 40f))
                return false;

            y = hit.point.y;
            return true;
        }

        /// <summary>The OLD approach, kept only to explain a timeout: what a scene-wide physics ray found.</summary>
        private static bool TryRaycastOldMethod(float x, float z, out Collider collider, out float y)
        {
            collider = null;
            y = 0f;
            if (_terrain == null || _data == null)
                return false;

            var origin = new Vector3(x, _terrain.transform.position.y + _data.size.y + 20f, z);
            var count = Physics.RaycastNonAlloc(origin, Vector3.down, _rayHits, _data.size.y + 40f, ~0,
                QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                if (!(_rayHits[i].collider is TerrainCollider terrainCollider))
                    continue;
                collider = terrainCollider;
                y = _rayHits[i].point.y;
                return true;
            }

            // Nothing that WAS a TerrainCollider: report the first interceptor so the next slot sees it.
            if (count > 0 && _rayHits[0].collider != null)
            {
                collider = _rayHits[0].collider;
                y = _rayHits[0].point.y;
                return true;
            }

            return false;
        }

        private static float MeasureCollider()
        {
            var start = NowMs();
            if (_surface.SyncCount != _lastSyncCount)
            {
                _lastSyncCount = _surface.SyncCount;
                TryQueueColliderSample();
            }

            _collider.TryResolve(_frame, NowMs(), out _, out _);
            if (_phase == Phase.PostDig)
                _collider.BeginSettleWindow(_frame);
            return (float)(NowMs() - start);
        }

        /// <summary>Queues one sample when the sync follows a real write; names the guard when it did not.</summary>
        private static void TryQueueColliderSample()
        {
            if (_surface.LastWriteWidth <= 0 || _surface.LastWriteHeight <= 0)
            {
                NoteGuard("collider-no-write");
                return;
            }

            var sampleX = _tileX * LandscapeConstants.CellsPerTileEdge + _surface.LastWriteX0 +
                          _surface.LastWriteWidth / 2;
            var sampleZ = _tileZ * LandscapeConstants.CellsPerTileEdge + _surface.LastWriteZ0 +
                          _surface.LastWriteHeight / 2;
            var worldX = WorldSampleGrid.MetresFromSample(sampleX);
            var worldZ = WorldSampleGrid.MetresFromSample(sampleZ);
            // Both sides are WORLD metres. Terrain.SampleHeight is terrain-relative (excludes the tile's
            // y = -200 base), while LandscapeBaseline.heights was captured through TerrainTileSurface.ReadHeights,
            // which adds baseY (TerrainTileSurface.cs:64,71). TerrainWorldGround supplies the missing base here.
            var expected = TerrainWorldGround.WorldY(_terrain, worldX, worldZ);
            var changed = LandscapeL3Verdicts.Changed(expected, BaselineHeightAt(worldX, worldZ));
            if (changed)
                _collider.OnSync(_frame, NowMs(), worldX, worldZ, expected);
        }

        private static float BaselineHeightAt(float worldX, float worldZ)
        {
            if (_baseline == null || _baseline.heights == null)
                return TerrainWorldGround.WorldY(_terrain, worldX, worldZ);

            var sampleX = WorldSampleGrid.SampleFromMetres(worldX) - _tileX * LandscapeConstants.CellsPerTileEdge;
            var sampleZ = WorldSampleGrid.SampleFromMetres(worldZ) - _tileZ * LandscapeConstants.CellsPerTileEdge;
            var x = sampleX - _baseline.localX;
            var z = sampleZ - _baseline.localZ;
            if (x < 0 || z < 0 || x >= _baseline.width || z >= _baseline.height)
            {
                NoteGuard("baseline-row-missing");
                return TerrainWorldGround.WorldY(_terrain, worldX, worldZ);
            }

            return _baseline.heights[z * _baseline.width + x];
        }

        private static int _lastSyncCount;

        // ---------------------------------------------------------------- stats

        [Serializable]
        internal struct Distribution
        {
            public int count;
            public float p50;
            public float p95;
            public float max;
            public float mean;
            public float sum;
        }

        private static Distribution Stats(List<float> values)
        {
            var result = new Distribution();
            if (values == null || values.Count == 0)
                return result;

            var copy = new float[values.Count];
            values.CopyTo(copy);
            Array.Sort(copy);
            result.count = copy.Length;
            result.p50 = Percentile(copy, 0.50f);
            result.p95 = Percentile(copy, 0.95f);
            result.max = copy[copy.Length - 1];
            var sum = 0f;
            for (var i = 0; i < copy.Length; i++)
                sum += copy[i];
            result.sum = sum;
            result.mean = sum / copy.Length;
            return result;
        }

        private static float Percentile(float[] sorted, float percentile)
        {
            if (sorted.Length == 0)
                return 0f;
            var index = Mathf.Clamp(Mathf.CeilToInt(percentile * sorted.Length) - 1, 0, sorted.Length - 1);
            return sorted[index];
        }
    }
}
#endif
