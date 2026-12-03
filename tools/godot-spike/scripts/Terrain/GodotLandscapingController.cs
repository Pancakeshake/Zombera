// GodotLandscapingController.cs — Wires Tier-1 Zombera.Landscaping (GodotLandscapingSurfaceAdapter),
// interactive GodotTerrainSculptTool, Jolt/async NavigationServer3D rebake, walkable grounding,
// undo/redo + demo-trench presets, and deterministic headless smoke self-test.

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
        public bool UndoRedoOk { get; init; }
        public bool BunkerOk { get; init; }
        public bool FortifyOk { get; init; }
        public bool BunkerHatchOk { get; init; }
        public bool TrenchSeamOk { get; init; }
        public bool BunkerRoofOpen { get; init; }
        public int BunkerCount { get; init; }
        public int BunkerColliders { get; init; }
        public int Sandbags { get; init; }
        public int Duckboards { get; init; }
        public int Stakes { get; init; }
        public int MoatBasins { get; init; }
        public bool CanUndo { get; init; }
        public bool CanRedo { get; init; }
        public int UndoCount { get; init; }
        public int RedoCount { get; init; }
        public bool ToolActive { get; init; }
        public string ToolMode { get; init; } = "dig";
        public float BrushRadius { get; init; } = 4.5f;
        public int EditsJsonBytes { get; init; }
    }

    public sealed partial class GodotLandscapingController
    {
        private readonly GodotLandscapingSurfaceAdapter _adapter = new();
        private readonly GodotTerrainSculptTool _sculptTool = new();

        private GodotPhysicsAndNavSystem _physicsNav;
        private Node3D _effectsParent;
        private GodotEarthworkVfx _soilEffects;
        private float _soilWetness;
        private GodotWalkableSurfaceSampler _walkableSurface;
        private WorldTerrainSampler _baseTerrain;
        private bool _initialized, _lastRoundTripOk, _lastUndoRedoOk, _lastBunkerOk, _lastFortifyOk, _lastBunkerHatchOk, _lastTrenchSeamOk;

        public bool IsInitialized => _initialized;
        public GodotLandscapingSurfaceAdapter Adapter => _adapter;
        public GodotTerrainSculptTool SculptTool => _sculptTool;
        public int ModifiedChunkCount => _adapter.ModifiedChunkCount;
        public double LastRebuildMs => _adapter.LastRebuildMs;

        public void Initialize(
            Node3D parent, LoadedWorldSimScene scene, ZomberaCameraController camera,
            GodotPhysicsAndNavSystem physicsNav, GodotWalkableSurfaceSampler walkableSurface)
        {
            _physicsNav = physicsNav;
            _effectsParent = parent;
            _walkableSurface = walkableSurface;
            _baseTerrain = scene?.Terrain;
            _adapter.Initialize(parent, _baseTerrain, scene?.Seed ?? 1);
            _adapter.NavRebakeRequested += OnNavRebakeRequested;

            _walkableSurface?.SetModifiedTerrainSampler(SampleModifiedHeight, _adapter.SampleWalkableEdit);
            _physicsNav?.SetModifiedTerrainSampler(SampleModifiedHeight);
            _sculptTool.Initialize(parent, this, camera, physicsNav);
            _initialized = true;
        }

        public float SampleModifiedHeight(float x, float z) => _adapter.SampleModifiedHeight(x, z);
        public void SetRainWetness(float wetness)
        {
            _soilWetness = Mathf.Clamp(wetness, 0f, 1f);
            GodotEditableTerrainChunk.SetRainWetness(wetness);
        }
        internal void TickSoilEffects(float dt, bool inMenu)
        {
            if (inMenu) _soilEffects?.Clear();
            else _soilEffects?.Tick(dt);
        }
        public void Update(Vector2 cameraFocusXZ, float cameraDist) { if (_initialized) _adapter.UpdateBunkerProximityCutaway(cameraFocusXZ, cameraDist); }
        public bool HandleInput(InputEvent ev, bool isPlayingState) => _initialized && _sculptTool.HandleInput(ev, isPlayingState);

        public TerrainEditOutcome ApplyEdit(string op, float x, float z, float radius, float depth, float yawDeg = 0f)
        {
            if (!_initialized)
                return new TerrainEditOutcome(false, op ?? "", "landscaping not initialized", 0f, 0f, 0f, 0f, 0.0, 0);
            var res = _adapter.ApplyEdit(op, x, z, radius, depth, yawDeg);
            if (res.Op == "reset") _soilEffects?.Clear();
            else if (res.Ok && res.MovedM3 >= 0.005f && _effectsParent != null)
            {
                _soilEffects ??= new GodotEarthworkVfx(_effectsParent, SampleModifiedHeight);
                _soilEffects.Emit(new Vector2(x, z), radius, res.CutM3, res.FillM3, _soilWetness);
            }
            _sculptTool.RefreshUi();
            return res;
        }

        public TerrainEditOutcome ApplyDemoTrench(float x, float z)
        {
            if (!_initialized)
                return new TerrainEditOutcome(false, "demo-trench", "landscaping not initialized", 0f, 0f, 0f, 0f, 0.0, 0);
            var res = _adapter.ApplyDemoTrench(x, z);
            _sculptTool.RefreshUi();
            return res;
        }

        public SavedBunkerDto DigBunker(float x, float z, float width = 6f, float length = 8f, float depth = 3f)
        {
            if (!_initialized) return null;
            var spec = _adapter.DigBunker(x, z, width, length, depth);
            _sculptTool.RefreshUi();
            return spec;
        }

        public FortifyOutcome FortifyTrench(float x, float z, float radius = 13f)
        {
            if (!_initialized) return default;
            var res = _adapter.FortifyTrench(x, z, radius);
            _sculptTool.RefreshUi();
            return res;
        }

        public void SetBunkerRoofCutaway(bool open) { if (_initialized) _adapter.SetBunkerRoofCutaway(open); }

        public bool Undo() => RefreshHistory(_initialized && _adapter.Undo());
        public bool Redo() => RefreshHistory(_initialized && _adapter.Redo());
        private bool RefreshHistory(bool changed)
        {
            if (changed) { _soilEffects?.Clear(); _sculptTool.RefreshUi(); }
            return changed;
        }
        public string GetTerrainEditsJson() => _adapter.GetTerrainEditsJson();

        public bool ApplyTerrainEditsJson(string json)
        {
            _lastRoundTripOk = _adapter.ApplyTerrainEditsJson(json);
            if (_lastRoundTripOk) _soilEffects?.Clear();
            _sculptTool.RefreshUi();
            return _lastRoundTripOk;
        }

        public TerrainStateSnapshot GetStateSnapshot()
        {
            var json = _adapter.GetTerrainEditsJson();
            return new TerrainStateSnapshot
            {
                Ok = _initialized, ModifiedChunks = _adapter.ModifiedChunkCount, DirtyTiles = _adapter.DirtyTileCount,
                EditCount = _adapter.EditCount, TotalCutM3 = MathF.Round(_adapter.TotalCutM3, 2),
                TotalFillM3 = MathF.Round(_adapter.TotalFillM3, 2), TotalMovedM3 = MathF.Round(_adapter.TotalMovedM3, 2),
                SoilDirtUnits = _adapter.SoilDirtUnits, MinDeltaY = MathF.Round(_adapter.MinDeltaY, 3),
                MaxDeltaY = MathF.Round(_adapter.MaxDeltaY, 3), LastRebuildMs = Math.Round(_adapter.LastRebuildMs, 3),
                NavRebakeCount = _adapter.NavRebakeCount, RoundTripOk = _lastRoundTripOk, UndoRedoOk = _lastUndoRedoOk,
                BunkerOk = _lastBunkerOk, FortifyOk = _lastFortifyOk, BunkerHatchOk = _lastBunkerHatchOk,
                TrenchSeamOk = _lastTrenchSeamOk,
                BunkerRoofOpen = _adapter.Bunkers.IsRoofOpen, BunkerCount = _adapter.BunkerCount, BunkerColliders = _adapter.BunkerColliderCount,
                Sandbags = _adapter.Fortifier.SandbagCount, Duckboards = _adapter.Fortifier.DuckboardCount,
                Stakes = _adapter.Fortifier.StakeCount, MoatBasins = _adapter.Fortifier.MoatBasinCount,
                CanUndo = _adapter.CanUndo, CanRedo = _adapter.CanRedo, UndoCount = _adapter.UndoCount, RedoCount = _adapter.RedoCount,
                ToolActive = _sculptTool.IsActive, ToolMode = _sculptTool.ActiveMode, BrushRadius = _sculptTool.BrushRadius,
                EditsJsonBytes = json.Length
            };
        }

        public bool VerifySaveRoundTrip(float probeX, float probeZ)
        {
            var before = SampleModifiedHeight(probeX, probeZ);
            var applied = _adapter.ApplyTerrainEditsJson(_adapter.GetTerrainEditsJson());
            _lastRoundTripOk = applied && MathF.Abs(SampleModifiedHeight(probeX, probeZ) - before) < 0.003f;
            return _lastRoundTripOk;
        }

        public bool RunHeadlessSelfTest(Vector2 centerXZ)
        {
            if (!_initialized) return false;
            var digX = MathF.Floor(centerXZ.X) + 12f; var digZ = MathF.Floor(centerXZ.Y) + 8f;
            var raiseX = digX + 16f; var raiseZ = digZ;
            var trenchX = digX + 8f; var trenchZ = digZ + 14f;

            var baseDigY = SampleModifiedHeight(digX, digZ);
            var baseRaiseY = SampleModifiedHeight(raiseX, raiseZ);
            var digRes = ApplyEdit("dig", digX, digZ, 5.0f, 1.2f);
            var raiseRes = ApplyEdit("raise", raiseX, raiseZ, 5.0f, 0.9f);
            var warmRes = ApplyEdit("smooth", digX + 1.5f, digZ, 3.0f, 0.25f);

            var dugY = SampleModifiedHeight(digX, digZ);
            var raisedY = SampleModifiedHeight(raiseX, raiseZ);
            var digDelta = dugY - baseDigY; var raiseDelta = raisedY - baseRaiseY;

            var joltOk = VerifyJoltChunkCollider(digX, digZ, dugY) && VerifyJoltChunkCollider(raiseX, raiseZ, raisedY);
            var walkableOk = _walkableSurface == null || MathF.Abs(_walkableSurface.SampleModifiedHeight(_baseTerrain, digX, digZ) - dugY) < 0.002f;

            var savedJson = GetTerrainEditsJson();
            ApplyEdit("reset", digX, digZ, 4f, 0f);
            var resetOk = MathF.Abs(SampleModifiedHeight(digX, digZ) - baseDigY) < 0.002f;
            var reloaded = ApplyTerrainEditsJson(savedJson);
            var roundTripOk = resetOk && reloaded
                && MathF.Abs(SampleModifiedHeight(digX, digZ) - dugY) < 0.003f
                && MathF.Abs(SampleModifiedHeight(raiseX, raiseZ) - raisedY) < 0.003f;
            _lastRoundTripOk = roundTripOk;

            var preTrenchY = SampleModifiedHeight(trenchX, trenchZ);
            var preBermY = SampleModifiedHeight(trenchX, trenchZ - 3.8f);
            var demoRes = ApplyDemoTrench(trenchX, trenchZ);
            var postTrenchY = SampleModifiedHeight(trenchX, trenchZ);
            var postBermY = SampleModifiedHeight(trenchX, trenchZ - 3.8f);
            var demoTrenchOk = demoRes.Ok && demoRes.CutM3 > 10f && demoRes.FillM3 > 10f
                && (postTrenchY - preTrenchY) < -0.5f && (postBermY - preBermY) > 0.4f;

            var undone = Undo();
            var undoMatch = undone && MathF.Abs(SampleModifiedHeight(trenchX, trenchZ) - preTrenchY) < 0.003f
                && MathF.Abs(SampleModifiedHeight(trenchX, trenchZ - 3.8f) - preBermY) < 0.003f;
            var redone = Redo();
            var redoMatch = redone && MathF.Abs(SampleModifiedHeight(trenchX, trenchZ) - postTrenchY) < 0.003f
                && MathF.Abs(SampleModifiedHeight(trenchX, trenchZ - 3.8f) - postBermY) < 0.003f;
            var undoRedoOk = undoMatch && redoMatch;
            _lastUndoRedoOk = undoRedoOk;

            var bunkerX = digX + 12f; var bunkerZ = digZ + 22f;
            var bunker = DigBunker(bunkerX, bunkerZ);
            var expectedFloorY = bunker.SurfaceY - bunker.Depth;
            var sampledFloorY = SampleModifiedHeight(bunkerX - 1.2f, bunkerZ - 1.5f);
            var sampledRampY = SampleModifiedHeight(bunkerX + 1.5f, bunkerZ + 1.8f);
            var bunkerSavedJson = GetTerrainEditsJson();
            ApplyEdit("reset", bunkerX, bunkerZ, 4f, 0f);
            var bunkerRestored = _adapter.BunkerCount == 0 && ApplyTerrainEditsJson(bunkerSavedJson) && _adapter.BunkerCount == 1;
            var bunkerOk = bunker != null && _adapter.BunkerColliderCount >= 6
                && MathF.Abs(sampledFloorY - expectedFloorY) < 0.02f
                && sampledRampY > expectedFloorY + 0.3f && sampledRampY < bunker.SurfaceY - 0.2f
                && bunkerRestored && MathF.Abs(SampleModifiedHeight(bunkerX - 1.2f, bunkerZ - 1.5f) - expectedFloorY) < 0.02f;
            _lastBunkerOk = bunkerOk;

            var fort = FortifyTrench(trenchX, trenchZ, 13f);
            var fortifyOk = fort.Ok && fort.Sandbags > 0 && fort.Duckboards > 0 && fort.Stakes > 0 && fort.MoatBasins > 0 && fort.Colliders > 0;
            _lastFortifyOk = fortifyOk;

            SetBunkerRoofCutaway(false);
            var sealedState = !_adapter.Bunkers.IsRoofOpen;
            SetBunkerRoofCutaway(true);
            var openState = _adapter.Bunkers.IsRoofOpen;
            var bunkerHatchOk = sealedState && openState;
            _lastBunkerHatchOk = bunkerHatchOk;

            var trenchSeamOk = VerifyTrenchAndBunkerSeams(centerXZ, bunker);
            _lastTrenchSeamOk = trenchSeamOk;

            var pass = digRes.Ok && raiseRes.Ok && digDelta <= -0.80f && raiseDelta >= 0.60f
                && joltOk && walkableOk && roundTripOk && demoTrenchOk && undoRedoOk
                && bunkerOk && fortifyOk && bunkerHatchOk && trenchSeamOk && warmRes.RebuildMs < 1.5;

            GD.Print(
                $"[Landscaping] SelfTest={(pass ? "PASS" : "FAIL")} Chunks={_adapter.ModifiedChunkCount} " +
                $"CutM3={_adapter.TotalCutM3:F1} FillM3={_adapter.TotalFillM3:F1} " +
                $"DigDelta={digDelta:F3}m RaiseDelta={raiseDelta:+0.000;-0.000}m " +
                $"RebuildMs={warmRes.RebuildMs:F3} (Raise={raiseRes.RebuildMs:F3}) " +
                $"JoltOk={joltOk} WalkableOk={walkableOk} RoundTripOk={roundTripOk} " +
                $"DemoTrenchOk={demoTrenchOk} UndoRedoOk={undoRedoOk} BunkerOk={bunkerOk} " +
                $"FortifyOk={fortifyOk} (Bags={fort.Sandbags},Boards={fort.Duckboards},Stakes={fort.Stakes},Moats={fort.MoatBasins}) " +
                $"BunkerHatchOk={bunkerHatchOk} TrenchSeamOk={trenchSeamOk} JsonBytes={bunkerSavedJson.Length} NavRebakes={_adapter.NavRebakeCount}");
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
            return MathF.Abs(data[gz * GodotEditableTerrainChunk.VertexSide + gx] - expectedY) < 0.15f;
        }

        private void OnNavRebakeRequested(WorldAabb bounds)
        {
            if (_physicsNav == null) return;
            var center = new Vector2(bounds.MinX + bounds.Width * 0.5f, bounds.MinZ + bounds.Depth * 0.5f);
            _physicsNav.RequestTerrainNavRebake(center, _adapter.ModifiedChunkCount + _adapter.BunkerColliderCount + _adapter.Fortifier.TotalColliders);
        }
    }
}
