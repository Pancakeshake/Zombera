// Main-thread FIFO of terrain writes. One commit per tile per Pump, <=4096
// samples per Pump (a commit is never split), and at most one SyncHeightmap per
// tile per 0.5 s. Pump allocates nothing once its buffers are warm.
using System;
using System.Buffers;

namespace Zombera.Landscaping
{
    public struct TileCommit
    {
        public int TileX;
        public int TileZ;
        public int LocalX;
        public int LocalZ;
        public int Width;
        public int Height;
        public bool PaintDirt;
        public float[] HeightsMetres;

        public int SampleCount => Width * Height;
    }

    public sealed class TerrainEditQueue
    {
        public const int MaxSamplesPerPump = 4096;
        public const double SyncIntervalSeconds = 0.5;

        private struct PendingCommit
        {
            public int TileX;
            public int TileZ;
            public int LocalX;
            public int LocalZ;
            public int Width;
            public int Height;
            public int SampleCount;
            public bool PaintDirt;
            public float[] Heights;
            public ITerrainTileSurface Surface;
        }

        private struct DirtyTile
        {
            public int TileX;
            public int TileZ;
            public float LastSync;
            public bool Active;
            public ITerrainTileSurface Surface;
        }

        private readonly ITerrainSurfaceSource _source;
        private PendingCommit[] _pending;
        private DirtyTile[] _dirty;
        private int _head;
        private int _count;
        private int _dirtyCount;
        private readonly int[] _pumpTileX = new int[64];
        private readonly int[] _pumpTileZ = new int[64];

        public TerrainEditQueue(ITerrainSurfaceSource source)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _pending = new PendingCommit[64];
            _dirty = new DirtyTile[16];
        }

        public int PendingCount => _count;

        public int ActiveDirtyCount
        {
            get
            {
                int active = 0;
                for (int i = 0; i < _dirtyCount; i++)
                {
                    if (_dirty[i].Active)
                    {
                        active++;
                    }
                }

                return active;
            }
        }

        public int LastPumpCommits { get; private set; }

        public int LastPumpSamples { get; private set; }

        public int TotalCommits { get; private set; }

        public int TotalSyncs { get; private set; }

        public void Enqueue(in TileCommit commit)
        {
            if (commit.HeightsMetres == null)
            {
                throw new ArgumentNullException(nameof(commit.HeightsMetres));
            }

            if (commit.Width <= 0 || commit.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(commit));
            }

            int samples = commit.Width * commit.Height;
            if (commit.HeightsMetres.Length < samples)
            {
                throw new ArgumentException("Commit buffer is too small.", nameof(commit));
            }

            if (!_source.TryGet(commit.TileX, commit.TileZ, out ITerrainTileSurface surface) || surface == null)
            {
                throw new InvalidOperationException("No terrain surface for tile " + commit.TileX + "," + commit.TileZ);
            }

