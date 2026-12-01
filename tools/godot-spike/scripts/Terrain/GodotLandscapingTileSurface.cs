// GodotLandscapingTileSurface.cs — Lazy 32x32-block-seeded ITerrainTileSurface implementation
// (513x513 world-lattice samples per 1 km tile) tracking exact changed-sample dirty bounds so
// SyncHeightmap() only triggers surgical sub-region rebuilds on affected GodotEditableTerrainChunks.

using System;
using System.Collections.Generic;
using Zombera.Landscaping;

namespace Zombera.GodotSpike
{
    public readonly struct TerrainEditOutcome
    {
        public readonly bool Ok;
        public readonly string Op, Error;
        public readonly float CutM3, FillM3, MovedM3, MinDeltaY, MaxDeltaY;
        public readonly double RebuildMs;
        public readonly int TouchedChunks;

        public TerrainEditOutcome(
            bool ok, string op, string error, float cutM3, float fillM3,
            float minDeltaY, float maxDeltaY, double rebuildMs, int touchedChunks)
        {
            Ok = ok; Op = op; Error = error ?? "";
            CutM3 = cutM3; FillM3 = fillM3; MovedM3 = cutM3 + fillM3;
            MinDeltaY = minDeltaY; MaxDeltaY = maxDeltaY;
            RebuildMs = rebuildMs; TouchedChunks = touchedChunks;
        }
    }

    internal sealed record SavedTerrainTileDto(int TileX, int TileZ, int Seed, int Format, string Fingerprint, string Payload);
    internal sealed record SavedTerrainEditsDto(
        int Version, int Seed, float CutM3, float FillM3,
        List<SavedTerrainTileDto> Tiles, List<SavedBunkerDto> Bunkers = null, List<SavedFortifyZoneDto> FortifyZones = null);

    internal sealed class GodotLandscapingTileSurface : ITerrainTileSurface
    {
        private const int TileSamples = LandscapeConstants.SamplesPerTile;
        private const int ChunkBlocks = LandscapeConstants.ChunksPerTileEdge;
        private const int BlockStride = LandscapeConstants.ChunkSamples;

        private readonly Func<float, float, float> _sampleBase;
        private readonly Action<float, float, float, float> _syncDirtyWorldRect;
        private readonly int _tileX, _tileZ;
        private readonly float[] _baseline = new float[TileSamples * TileSamples];
        private readonly float[] _heights = new float[TileSamples * TileSamples];
        private readonly byte[] _dirt = new byte[TileSamples * TileSamples];
        private readonly bool[] _seeded = new bool[ChunkBlocks * ChunkBlocks];
        private readonly bool[] _modified = new bool[ChunkBlocks * ChunkBlocks];

        private int _dirtyX0 = TileSamples, _dirtyZ0 = TileSamples, _dirtyX1 = -1, _dirtyZ1 = -1;

        public int Resolution => TileSamples;
        public bool CanPaintDirt => true;
        public float MinDelta { get; private set; }
        public float MaxDelta { get; private set; }

        public GodotLandscapingTileSurface(
            int tileX, int tileZ,
            Func<float, float, float> sampleBase,
            Action<float, float, float, float> syncDirtyWorldRect)
        {
            _tileX = tileX;
            _tileZ = tileZ;
            _sampleBase = sampleBase;
            _syncDirtyWorldRect = syncDirtyWorldRect;
        }

        public void ReadHeights(int x0, int z0, int width, int height, float[] metres)
        {
            EnsureBlocksSeeded(x0, z0, x0 + width - 1, z0 + height - 1);
            for (var z = 0; z < height; z++)
                Array.Copy(_heights, (z0 + z) * TileSamples + x0, metres, z * width, width);
        }

