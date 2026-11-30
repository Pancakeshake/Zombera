// GodotLandscapingController.cs — Wires Tier-1 Zombera.Landscaping (via GodotLandscapingSurfaceAdapter)
// into ZomberaMain, GodotPhysicsAndNavSystem (Jolt + async NavigationServer3D rebake),
// GodotWalkableSurfaceSampler, and GodotHttpControlBridge, plus deterministic headless self-test.

using System;
using Godot;
using Zombera.Landscaping;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class TerrainStateSnapshot
    {
        public bool Ok { get; init; } = true;
        public int ModifiedChunks { get; init; }
        public int DirtyTiles { get; init; }
        public int EditCount { get; init; }
        public float TotalCutM3 { get; init; }
        public float TotalFillM3 { get; init; }
        public float TotalMovedM3 { get; init; }
        public int SoilDirtUnits { get; init; }
        public float MinDeltaY { get; init; }
        public float MaxDeltaY { get; init; }
        public double LastRebuildMs { get; init; }
        public int NavRebakeCount { get; init; }
        public bool RoundTripOk { get; init; }
        public int EditsJsonBytes { get; init; }
    }

    public sealed class GodotLandscapingController
    {
        private readonly GodotLandscapingSurfaceAdapter _adapter = new();

        private GodotPhysicsAndNavSystem _physicsNav;
        private GodotWalkableSurfaceSampler _walkableSurface;
        private WorldTerrainSampler _baseTerrain;
        private bool _initialized;
        private bool _lastRoundTripOk;

        public bool IsInitialized => _initialized;
        public GodotLandscapingSurfaceAdapter Adapter => _adapter;
        public int ModifiedChunkCount => _adapter.ModifiedChunkCount;
        public double LastRebuildMs => _adapter.LastRebuildMs;

        public void Initialize(
            Node3D parent, LoadedWorldSimScene scene,
            GodotPhysicsAndNavSystem physicsNav, GodotWalkableSurfaceSampler walkableSurface)
        {
            _physicsNav = physicsNav;
            _walkableSurface = walkableSurface;
            _baseTerrain = scene?.Terrain;
            _adapter.Initialize(parent, _baseTerrain, scene?.Seed ?? 1);
            _adapter.NavRebakeRequested += OnNavRebakeRequested;

            _walkableSurface?.SetModifiedTerrainSampler(SampleModifiedHeight);
            _physicsNav?.SetModifiedTerrainSampler(SampleModifiedHeight);
            _initialized = true;
        }

        public float SampleModifiedHeight(float x, float z) => _adapter.SampleModifiedHeight(x, z);

        public TerrainEditOutcome ApplyEdit(string op, float x, float z, float radius, float depth, float yawDeg = 0f)
        {
            if (!_initialized)
                return new TerrainEditOutcome(false, op ?? "", "landscaping not initialized", 0f, 0f, 0f, 0f, 0.0, 0);
            return _adapter.ApplyEdit(op, x, z, radius, depth, yawDeg);
        }

        public string GetTerrainEditsJson() => _adapter.GetTerrainEditsJson();

        public bool ApplyTerrainEditsJson(string json)
        {
            _lastRoundTripOk = _adapter.ApplyTerrainEditsJson(json);
            return _lastRoundTripOk;
        }

        public TerrainStateSnapshot GetStateSnapshot()
        {
            var json = _adapter.GetTerrainEditsJson();
            return new TerrainStateSnapshot
            {
                Ok = _initialized,
                ModifiedChunks = _adapter.ModifiedChunkCount,
                DirtyTiles = _adapter.DirtyTileCount,
                EditCount = _adapter.EditCount,
                TotalCutM3 = MathF.Round(_adapter.TotalCutM3, 2),
                TotalFillM3 = MathF.Round(_adapter.TotalFillM3, 2),
                TotalMovedM3 = MathF.Round(_adapter.TotalMovedM3, 2),
                SoilDirtUnits = _adapter.SoilDirtUnits,
                MinDeltaY = MathF.Round(_adapter.MinDeltaY, 3),
                MaxDeltaY = MathF.Round(_adapter.MaxDeltaY, 3),
                LastRebuildMs = Math.Round(_adapter.LastRebuildMs, 3),
                NavRebakeCount = _adapter.NavRebakeCount,
                RoundTripOk = _lastRoundTripOk,
                EditsJsonBytes = json.Length
            };
        }

        public bool VerifySaveRoundTrip(float probeX, float probeZ)
        {
            var before = SampleModifiedHeight(probeX, probeZ);
            var json = _adapter.GetTerrainEditsJson();
            var applied = _adapter.ApplyTerrainEditsJson(json);
            var after = SampleModifiedHeight(probeX, probeZ);
            _lastRoundTripOk = applied && MathF.Abs(after - before) < 0.003f;
            return _lastRoundTripOk;
        }

        /// <summary>
        /// Deterministic headless smoke self-test: digs a -1.2 m crater, raises a +0.9 m berm,
        /// validates Jolt HeightMapShape3D collider data + height sampler delta + JSON save/reload
        /// round-trip + incremental chunk rebuild time (&lt; 2.0 ms).
        /// </summary>
        public bool RunHeadlessSelfTest(Vector2 centerXZ)
        {
            if (!_initialized) return false;
            var digX = MathF.Floor(centerXZ.X) + 12f;
            var digZ = MathF.Floor(centerXZ.Y) + 8f;
            var raiseX = digX + 16f;
            var raiseZ = digZ;

            var baseDigY = SampleModifiedHeight(digX, digZ);
            var baseRaiseY = SampleModifiedHeight(raiseX, raiseZ);

            var digRes = ApplyEdit("dig", digX, digZ, 5.0f, 1.2f);
            var raiseRes = ApplyEdit("raise", raiseX, raiseZ, 5.0f, 0.9f);
            var warmRes = ApplyEdit("smooth", digX + 1.5f, digZ, 3.0f, 0.25f);

            var dugY = SampleModifiedHeight(digX, digZ);
            var raisedY = SampleModifiedHeight(raiseX, raiseZ);
            var digDelta = dugY - baseDigY;
            var raiseDelta = raisedY - baseRaiseY;

            var joltOk = VerifyJoltChunkCollider(digX, digZ, dugY) && VerifyJoltChunkCollider(raiseX, raiseZ, raisedY);
            var walkableOk = _walkableSurface == null || MathF.Abs(_walkableSurface.SampleModifiedHeight(_baseTerrain, digX, digZ) - dugY) < 0.002f;

            var savedJson = GetTerrainEditsJson();
            ApplyEdit("reset", digX, digZ, 4f, 0f);
            var resetOk = MathF.Abs(SampleModifiedHeight(digX, digZ) - baseDigY) < 0.002f;
            var reloaded = ApplyTerrainEditsJson(savedJson);
            var reloadDigDiff = MathF.Abs(SampleModifiedHeight(digX, digZ) - dugY);
            var reloadRaiseDiff = MathF.Abs(SampleModifiedHeight(raiseX, raiseZ) - raisedY);
            var roundTripOk = resetOk && reloaded && reloadDigDiff < 0.003f && reloadRaiseDiff < 0.003f;
            _lastRoundTripOk = roundTripOk;

            var pass = digRes.Ok && raiseRes.Ok && digDelta <= -0.80f && raiseDelta >= 0.60f
                && joltOk && walkableOk && roundTripOk && warmRes.RebuildMs < 2.0;

            GD.Print(
                $"[Landscaping] SelfTest={(pass ? "PASS" : "FAIL")} Chunks={_adapter.ModifiedChunkCount} " +
                $"CutM3={_adapter.TotalCutM3:F1} FillM3={_adapter.TotalFillM3:F1} " +
                $"DigDelta={digDelta:F3}m RaiseDelta={raiseDelta:+0.000;-0.000}m " +
                $"RebuildMs={warmRes.RebuildMs:F3} (Dig={digRes.RebuildMs:F3},Raise={raiseRes.RebuildMs:F3}) " +
                $"JoltOk={joltOk} WalkableOk={walkableOk} RoundTripOk={roundTripOk} " +
                $"JsonBytes={savedJson.Length} NavRebakes={_adapter.NavRebakeCount}");
            return pass;
        }

        private bool VerifyJoltChunkCollider(float worldX, float worldZ, float expectedY)
        {
            if (!_adapter.TryGetChunkAt(worldX, worldZ, out var chunk)) return false;
            var shape = chunk.ColliderShape;
            if (shape == null || shape.MapWidth != GodotEditableTerrainChunk.VertexSide) return false;
            var data = shape.MapData;
            if (data == null || data.Length != GodotEditableTerrainChunk.VertexCount) return false;
            var gx = Math.Clamp((int)MathF.Round((worldX - chunk.OriginX) / GodotEditableTerrainChunk.CellStepMeters), 0, GodotEditableTerrainChunk.CellsPerSide);
            var gz = Math.Clamp((int)MathF.Round((worldZ - chunk.OriginZ) / GodotEditableTerrainChunk.CellStepMeters), 0, GodotEditableTerrainChunk.CellsPerSide);
            var shapeY = data[gz * GodotEditableTerrainChunk.VertexSide + gx];
            return MathF.Abs(shapeY - expectedY) < 0.15f;
        }

        private void OnNavRebakeRequested(WorldAabb bounds)
        {
            if (_physicsNav == null) return;
            var center = new Vector2(bounds.MinX + bounds.Width * 0.5f, bounds.MinZ + bounds.Depth * 0.5f);
            _physicsNav.RequestTerrainNavRebake(center, _adapter.ModifiedChunkCount);
        }
    }
}
