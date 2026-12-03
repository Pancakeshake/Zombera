// GodotLandscapingSurfaceAdapter.cs — Thin native Godot 4.7.2 adapter implementing Tier-1
// Zombera.Landscaping ITerrainSurfaceSource and INavRegionPort directly over Zombera's existing
// BrushShape, Ops, ConstraintPipeline, VolumeMeter, TileDeltaStore, LandscapeTileRegistry, and
// TerrainEditQueue (ZERO rewritten landscaping math).

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Landscaping;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLandscapingSurfaceAdapter : ITerrainSurfaceSource, INavRegionPort
    {
        private static readonly ConstraintLimits DefaultLimits = new(6.0f, 6.0f, LandscapeConstants.MaxSlopeDegrees, 2);

        private readonly Dictionary<(int, int), GodotLandscapingTileSurface> _tiles = new();
        private GodotTerrainContactMap _contactMap;
        private readonly Dictionary<(int, int), GodotEditableTerrainChunk> _chunks = new();
        private readonly List<LandscapeTileRecord> _recordScratch = new(8);
        private readonly GodotUndergroundBunkerCarver _bunkers = new();
        private readonly GodotTrenchFortifier _fortifier = new();

        private Node3D _hostRoot, _chunksRoot;
        private WorldTerrainSampler _baseTerrain;
        private LandscapeTileRegistry _tileRegistry;
        private TerrainEditQueue _editQueue;
        private int _worldSeed;
        private string _fingerprint = "godot-g8-v1";

        public float TotalCutM3 { get; private set; }
        public float TotalFillM3 { get; private set; }
        public float TotalMovedM3 => TotalCutM3 + TotalFillM3;
        public int SoilDirtUnits => (int)MathF.Round((TotalCutM3 - TotalFillM3) * LandscapeConstants.DirtUnitsPerCubicMeter);
        public float MinDeltaY { get; private set; }
        public float MaxDeltaY { get; private set; }
        public double LastRebuildMs { get; private set; }
        public int NavRebakeCount { get; private set; }
        public int EditCount { get; private set; }
        public int ModifiedChunkCount => _chunks.Count;
        public int DirtyTileCount => _tileRegistry?.RecordCount ?? 0;
        public int BunkerCount => _bunkers.BunkerCount;
        public int BunkerColliderCount => _bunkers.TotalJoltColliders;
        public GodotUndergroundBunkerCarver Bunkers => _bunkers;
        public GodotTrenchFortifier Fortifier => _fortifier;

        public event Action<WorldAabb> NavRebakeRequested;

        public void Initialize(Node3D parent, WorldTerrainSampler baseTerrain, int worldSeed)
        {
            _hostRoot = parent; _baseTerrain = baseTerrain; _worldSeed = worldSeed;
            _contactMap = parent.GetNodeOrNull("TerrainAndWater") as GodotTerrainContactMap;
            _fingerprint = $"zmb-terrain-{worldSeed}";
            _chunksRoot = new Node3D { Name = "EditableTerrainChunks" };
            parent.AddChild(_chunksRoot);
            _bunkers.Initialize(parent);
            _fortifier.Initialize(parent);
            _tileRegistry = new LandscapeTileRegistry(this, _worldSeed);
            _editQueue = new TerrainEditQueue(this);
        }

        public bool TryGet(int tileX, int tileZ, out ITerrainTileSurface surface)
        {
            if (!_tiles.TryGetValue((tileX, tileZ), out var tile))
            {
                tile = new GodotLandscapingTileSurface(tileX, tileZ, SampleBase, SyncDirtyChunksInWorldRect);
                _tiles[(tileX, tileZ)] = tile;
            }
            surface = tile;
            return true;
        }

        public void RequestRegionRebake(WorldAabb bounds) { NavRebakeCount++; NavRebakeRequested?.Invoke(bounds); }
        public float SampleModifiedHeight(float worldX, float worldZ) =>
            _bunkers.TrySampleBunkerWalkHeight(worldX, worldZ, out var by) ? by : SampleSurface(worldX, worldZ).Height;
        internal (float Height, float Delta) SampleWalkableEdit(float x, float z)
        {
            var surface = SampleSurface(x, z);
            // The streamed terrain already includes the grade. Only carry edits onto that surface.
            if (_bunkers.TrySampleBunkerWalkHeight(x, z, out var floor))
                return (floor, floor - (surface.Height - surface.Delta));
            return (surface.Height, surface.Delta);
        }

        public (float Height, float Delta, byte Dirt) SampleSurfaceDetail(float worldX, float worldZ) => SampleSurface(worldX, worldZ);

        public bool TryGetChunkAt(float worldX, float worldZ, out GodotEditableTerrainChunk chunk) =>
            _chunks.TryGetValue(
                ((int)MathF.Floor(worldX / GodotEditableTerrainChunk.ChunkSpanMeters),
                 (int)MathF.Floor(worldZ / GodotEditableTerrainChunk.ChunkSpanMeters)), out chunk);

        public bool TryGetChunkByIndex(int chunkX, int chunkZ, out GodotEditableTerrainChunk chunk) =>
            _chunks.TryGetValue((chunkX, chunkZ), out chunk);

        public TerrainEditOutcome ApplyEdit(string rawOp, float x, float z, float radius, float depth, float yawDeg = 0f)
        {
            var opKey = (rawOp ?? "dig").Trim().ToLowerInvariant();
            if (opKey == "reset") { CaptureUndoSnapshot(); ResetAll(true); return new TerrainEditOutcome(true, "reset", "", 0f, 0f, 0f, 0f, 0.0, 0); }

            var r = Math.Clamp(radius <= 0f ? 4.5f : radius, 1.5f, 36f);
            var d = Math.Clamp(depth <= 0f ? 1.0f : depth, 0.05f, 5.5f);
            if (opKey == "paint" || opKey == "paint_soil") { CaptureUndoSnapshot(); return ApplyPaintSoil(BrushShape.Circle(x, z, r, r * 0.4f)); }

            if (!GodotLandscapingTileSurface.TryMapOperation(opKey, x, z, r, d, yawDeg, out var op, out var brush, out var opParams))
                return new TerrainEditOutcome(false, opKey, $"unknown op '{opKey}'", 0f, 0f, MinDeltaY, MaxDeltaY, 0.0, 0);

            CaptureUndoSnapshot();
            return ExecuteHeightEdit(opKey, op, brush, in opParams);
        }

        public void ResetAll(bool triggerNavRebake)
        {
            foreach (var kv in _chunks) kv.Value.DisposeNodes();
            _contactMap?.ClearEdits();
            _chunks.Clear(); _tiles.Clear(); _tileRegistry?.Clear(); _bunkers.ClearAll(); _fortifier.ClearAll();
            if (_contactMap == null) GodotEditableTerrainChunk.SyncBaseTerrainCutouts(_hostRoot, _chunks.Values);
            TotalCutM3 = TotalFillM3 = MinDeltaY = MaxDeltaY = 0f; LastRebuildMs = 0.0;
            if (triggerNavRebake) RequestRegionRebake(new WorldAabb(-32f, -10f, -32f, 32f, 40f, 32f));
        }

        public FortifyOutcome FortifyTrench(float cx, float cz, float radius = 13f)
        {
            var res = _fortifier.FortifyArea(cx, cz, radius, SampleSurface, SampleModifiedHeight);
            if (res.Ok) RequestRegionRebake(new WorldAabb(cx - radius, MinDeltaY - 2f, cz - radius, cx + radius, MaxDeltaY + 3f, cz + radius));
            return res;
        }

        public void SetBunkerRoofCutaway(bool open) => _bunkers.SetRoofCutaway(open);
        public void UpdateBunkerProximityCutaway(Vector2 focusXZ, float cameraDist) => _bunkers.UpdateProximityCutaway(focusXZ, cameraDist);

        public string GetTerrainEditsJson()
        {
            _recordScratch.Clear();
            _tileRegistry?.CopyRecords(_recordScratch);
            _recordScratch.Sort((a, b) => a.tileX != b.tileX ? a.tileX.CompareTo(b.tileX) : a.tileZ.CompareTo(b.tileZ));
            var tiles = new List<SavedTerrainTileDto>(_recordScratch.Count);
            for (var i = 0; i < _recordScratch.Count; i++)
            {
                var r = _recordScratch[i];
                tiles.Add(new SavedTerrainTileDto(r.tileX, r.tileZ, r.seed, r.format, r.fingerprint ?? _fingerprint, r.payload ?? ""));
            }
            return JsonSerializer.Serialize(new SavedTerrainEditsDto(
                1, _worldSeed, MathF.Round(TotalCutM3, 3), MathF.Round(TotalFillM3, 3),
                tiles, _bunkers.ExportBunkers(), _fortifier.ExportZones()));
        }

        public bool ApplyTerrainEditsJson(string json) => ApplyTerrainEditsJsonInternal(json, preserveHistory: false);

        private bool ApplyTerrainEditsJsonInternal(string json, bool preserveHistory)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            SavedTerrainEditsDto dto;
            try { dto = JsonSerializer.Deserialize<SavedTerrainEditsDto>(json); } catch { return false; }
            if (dto == null) return false;

            if (!preserveHistory) ClearHistory();
            ResetAll(false);
            TotalCutM3 = dto.CutM3; TotalFillM3 = dto.FillM3;
            _bunkers.RestoreBunkers(dto.Bunkers);
            if (dto.Tiles != null)
                for (var i = 0; i < dto.Tiles.Count; i++)
                {
                    var t = dto.Tiles[i];
                    var rec = new LandscapeTileRecord
                    {
                        tileX = t.TileX, tileZ = t.TileZ, seed = t.Seed, format = t.Format,
                        fingerprint = string.IsNullOrEmpty(t.Fingerprint) ? _fingerprint : t.Fingerprint, payload = t.Payload
                    };
                    if (!_tileRegistry.TryLoadRecord(rec, out _)) return false;
                    TryGet(rec.tileX, rec.tileZ, out var surface);
                    _tileRegistry.OnTileApplied(rec.tileX, rec.tileZ, rec.fingerprint, surface);
                }
            if (dto.Bunkers != null)
                for (var i = 0; i < dto.Bunkers.Count; i++)
                {
                    var b = dto.Bunkers[i];
                    SyncDirtyChunksInWorldRect(b.X - b.Width, b.Z - b.Length, b.X + b.Width, b.Z + b.Length);
                }
            if (dto.FortifyZones != null && dto.FortifyZones.Count > 0)
                _fortifier.RestoreZones(dto.FortifyZones, SampleSurface, SampleModifiedHeight);

            RecomputeGlobalDeltaBounds();
            if (_chunks.Count > 0) RequestRegionRebake(ComputeLoadedWorldBounds());
            return true;
        }

        private WorldAabb ComputeLoadedWorldBounds()
        {
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            foreach (var kv in _chunks)
            {
                var c = kv.Value;
                if (c.OriginX < minX) minX = c.OriginX;
                if (c.OriginZ < minZ) minZ = c.OriginZ;
                if (c.OriginX + GodotEditableTerrainChunk.ChunkSpanMeters > maxX) maxX = c.OriginX + GodotEditableTerrainChunk.ChunkSpanMeters;
                if (c.OriginZ + GodotEditableTerrainChunk.ChunkSpanMeters > maxZ) maxZ = c.OriginZ + GodotEditableTerrainChunk.ChunkSpanMeters;
            }
            if (minX > maxX) return new WorldAabb(-32f, -10f, -32f, 32f, 40f, 32f);
            return new WorldAabb(minX, MinDeltaY - 6f, minZ, maxX, MaxDeltaY + 12f, maxZ);
        }

        private TerrainEditOutcome ExecuteHeightEdit(string opKey, LandscapeOp op, BrushShape brush, in OpParams opParams)
        {
            var rect = WorldRectXZ.FromBrush(brush);
            var minSX = WorldSampleGrid.SampleFromMetres(rect.MinX) - 2; var maxSX = WorldSampleGrid.SampleFromMetres(rect.MaxX) + 2;
            var minSZ = WorldSampleGrid.SampleFromMetres(rect.MinZ) - 2; var maxSZ = WorldSampleGrid.SampleFromMetres(rect.MaxZ) + 2;
            var w = maxSX - minSX + 1; var h = maxSZ - minSZ + 1; var n = w * h;

            var baseline = new HeightPatch(minSX, minSZ, w, h);
            var current = new HeightPatch(minSX, minSZ, w, h);
            FillBaselinePatch(baseline); ReadCurrentPatch(minSX, minSZ, w, h, current.Metres);

            var weights = new float[n]; var proposed = new float[n]; var committed = new float[n];
            brush.FillWeights(current, weights);
            Ops.ComputeDelta(op, in opParams, current, weights, proposed);
            ConstraintPipeline.Apply(baseline, current, proposed, weights, null, in DefaultLimits, committed, out _);

            var vol = VolumeMeter.Measure(committed);
            TotalCutM3 += vol.CutM3; TotalFillM3 += vol.FillM3; LastRebuildMs = 0.0;
            CommitPatchToTiles(minSX, minSZ, w, h, current.Metres, committed);
            _editQueue.Flush();

            RecomputeGlobalDeltaBounds(); EditCount++;
            RequestRegionRebake(WorldAabb.FromRect(rect, MinDeltaY - 4f, MaxDeltaY + 4f));
            return new TerrainEditOutcome(true, opKey, "", vol.CutM3, vol.FillM3, MinDeltaY, MaxDeltaY, LastRebuildMs, _chunks.Count);
        }

        private TerrainEditOutcome ApplyPaintSoil(BrushShape brush)
        {
            var rect = WorldRectXZ.FromBrush(brush);
            var minSX = WorldSampleGrid.SampleFromMetres(rect.MinX); var maxSX = WorldSampleGrid.SampleFromMetres(rect.MaxX) + 1;
            var minSZ = WorldSampleGrid.SampleFromMetres(rect.MinZ); var maxSZ = WorldSampleGrid.SampleFromMetres(rect.MaxZ) + 1;
            LastRebuildMs = 0.0;
            foreach (var r in WorldSampleGrid.GetTileSpan(minSX, minSZ, maxSX - minSX + 1, maxSZ - minSZ + 1))
            {
                if (!TryGet(r.TileX, r.TileZ, out var surf)) continue;
                surf.PaintDirt(r.LocalX, r.LocalZ, r.Width, r.Height); surf.SyncHeightmap();
            }
            EditCount++;
            return new TerrainEditOutcome(true, "paint", "", 0f, 0f, MinDeltaY, MaxDeltaY, LastRebuildMs, _chunks.Count);
        }

        private void CommitPatchToTiles(int minSX, int minSZ, int w, int h, float[] curHeights, float[] committed)
        {
            int cMinX = w, cMinZ = h, cMaxX = -1, cMaxZ = -1;
            for (var z = 0; z < h; z++)
                for (var x = 0; x < w; x++)
                    if (MathF.Abs(committed[z * w + x]) > 1e-4f)
                    {
                        if (x < cMinX) cMinX = x; if (x > cMaxX) cMaxX = x;
                        if (z < cMinZ) cMinZ = z; if (z > cMaxZ) cMaxZ = z;
                    }
            if (cMaxX < cMinX) return;

            foreach (var r in WorldSampleGrid.GetTileSpan(minSX + cMinX, minSZ + cMinZ, cMaxX - cMinX + 1, cMaxZ - cMinZ + 1))
            {
                var tileDelta = new float[r.Width * r.Height]; var tileNew = new float[r.Width * r.Height];
                var baseX = r.TileX * LandscapeConstants.CellsPerTileEdge + r.LocalX - minSX;
                var baseZ = r.TileZ * LandscapeConstants.CellsPerTileEdge + r.LocalZ - minSZ;
                for (var z = 0; z < r.Height; z++)
                {
                    var srcRow = (baseZ + z) * w + baseX; var dstRow = z * r.Width;
                    for (var x = 0; x < r.Width; x++)
                    {
                        var d = committed[srcRow + x];
                        tileDelta[dstRow + x] = d; tileNew[dstRow + x] = curHeights[srcRow + x] + d;
                    }
                }
                _tileRegistry.RecordCommit(r.TileX, r.TileZ, r.LocalX, r.LocalZ, r.Width, r.Height, tileDelta);
                _editQueue.Enqueue(new TileCommit
                {
                    TileX = r.TileX, TileZ = r.TileZ, LocalX = r.LocalX, LocalZ = r.LocalZ,
                    Width = r.Width, Height = r.Height, PaintDirt = true, HeightsMetres = tileNew
                });
            }
        }

        private void SyncDirtyChunksInWorldRect(float minWX, float minWZ, float maxWX, float maxWZ)
        {
            if (_chunksRoot == null) return;
            var span = GodotEditableTerrainChunk.ChunkSpanMeters;
            var pad = GodotEditableTerrainChunk.CellStepMeters;
            var pMinX = minWX - pad; var pMinZ = minWZ - pad;
            var pMaxX = maxWX + pad; var pMaxZ = maxWZ + pad;
            var minCx = (int)MathF.Floor(pMinX / span); var maxCx = (int)MathF.Floor(pMaxX / span);
            var minCz = (int)MathF.Floor(pMinZ / span); var maxCz = (int)MathF.Floor(pMaxZ / span);
            for (var cz = minCz; cz <= maxCz; cz++)
                for (var cx = minCx; cx <= maxCx; cx++)
                {
                    if (!_chunks.TryGetValue((cx, cz), out var chunk))
                    {
                        chunk = new GodotEditableTerrainChunk(cx, cz);
                        chunk.Initialize(_chunksRoot, SampleSurface, _contactMap);
                        _chunks[(cx, cz)] = chunk;
                        LastRebuildMs += chunk.LastRebuildMs;
                    }
                    else LastRebuildMs += chunk.RebuildDirtyWorldRect(pMinX, pMinZ, pMaxX, pMaxZ, SampleSurface);
                    _contactMap?.RefreshEdit(chunk);
                }
            if (_contactMap == null) GodotEditableTerrainChunk.SyncBaseTerrainCutouts(_hostRoot, _chunks.Values);
        }

        private (float Height, float Delta, byte Dirt) SampleSurface(float worldX, float worldZ)
        {
            var sx = worldX / LandscapeConstants.SamplePitch; var sz = worldZ / LandscapeConstants.SamplePitch;
            var ix = (int)MathF.Floor(sx); var iz = (int)MathF.Floor(sz);
            WorldSampleGrid.WorldToTile(ix, out var tx, out var lx);
            WorldSampleGrid.WorldToTile(iz, out var tz, out var lz);
            var sample = _tiles.TryGetValue((tx, tz), out var tile)
                ? tile.SampleBilinear(lx + (sx - ix), lz + (sz - iz), worldX, worldZ)
                : (Height: SampleBase(worldX, worldZ), Delta: 0f, Dirt: (byte)0);
            if (_contactMap != null && _contactMap.TrySampleTile(worldX, worldZ, out var rendered))
                return (rendered + sample.Delta, sample.Delta, sample.Dirt);
            return sample;
        }

        private void FillBaselinePatch(HeightPatch patch)
        {
            for (var z = 0; z < patch.Height; z++)
                for (var x = 0; x < patch.Width; x++)
                    patch.SetLocal(x, z, SampleBase(WorldSampleGrid.MetresFromSample(patch.OriginX + x), WorldSampleGrid.MetresFromSample(patch.OriginZ + z)));
        }

        private void ReadCurrentPatch(int minSX, int minSZ, int w, int h, float[] dest)
        {
            foreach (var r in WorldSampleGrid.GetTileSpan(minSX, minSZ, w, h))
            {
                TryGet(r.TileX, r.TileZ, out var surf);
                var buf = new float[r.Width * r.Height];
                surf.ReadHeights(r.LocalX, r.LocalZ, r.Width, r.Height, buf);
                var dx = r.TileX * LandscapeConstants.CellsPerTileEdge + r.LocalX - minSX;
                var dz = r.TileZ * LandscapeConstants.CellsPerTileEdge + r.LocalZ - minSZ;
                for (var z = 0; z < r.Height; z++) Array.Copy(buf, z * r.Width, dest, (dz + z) * w + dx, r.Width);
            }
        }

        private void RecomputeGlobalDeltaBounds()
        {
            var minD = 0f; var maxD = 0f;
            foreach (var kv in _tiles) { if (kv.Value.MinDelta < minD) minD = kv.Value.MinDelta; if (kv.Value.MaxDelta > maxD) maxD = kv.Value.MaxDelta; }
            MinDeltaY = minD; MaxDeltaY = maxD;
        }

        private float SampleBase(float x, float z) => _baseTerrain != null ? _baseTerrain.Sample(x, z) : 0f;
    }
}