        public void WriteHeightsDelayLod(int x0, int z0, int width, int height, float[] metres)
        {
            EnsureBlocksSeeded(x0, z0, x0 + width - 1, z0 + height - 1);
            for (var z = 0; z < height; z++)
            {
                var lz = z0 + z; var row = lz * TileSamples; var srcRow = z * width;
                for (var x = 0; x < width; x++)
                {
                    var lx = x0 + x; var i = row + lx;
                    var h = metres[srcRow + x];
                    if (MathF.Abs(h - _heights[i]) <= 1e-4f) continue;

                    _heights[i] = h;
                    var delta = h - _baseline[i];
                    if (delta < MinDelta) MinDelta = delta;
                    if (delta > MaxDelta) MaxDelta = delta;
                    if (MathF.Abs(delta) > 0.001f)
                        _modified[(lz / BlockStride) * ChunkBlocks + (lx / BlockStride)] = true;
                    ExpandDirtyPoint(lx, lz);
                }
            }
        }

        public void PaintDirt(int x0, int z0, int width, int height)
        {
            EnsureBlocksSeeded(x0, z0, x0 + width - 1, z0 + height - 1);
            for (var z = 0; z < height; z++)
            {
                var lz = z0 + z; var row = lz * TileSamples;
                for (var x = 0; x < width; x++)
                {
                    var lx = x0 + x; var i = row + lx;
                    // On Reapply (32x32 block rects), only paint samples that actually have height delta,
                    // unless explicitly painting flat soil via a small brush rect.
                    var isFullBlock = width == BlockStride && height == BlockStride;
                    if (isFullBlock && MathF.Abs(_heights[i] - _baseline[i]) <= 0.002f) continue;
                    if (_dirt[i] == 255) continue;

                    _dirt[i] = 255;
                    _modified[(lz / BlockStride) * ChunkBlocks + (lx / BlockStride)] = true;
                    ExpandDirtyPoint(lx, lz);
                }
            }
        }

        public void SyncHeightmap()
        {
            if (_dirtyX1 < _dirtyX0 || _dirtyZ1 < _dirtyZ0) return;
            var pad = LandscapeConstants.SamplePitch;
            var minWX = WorldSampleGrid.MetresFromSample(_tileX * LandscapeConstants.CellsPerTileEdge + _dirtyX0) - pad;
            var maxWX = WorldSampleGrid.MetresFromSample(_tileX * LandscapeConstants.CellsPerTileEdge + _dirtyX1) + pad;
            var minWZ = WorldSampleGrid.MetresFromSample(_tileZ * LandscapeConstants.CellsPerTileEdge + _dirtyZ0) - pad;
            var maxWZ = WorldSampleGrid.MetresFromSample(_tileZ * LandscapeConstants.CellsPerTileEdge + _dirtyZ1) + pad;
            _dirtyX0 = _dirtyZ0 = TileSamples; _dirtyX1 = _dirtyZ1 = -1;
            _syncDirtyWorldRect(minWX, minWZ, maxWX, maxWZ);
        }

        public int RemoveTreesInside(WorldRectXZ rect) => 0;

        public (float Height, float Delta, byte Dirt) SampleBilinear(float fx, float fz, float worldX, float worldZ)
        {
            var x0 = Math.Clamp((int)MathF.Floor(fx), 0, TileSamples - 2);
            var z0 = Math.Clamp((int)MathF.Floor(fz), 0, TileSamples - 2);
            var b00 = (z0 / BlockStride) * ChunkBlocks + (x0 / BlockStride);
            var b11 = ((z0 + 1) / BlockStride) * ChunkBlocks + ((x0 + 1) / BlockStride);
            if (!_modified[b00] && !_modified[b11]) return (_sampleBase(worldX, worldZ), 0f, 0);

            EnsureBlocksSeeded(x0, z0, x0 + 1, z0 + 1);
            var tx = Math.Clamp(fx - x0, 0f, 1f); var tz = Math.Clamp(fz - z0, 0f, 1f);
            var i00 = z0 * TileSamples + x0; var i10 = i00 + 1;
            var i01 = i00 + TileSamples; var i11 = i01 + 1;
            var h = Bilerp(_heights[i00], _heights[i10], _heights[i01], _heights[i11], tx, tz);
            var b = Bilerp(_baseline[i00], _baseline[i10], _baseline[i01], _baseline[i11], tx, tz);
            var d = (byte)Math.Clamp(Bilerp(_dirt[i00], _dirt[i10], _dirt[i01], _dirt[i11], tx, tz), 0f, 255f);
            return (h, h - b, d);
        }