            EnsureCapacity();
            float[] buffer = ArrayPool<float>.Shared.Rent(samples);
            Array.Copy(commit.HeightsMetres, buffer, samples);
            int index = (_head + _count) % _pending.Length;
            _pending[index] = new PendingCommit
            {
                TileX = commit.TileX,
                TileZ = commit.TileZ,
                LocalX = commit.LocalX,
                LocalZ = commit.LocalZ,
                Width = commit.Width,
                Height = commit.Height,
                SampleCount = samples,
                PaintDirt = commit.PaintDirt,
                Heights = buffer,
                Surface = surface,
            };
            _count++;
        }

        /// <summary>Applies commits within the per-call budget, then syncs dirty tiles that are due.</summary>
        public void Pump(double nowRealSeconds)
        {
            int committedSamples = 0;
            int committedCommits = 0;
            int tilesThisPump = 0;
            while (_count > 0)
            {
                PendingCommit commit = _pending[_head];
                if (tilesThisPump >= _pumpTileX.Length || ContainsTile(commit.TileX, commit.TileZ, tilesThisPump))
                {
                    break;
                }

                if (committedCommits > 0 && committedSamples + commit.SampleCount > MaxSamplesPerPump)
                {
                    break;
                }

                ApplyCommit(commit);
                committedSamples += commit.SampleCount;
                committedCommits++;
                _pumpTileX[tilesThisPump] = commit.TileX;
                _pumpTileZ[tilesThisPump] = commit.TileZ;
                tilesThisPump++;
                ArrayPool<float>.Shared.Return(commit.Heights);
                _pending[_head] = default;
                _head = (_head + 1) % _pending.Length;
                _count--;
            }

            LastPumpCommits = committedCommits;
            LastPumpSamples = committedSamples;
            SyncDirty(nowRealSeconds, false);
        }

        /// <summary>Writes every pending commit ignoring budgets, then syncs every dirty tile now.</summary>
        public void Flush()
        {
            while (_count > 0)
            {
                PendingCommit commit = _pending[_head];
                ApplyCommit(commit);
                ArrayPool<float>.Shared.Return(commit.Heights);
                _pending[_head] = default;
                _head = (_head + 1) % _pending.Length;
                _count--;
            }

            SyncDirty(0d, true);
        }

        private void ApplyCommit(in PendingCommit commit)
        {
            ITerrainTileSurface surface = commit.Surface;
            if (surface == null)
            {
                // Enqueue already refuses a null surface; this can only mean a surface was destroyed or
                // cleared between Enqueue and Pump. Record it instead of throwing out of the pump.
                LandscapeGuards.Fire("queue-commit-surface-null");
                return;
            }

            surface.WriteHeightsDelayLod(commit.LocalX, commit.LocalZ, commit.Width, commit.Height,
                                         commit.Heights);
            if (commit.PaintDirt && surface.CanPaintDirt)
            {
                surface.PaintDirt(commit.LocalX, commit.LocalZ, commit.Width, commit.Height);
            }

            MarkDirty(commit.TileX, commit.TileZ, surface);
            TotalCommits++;
        }

        private void MarkDirty(int tileX, int tileZ, ITerrainTileSurface surface)
        {
            for (int i = 0; i < _dirtyCount; i++)
            {
                ref DirtyTile tile = ref _dirty[i];
                if (tile.TileX == tileX && tile.TileZ == tileZ)
                {
                    tile.Active = true;
                    tile.Surface = surface;
                    return;
                }
            }

            if (_dirtyCount == _dirty.Length)
            {
                Array.Resize(ref _dirty, _dirty.Length * 2);
            }

            _dirty[_dirtyCount] = new DirtyTile
            {
                TileX = tileX,
                TileZ = tileZ,
                LastSync = float.NegativeInfinity,
                Active = true,
                Surface = surface,
            };
            _dirtyCount++;
        }

        private void SyncDirty(double nowRealSeconds, bool force)
        {
            for (int i = 0; i < _dirtyCount; i++)
            {
                ref DirtyTile tile = ref _dirty[i];
                if (!tile.Active)
                {
                    continue;
                }

                if (!force && nowRealSeconds - tile.LastSync < SyncIntervalSeconds)
                {
                    continue;
                }

                if (tile.Surface == null)
                {
                    LandscapeGuards.Fire("queue-dirty-surface-null");
                    tile.Active = false;
                    continue;
                }

                tile.Surface.SyncHeightmap();
                tile.LastSync = (float)nowRealSeconds;
                tile.Active = false;
                TotalSyncs++;
            }
        }

        private bool ContainsTile(int tileX, int tileZ, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (_pumpTileX[i] == tileX && _pumpTileZ[i] == tileZ)
                {
                    return true;
                }
            }

            return false;
        }

        private void EnsureCapacity()
        {
            if (_count < _pending.Length)
            {
                return;
            }

            var grown = new PendingCommit[_pending.Length * 2];
            for (int i = 0; i < _count; i++)
            {
                grown[i] = _pending[(_head + i) % _pending.Length];
            }

            _pending = grown;
            _head = 0;
        }
    }
}