        private void EnsureBlocksSeeded(int minX, int minZ, int maxX, int maxZ)
        {
            var bx0 = Math.Clamp(minX / BlockStride, 0, ChunkBlocks - 1);
            var bx1 = Math.Clamp(maxX / BlockStride, 0, ChunkBlocks - 1);
            var bz0 = Math.Clamp(minZ / BlockStride, 0, ChunkBlocks - 1);
            var bz1 = Math.Clamp(maxZ / BlockStride, 0, ChunkBlocks - 1);
            for (var bz = bz0; bz <= bz1; bz++)
                for (var bx = bx0; bx <= bx1; bx++)
                {
                    var slot = bz * ChunkBlocks + bx;
                    if (_seeded[slot]) continue;
                    _seeded[slot] = true;
                    SeedBlock(bx, bz);
                }
        }

        private void SeedBlock(int bx, int bz)
        {
            var lx0 = bx * BlockStride; var lz0 = bz * BlockStride;
            var lx1 = Math.Min(TileSamples - 1, lx0 + BlockStride - 1);
            var lz1 = Math.Min(TileSamples - 1, lz0 + BlockStride - 1);
            for (var lz = lz0; lz <= lz1; lz++)
            {
                var wz = WorldSampleGrid.MetresFromSample(_tileZ * LandscapeConstants.CellsPerTileEdge + lz);
                var row = lz * TileSamples;
                for (var lx = lx0; lx <= lx1; lx++)
                {
                    var wx = WorldSampleGrid.MetresFromSample(_tileX * LandscapeConstants.CellsPerTileEdge + lx);
                    _baseline[row + lx] = _heights[row + lx] = _sampleBase(wx, wz);
                }
            }
        }

        private void ExpandDirtyPoint(int lx, int lz)
        {
            if (lx < _dirtyX0) _dirtyX0 = lx;
            if (lz < _dirtyZ0) _dirtyZ0 = lz;
            if (lx > _dirtyX1) _dirtyX1 = lx;
            if (lz > _dirtyZ1) _dirtyZ1 = lz;
        }

        private static float Bilerp(float v00, float v10, float v01, float v11, float tx, float tz) =>
            (v00 + (v10 - v00) * tx) + ((v01 + (v11 - v01) * tx) - (v00 + (v10 - v00) * tx)) * tz;

        internal static bool TryMapOperation(
            string opKey, float x, float z, float r, float d, float yawDeg,
            out LandscapeOp op, out BrushShape brush, out OpParams opParams)
        {
            switch (opKey)
            {
                case "dig": case "lower": op = LandscapeOp.Lower; brush = BrushShape.Circle(x, z, r, r * 0.45f); opParams = OpParams.Lower(d); return true;
                case "raise": case "berm": op = LandscapeOp.Raise; brush = BrushShape.Circle(x, z, r, r * 0.45f); opParams = OpParams.Raise(d); return true;
                case "level": case "grade": case "flatten": op = LandscapeOp.Flatten; brush = BrushShape.Circle(x, z, r, r * 0.35f); opParams = OpParams.FlattenAuto(); return true;
                case "smooth": op = LandscapeOp.Smooth; brush = BrushShape.Circle(x, z, r, r * 0.50f); opParams = OpParams.Smooth(Math.Clamp(d, 0.1f, 1f)); return true;
                case "trench": op = LandscapeOp.Lower; brush = BrushShape.Rect(x, z, MathF.Max(2.2f, r * 0.65f), MathF.Max(4.0f, r * 2.4f), yawDeg, 0.8f); opParams = OpParams.Lower(d); return true;
                default: op = LandscapeOp.Lower; brush = null; opParams = default; return false;
            }
        }
    }
}
