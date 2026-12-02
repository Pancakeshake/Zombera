// GodotPlaytestWorldRenderer.cs — Tier-3 thin native Godot 4.7 visual adapter directly driven
// by Tier-1 PlaytestStateSnapshot (placed base pieces, power generators/lamps, farm plots,
// campfires with flickering OmniLight3D, active vehicle/mount visuals, and 0.35s combat FX) with zero GC.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestWorldRenderer
    {
        private const int FxPoolSize = 16;
        private const float FxLifetimeSec = 0.35f;

        private sealed class PowerVisual { public Node3D Root; public MeshInstance3D LampHead; public OmniLight3D Light; public bool LastLit; }
        private sealed class FarmVisual { public Node3D Root; public MeshInstance3D Bed, Crop; public string LastStage = ""; public float LastProgress = -1f; public bool LastWatered, LastReady; }
        private sealed class FireVisual { public int Id; public Node3D Root; public MeshInstance3D Flame, AshDisc; public OmniLight3D Light; public bool Lit; }
        private sealed class FxSlot { public MeshInstance3D Mesh; public StandardMaterial3D Mat; public Color BaseColor; public float Remaining; }

        private readonly Dictionary<int, Node3D> _pieceNodes = new(32);
        private readonly Dictionary<string, PowerVisual> _powerNodes = new(16, StringComparer.Ordinal);
        private readonly Dictionary<long, FarmVisual> _farmNodes = new(16);
        private readonly Dictionary<int, FireVisual> _fireNodes = new(16);
        private readonly List<FireVisual> _fireList = new(16);
        private readonly FxSlot[] _fxPool = new FxSlot[FxPoolSize];
        private readonly HashSet<long> _seenFxIds = new(64);

        private readonly HashSet<int> _keepInts = new(32);
        private readonly HashSet<string> _keepStrings = new(16, StringComparer.Ordinal);
        private readonly HashSet<long> _keepLongs = new(16);
        private readonly List<int> _removeInts = new(8);
        private readonly List<string> _removeStrings = new(8);
        private readonly List<long> _removeLongs = new(8);

        private Node3D _root, _vehicleRoot, _mountRoot;
        private WorldTerrainSampler _terrain;
        private Vector2 _anchorXZ, _campAnchorXZ;
        private Vector3 _visualPos;
        private int _fxCursor, _constructedBlueprintCount;
        private float _flickerTime, _anchorYawRad, _visualYawRad;
        private bool _inVehicle, _mountedHorse, _visualPoseInitialized, _campAnchorLatched;

        public int ConstructedBlueprintCount => _constructedBlueprintCount;

        private BoxMesh _unitBoxMesh, _genBoxMesh, _lampHeadMesh, _planterMesh, _fxBeamMesh;
        private CylinderMesh _poleMesh, _cropMesh, _logMesh, _flameMesh;
        private ImageTexture _timberPlankTex;
        private StandardMaterial3D _woodMat, _woodTrimMat, _metalMat, _genMat, _poleMat, _lampOnMat, _lampOffMat;
        private StandardMaterial3D _soilMat, _soilWetMat, _sproutMat, _matureMat, _logMat, _flameMat;

        public void Initialize(Node3D parent)
        {
            _host = parent as ZomberaMain;
            var suppressForQa = _host != null && _host.IsQaHudHidden;
            _root = new Node3D { Name = "PlaytestWorldVisuals", Visible = !suppressForQa };
            parent.AddChild(_root);
            InitSharedAssets();
            InitFxPool();
            InitVehicleAndMountVisuals();
        }

        public void SetAnchorXZ(Vector2 anchorXZ)
        {
            _anchorXZ = anchorXZ;
            if (_campAnchorLatched) return; // latch safehouse origin once at spawn so props don't follow the player
            _campAnchorXZ = anchorXZ; _campAnchorLatched = true;
        }

        public void SetAnchorPose(Vector2 anchorXZ, float headingYawRad) { _anchorXZ = anchorXZ; _anchorYawRad = headingYawRad; }

        public void SyncFromSnapshot(PlaytestStateSnapshot pt, LoadedWorldSimScene scene)
        {
            if (_root == null || pt == null || !_root.Visible) return;
            var terrain = scene?.Terrain; _terrain = terrain;
            if (pt.Base is { } b)
            {
                SyncPlacedPieces(b.PlacedPieces, terrain); SyncPowerNodes(b.PowerNodes, terrain);
                SyncPowerLines(b.PowerNodes, terrain); SyncFarmPlots(b.FarmPlots, b, terrain); SyncFires(b.Fires, terrain);
            }
            SyncLootContainer(pt.Inventory, pt.Base, terrain);
            SyncVehicleAndMountState(pt.WorldMeta, terrain);
            SyncRecentFx(pt.RecentFx);
        }

        public void Update(float dt)
        {
            if (_root == null || !_root.Visible) return;
            _flickerTime += dt;
            UpdateVehicleAndMountPose(dt);
            UpdatePropShadowCulling(dt);

            for (var i = 0; i < _fireList.Count; i++)
            {
                var f = _fireList[i];
                if (!f.Lit) continue;
                var w = MathF.Sin(_flickerTime * 11.5f + f.Id * 1.9f) * 0.5f + MathF.Sin(_flickerTime * 17.3f + f.Id) * 0.5f;
                f.Flame.Scale = new Vector3(1f + w * 0.08f, 0.90f + w * 0.18f, 1f + w * 0.08f);
                f.Light.LightEnergy = 1.65f + w * 0.42f;
            }

            for (var i = 0; i < FxPoolSize; i++)
            {
                var slot = _fxPool[i];
                if (slot == null || slot.Remaining <= 0f) continue;
                slot.Remaining -= dt;
                if (slot.Remaining <= 0f) { slot.Remaining = 0f; slot.Mesh.Visible = false; continue; }
                var a = Math.Clamp(slot.Remaining / FxLifetimeSec, 0f, 1f);
                var c = slot.BaseColor;
                slot.Mat.AlbedoColor = new Color(c.R, c.G, c.B, a * 0.95f);
            }
        }

        private void InitSharedAssets()
        {
            _unitBoxMesh = new BoxMesh { Size = Vector3.One }; _fxBeamMesh = new BoxMesh { Size = Vector3.One };
            _genBoxMesh = new BoxMesh { Size = new Vector3(1.15f, 0.85f, 0.78f) };
            _lampHeadMesh = new BoxMesh { Size = new Vector3(0.45f, 0.16f, 0.25f) };
            _planterMesh = new BoxMesh { Size = new Vector3(1.65f, 0.22f, 1.25f) };
            _poleMesh = new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.08f, Height = 3.5f, RadialSegments = 8 };
            _cropMesh = new CylinderMesh { TopRadius = 0.14f, BottomRadius = 0.24f, Height = 0.52f, RadialSegments = 6 };
            _logMesh = new CylinderMesh { TopRadius = 0.065f, BottomRadius = 0.08f, Height = 0.75f, RadialSegments = 6 };
            _flameMesh = new CylinderMesh { TopRadius = 0.02f, BottomRadius = 0.26f, Height = 0.70f, RadialSegments = 8 };

            _timberPlankTex = BuildTimberPlankTexture();
            _woodMat = MakeTimberMat(new Color(0.42f, 0.30f, 0.19f), 0.86f, 0.02f);
            _woodTrimMat = MakeTimberMat(new Color(0.24f, 0.17f, 0.11f), 0.90f, 0.02f);
            _metalMat = MakeMat(new Color(0.38f, 0.43f, 0.48f), 0.42f, 0.55f); _genMat = MakeMat(new Color(0.86f, 0.66f, 0.12f), 0.48f, 0.25f);
            _poleMat = MakeMat(new Color(0.24f, 0.27f, 0.31f), 0.52f, 0.45f); _lampOnMat = MakeEmissiveMat(new Color(1.0f, 0.88f, 0.58f), 2.4f);
            _lampOffMat = MakeMat(new Color(0.25f, 0.27f, 0.30f), 0.35f, 0.15f); _soilMat = MakeMat(new Color(0.30f, 0.21f, 0.14f), 0.92f, 0f);
            _soilWetMat = MakeMat(new Color(0.17f, 0.11f, 0.07f), 0.52f, 0f); _sproutMat = MakeMat(new Color(0.30f, 0.66f, 0.26f), 0.78f, 0f);
            _matureMat = MakeMat(new Color(0.78f, 0.62f, 0.16f), 0.72f, 0f); _logMat = MakeMat(new Color(0.24f, 0.15f, 0.09f), 0.92f, 0f);
            _flameMat = MakeEmissiveMat(new Color(1.0f, 0.46f, 0.10f), 3.2f);
            _flameMat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            InitPropVisualAssets();
        }

        private void InitFxPool()
        {
            for (var i = 0; i < FxPoolSize; i++)
            {
                var mat = new StandardMaterial3D { AlbedoColor = new Color(1f, 0.92f, 0.35f, 0f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
                var mi = new MeshInstance3D { Name = $"PlaytestFx_{i}", Mesh = _fxBeamMesh, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                _root.AddChild(mi);
                _fxPool[i] = new FxSlot { Mesh = mi, Mat = mat, BaseColor = new Color(1f, 0.92f, 0.35f) };
            }
        }

        private void SyncPlacedPieces(List<PlaytestPlacedPieceDto> pieces, WorldTerrainSampler terrain)
        {
            _keepInts.Clear();
            if (pieces != null)
            {
                for (var i = 0; i < pieces.Count; i++)
                {
                    var p = pieces[i];
                    _keepInts.Add(p.Id);
                    if (_pieceNodes.ContainsKey(p.Id)) continue;
                    var node = BuildPlacedPieceVisual(p, terrain);
                    _root.AddChild(node);
                    _pieceNodes[p.Id] = node;
                }
            }
            PruneRemoved(_pieceNodes, _keepInts, _removeInts, n => n.QueueFree());
        }

        private Node3D BuildPlacedPieceVisual(PlaytestPlacedPieceDto p, WorldTerrainSampler terrain)
        {
            var baseY = MathF.Abs(p.Y) > 0.001f ? p.Y : SampleY(terrain, p.X, p.Z);
            float w = Math.Clamp(p.Width, 0.3f, 12f), h = Math.Clamp(p.Height, 0.2f, 12f), d = Math.Clamp(p.Depth, 0.2f, 12f);
            var node = new Node3D { Name = $"PtPiece_{p.Id}", Position = new Vector3(p.X, baseY, p.Z), Rotation = new Vector3(0f, Mathf.DegToRad(p.YawDeg), 0f) };
            var mainMat = p.Tier >= 2 ? _metalMat : _woodMat;
            var trimMat = p.Tier >= 2 ? _poleMat : _woodTrimMat;
            AddBox(node, new Vector3(w, h, d), new Vector3(0f, h * 0.5f, 0f), mainMat);
            AddTimberWallFraming(node, w, h, d, trimMat);
            return node;
        }

        private void AddTimberWallFraming(Node3D parent, float w, float h, float d, Material trimMat)
        {
            var alongX = w >= d;
            float span = alongX ? w : d, thick = alongX ? d : w;
            if (h < 0.65f || span < 0.95f) return;
            float postW = 0.13f, postT = thick + 0.07f, postH = h + 0.05f, endOff = span * 0.5f - postW * 0.5f;
            var postSz = alongX ? new Vector3(postW, postH, postT) : new Vector3(postT, postH, postW);
            AddBox(parent, postSz, alongX ? new Vector3(-endOff, postH * 0.5f, 0f) : new Vector3(0f, postH * 0.5f, -endOff), trimMat, shadow: false);
            AddBox(parent, postSz, alongX ? new Vector3(endOff, postH * 0.5f, 0f) : new Vector3(0f, postH * 0.5f, endOff), trimMat, shadow: false);
            if (span >= 2.2f) AddBox(parent, postSz, new Vector3(0f, postH * 0.5f, 0f), trimMat, shadow: false);
            var railSz = alongX ? new Vector3(span + 0.04f, 0.11f, thick + 0.05f) : new Vector3(thick + 0.05f, 0.11f, span + 0.04f);
            AddBox(parent, railSz, new Vector3(0f, h - 0.04f, 0f), trimMat, shadow: false);
            AddBox(parent, railSz, new Vector3(0f, 0.10f, 0f), trimMat, shadow: false);
            if (h >= 1.5f) AddBox(parent, railSz, new Vector3(0f, h * 0.52f, 0f), trimMat, shadow: false);
        }

        private void SyncPowerNodes(List<PlaytestPowerNodeDto> nodes, WorldTerrainSampler terrain)
        {
            _keepStrings.Clear();
            if (nodes != null)
            {
                for (var i = 0; i < nodes.Count; i++)
                {
                    var n = nodes[i];
                    if (string.IsNullOrEmpty(n.Id)) continue;
                    _keepStrings.Add(n.Id);
                    if (!_powerNodes.TryGetValue(n.Id, out var vis)) { vis = CreatePowerVisual(n, terrain); _powerNodes[n.Id] = vis; }
                    var lit = n.Online || n.Powered;
                    if (vis.LastLit == lit) continue;
                    vis.LastLit = lit;
                    if (vis.Light != null) vis.Light.Visible = lit;
                    if (vis.LampHead != null) vis.LampHead.MaterialOverride = lit ? _lampOnMat : _lampOffMat;
                }
            }
            PruneRemoved(_powerNodes, _keepStrings, _removeStrings, v => v.Root.QueueFree());
        }

        private PowerVisual CreatePowerVisual(PlaytestPowerNodeDto n, WorldTerrainSampler terrain)
        {
            var isGen = (n.Kind != null && n.Kind.Contains("gen", StringComparison.OrdinalIgnoreCase)) || (n.Role != null && n.Role.Contains("source", StringComparison.OrdinalIgnoreCase));
            var root = new Node3D { Name = $"PtPower_{n.Id}", Position = new Vector3(n.X, SampleY(terrain, n.X, n.Z), n.Z) };
            _root.AddChild(root);
            var lit = n.Online || n.Powered; MeshInstance3D lamp = null;
            if (isGen) root.AddChild(new MeshInstance3D { Mesh = _genBoxMesh, MaterialOverride = _genMat, Position = new Vector3(0f, 0.425f, 0f), VisibilityRangeEnd = 65f });
            else
            {
                root.AddChild(new MeshInstance3D { Mesh = _poleMesh, MaterialOverride = _poleMat, Position = new Vector3(0f, 1.75f, 0f), VisibilityRangeEnd = 65f });
                lamp = new MeshInstance3D { Mesh = _lampHeadMesh, MaterialOverride = lit ? _lampOnMat : _lampOffMat, Position = new Vector3(0f, 3.55f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 65f };
                root.AddChild(lamp);
            }
            var light = new OmniLight3D { Position = new Vector3(0f, isGen ? 1.05f : 3.35f, 0f), LightColor = isGen ? new Color(1.0f, 0.76f, 0.30f) : new Color(1.0f, 0.88f, 0.62f), LightEnergy = isGen ? 1.1f : 2.0f, OmniRange = isGen ? 5.5f : 10.5f, ShadowEnabled = false, Visible = lit };
            root.AddChild(light);
            return new PowerVisual { Root = root, LampHead = lamp, Light = light, LastLit = lit };
        }

        private void SyncFarmPlots(List<PlaytestFarmPlotDto> plots, PlaytestBaseSnapshot baseSnap, WorldTerrainSampler terrain)
        {
            _keepLongs.Clear();
            if (plots != null)
            {
                var anchor = ResolveBaseAnchor(baseSnap);
                for (var i = 0; i < plots.Count; i++)
                {
                    var p = plots[i];
                    _keepLongs.Add(p.PlotId);
                    var px = anchor.X + 3.2f + (i % 3) * 2.15f;
                    var pz = anchor.Y + 2.2f + (i / 3) * 1.85f;
                    if (!_farmNodes.TryGetValue(p.PlotId, out var vis))
                    {
                        var root = new Node3D { Name = $"PtFarm_{p.PlotId}", Position = new Vector3(px, SampleY(terrain, px, pz), pz) };
                        var bed = new MeshInstance3D { Mesh = _planterMesh, MaterialOverride = _soilMat, Position = new Vector3(0f, 0.11f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 55f };
                        var crop = new MeshInstance3D { Mesh = _cropMesh, MaterialOverride = _sproutMat, Position = new Vector3(0f, 0.38f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 55f, Visible = false };
                        root.AddChild(bed); root.AddChild(crop); _root.AddChild(root);
                        vis = new FarmVisual { Root = root, Bed = bed, Crop = crop };
                        _farmNodes[p.PlotId] = vis;
                    }
                    else if (MathF.Abs(vis.Root.Position.X - px) > 10f || MathF.Abs(vis.Root.Position.Z - pz) > 10f)
                    {
                        vis.Root.Position = new Vector3(px, SampleY(terrain, px, pz), pz);
                    }
                    UpdateFarmVisual(vis, p);
                }
            }
            PruneRemoved(_farmNodes, _keepLongs, _removeLongs, v => v.Root.QueueFree());
        }

        private void UpdateFarmVisual(FarmVisual vis, PlaytestFarmPlotDto p)
        {
            var stage = p.Stage ?? "Empty";
            if (vis.LastStage == stage && vis.LastWatered == p.Watered && vis.LastReady == p.Ready && MathF.Abs(vis.LastProgress - p.Progress01) <= 0.01f)
                return;
            vis.LastStage = stage; vis.LastWatered = p.Watered; vis.LastReady = p.Ready; vis.LastProgress = p.Progress01;
            vis.Bed.MaterialOverride = p.Watered ? _soilWetMat : _soilMat;
            var hasCrop = !string.Equals(stage, "Empty", StringComparison.OrdinalIgnoreCase);
            vis.Crop.Visible = hasCrop;
            if (!hasCrop) return;
            vis.Crop.MaterialOverride = p.Ready ? _matureMat : _sproutMat;
            var s = 0.40f + Math.Clamp(p.Progress01, 0f, 1f) * 0.75f;
            vis.Crop.Scale = new Vector3(s, s, s);
        }

        private void SyncFires(List<PlaytestFireSpotDto> fires, WorldTerrainSampler terrain)
        {
            _keepInts.Clear();
            if (fires != null)
            {
                for (var i = 0; i < fires.Count; i++)
                {
                    var f = fires[i];
                    _keepInts.Add(f.Id);
                    if (!_fireNodes.TryGetValue(f.Id, out var vis))
                    {
                        var y = MathF.Abs(f.Y) > 0.001f ? f.Y : SampleY(terrain, f.X, f.Z);
                        var root = new Node3D { Name = $"PtFire_{f.Id}", Position = new Vector3(f.X, y, f.Z) };
                        root.AddChild(new MeshInstance3D { Mesh = _logMesh, MaterialOverride = _logMat, Position = new Vector3(0f, 0.08f, 0f), Rotation = new Vector3(0f, 0.45f, Mathf.Pi * 0.5f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 50f });
                        root.AddChild(new MeshInstance3D { Mesh = _logMesh, MaterialOverride = _logMat, Position = new Vector3(0f, 0.08f, 0f), Rotation = new Vector3(0f, -0.95f, Mathf.Pi * 0.5f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 50f });
                        var flame = new MeshInstance3D { Mesh = _flameMesh, MaterialOverride = _flameMat, Position = new Vector3(0f, 0.36f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 50f, Visible = f.Lit };
                        var ash = CreateExtinguishedAshDisc(root, f.Lit);
                        var light = new OmniLight3D { Position = new Vector3(0f, 0.85f, 0f), LightColor = new Color(1.0f, 0.54f, 0.18f), LightEnergy = 1.7f, OmniRange = 8.5f, ShadowEnabled = false, Visible = f.Lit };
                        root.AddChild(flame); root.AddChild(light); _root.AddChild(root);
                        vis = new FireVisual { Id = f.Id, Root = root, Flame = flame, AshDisc = ash, Light = light, Lit = f.Lit };
                        _fireNodes[f.Id] = vis;
                        _fireList.Add(vis);
                    }
                    if (vis.Lit != f.Lit)
                    {
                        vis.Lit = f.Lit; vis.Flame.Visible = f.Lit; vis.Light.Visible = f.Lit;
                        if (vis.AshDisc != null) vis.AshDisc.Visible = !f.Lit;
                    }
                }
            }
            PruneRemovedFires();
        }

        private void SyncRecentFx(List<PlaytestFxEventDto> fxList)
        {
            if (fxList == null) return;
            if (_seenFxIds.Count > 512) _seenFxIds.Clear();
            for (var i = 0; i < fxList.Count; i++)
            {
                var ev = fxList[i];
                if (!_seenFxIds.Add(ev.Id)) continue;
                var slot = _fxPool[_fxCursor];
                _fxCursor = (_fxCursor + 1) % FxPoolSize;

                var p1 = new Vector3(ev.X1, ev.Y1, ev.Z1);
                var p2 = new Vector3(ev.X2, ev.Y2, ev.Z2);
                var diff = p2 - p1;
                var len = MathF.Max(0.18f, diff.Length());
                var dir = diff.LengthSquared() > 1e-5f ? diff.Normalized() : Vector3.Forward;
                var up = MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up;
                var right = up.Cross(dir).Normalized();
                var orthoUp = dir.Cross(right).Normalized();

                var isMelee = ev.Kind != null && (ev.Kind.Contains("melee", StringComparison.OrdinalIgnoreCase) || ev.Kind.Contains("slash", StringComparison.OrdinalIgnoreCase));
                var thick = isMelee ? 0.11f : 0.05f;
                slot.BaseColor = isMelee ? new Color(0.90f, 0.16f, 0.22f) : new Color(1.0f, 0.92f, 0.35f);
                slot.Mat.AlbedoColor = new Color(slot.BaseColor.R, slot.BaseColor.G, slot.BaseColor.B, 0.95f);
                slot.Mesh.Transform = new Transform3D(new Basis(right * thick, orthoUp * thick, dir * len), (p1 + p2) * 0.5f);
                slot.Mesh.Visible = true;
                slot.Remaining = FxLifetimeSec;
            }
        }

        private Vector2 ResolveBaseAnchor(PlaytestBaseSnapshot b)
        {
            if (b != null)
            {
                if (b.PlacedPieces != null && b.PlacedPieces.Count > 0) return new Vector2(b.PlacedPieces[0].X, b.PlacedPieces[0].Z);
                if (b.Fires != null && b.Fires.Count > 0) return new Vector2(b.Fires[0].X, b.Fires[0].Z);
                if (b.PowerNodes != null)
                    for (var i = b.PowerNodes.Count - 1; i >= 0; i--)
                        if (b.PowerNodes[i].X * b.PowerNodes[i].X + b.PowerNodes[i].Z * b.PowerNodes[i].Z > 400f)
                            return new Vector2(b.PowerNodes[i].X, b.PowerNodes[i].Z);
            }
            return _campAnchorLatched ? _campAnchorXZ : _anchorXZ;
        }

        private static void PruneRemoved<TKey, TVal>(Dictionary<TKey, TVal> map, HashSet<TKey> keep, List<TKey> scratch, Action<TVal> dispose)
        {
            scratch.Clear();
            foreach (var kv in map) if (!keep.Contains(kv.Key)) scratch.Add(kv.Key);
            for (var i = 0; i < scratch.Count; i++)
                if (map.TryGetValue(scratch[i], out var v)) { dispose(v); map.Remove(scratch[i]); }
        }

        private void InitVehicleAndMountVisuals()
        {
            InitUnifiedVehicleVisual();

            var coatMat = MakeMat(new Color(0.42f, 0.25f, 0.15f), 0.78f, 0.04f);
            var saddleMat = MakeMat(new Color(0.62f, 0.36f, 0.15f), 0.65f, 0.08f);
            var maneMat = MakeMat(new Color(0.15f, 0.11f, 0.09f), 0.88f, 0f);
            _mountRoot = new Node3D { Name = "PlaytestActiveMount", Visible = false };
            AddBox(_mountRoot, new Vector3(0.60f, 0.60f, 1.62f), new Vector3(0f, 1.02f, 0f), coatMat);
            AddBox(_mountRoot, new Vector3(0.28f, 0.68f, 0.34f), new Vector3(0f, 1.44f, 0.72f), coatMat, true, new Vector3(0.42f, 0f, 0f));
            AddBox(_mountRoot, new Vector3(0.24f, 0.28f, 0.52f), new Vector3(0f, 1.70f, 0.98f), coatMat, true, new Vector3(-0.28f, 0f, 0f));
            AddBox(_mountRoot, new Vector3(0.66f, 0.14f, 0.68f), new Vector3(0f, 1.36f, -0.04f), saddleMat);
            AddBox(_mountRoot, new Vector3(0.14f, 0.58f, 0.14f), new Vector3(0f, 0.94f, -0.84f), maneMat, true, new Vector3(-0.26f, 0f, 0f));
            _root.AddChild(_mountRoot);
        }

        private void SyncVehicleAndMountState(PlaytestWorldMetaSnapshot meta, WorldTerrainSampler terrain)
        {
            var inVeh = meta != null && meta.InVehicle;
            var mounted = meta != null && meta.MountedHorse;
            if (inVeh || _hasStarterVehicle) EnsureRealVehicleGlbMesh(_vehicleGlbKind);
            if (inVeh && !_inVehicle)
            {
                _hasStarterVehicle = true;
                _starterVehicleEverDriven = true;
                var keepParkedPose = _vehicleRoot != null && _vehicleRoot.Visible
                    && new Vector2(_vehicleRoot.Position.X - _anchorXZ.X, _vehicleRoot.Position.Z - _anchorXZ.Y).LengthSquared() <= 144f;
                _visualPos = keepParkedPose
                    ? _vehicleRoot.Position
                    : new Vector3(_anchorXZ.X, SampleY(terrain, _anchorXZ.X, _anchorXZ.Y), _anchorXZ.Y);
                _visualYawRad = keepParkedPose ? _vehicleRoot.Rotation.Y : _anchorYawRad;
                _visualPoseInitialized = true;
            }
            else if (mounted && !_mountedHorse)
            {
                _visualPos = new Vector3(_anchorXZ.X, SampleY(terrain, _anchorXZ.X, _anchorXZ.Y), _anchorXZ.Y);
                _visualYawRad = _anchorYawRad; _visualPoseInitialized = true;
            }
            _inVehicle = inVeh; _mountedHorse = mounted;
            if (_vehicleRoot != null) _vehicleRoot.Visible = inVeh || _hasStarterVehicle;
            if (_parkedVehicleLabel != null)
                _parkedVehicleLabel.Visible = !inVeh && _hasStarterVehicle && !_starterVehicleEverDriven && _host?.HideHud != true;
            if (!inVeh) SetVehicleHeadlightsVisible(false);
            if (_mountRoot != null) _mountRoot.Visible = mounted;
            if (inVeh || mounted) ApplyVehicleAndMountTransforms();
        }

        private void UpdateVehicleAndMountPose(float dt)
        {
            if (_externalDriveActive || (!_inVehicle && !_mountedHorse)) return;
            var target = new Vector3(_anchorXZ.X, SampleY(_terrain, _anchorXZ.X, _anchorXZ.Y), _anchorXZ.Y);
            if (!_visualPoseInitialized || _visualPos.DistanceSquaredTo(target) > 400f)
            { _visualPos = target; _visualYawRad = _anchorYawRad; _visualPoseInitialized = true; }
            else
            {
                var blend = 1f - MathF.Exp(-12f * Math.Clamp(dt, 0.001f, 0.1f));
                _visualPos = _visualPos.Lerp(target, blend);
                _visualYawRad = Mathf.LerpAngle(_visualYawRad, _anchorYawRad, blend);
            }
            ApplyVehicleAndMountTransforms();
        }

        private void ApplyVehicleAndMountTransforms()
        {
            var rot = new Vector3(0f, _visualYawRad, 0f);
            if (_inVehicle && _vehicleRoot != null) { _vehicleRoot.Position = _visualPos; _vehicleRoot.Rotation = rot; }
            if (!_mountedHorse || _mountRoot == null) return;
            var bob = MathF.Abs(MathF.Sin(_flickerTime * 5.2f)) * 0.04f;
            _mountRoot.Position = new Vector3(_visualPos.X, _visualPos.Y + bob, _visualPos.Z);
            _mountRoot.Rotation = rot;
        }

        // P7 RimWorld Build Mode: spawns a real grounded wooden/metal constructed piece tinted by BuildQuality with badge.
        public void AddConstructedBlueprintPiece(string pieceId, Vector3 pos, float yawDeg, BuildQuality quality)
        {
            if (_root == null) return;
            var r = GodotBlueprintCatalog.GetRecipe(pieceId);
            var baseY = MathF.Abs(pos.Y) > 0.001f ? pos.Y : SampleY(_terrain, pos.X, pos.Z);
            var sz = r.Size;
            var node = new Node3D { Name = $"ConstructedBp_{++_constructedBlueprintCount}_{r.PieceId}", Position = new Vector3(pos.X, baseY, pos.Z), Rotation = new Vector3(0f, Mathf.DegToRad(yawDeg), 0f) };
            var mainMat = r.UsesMetal
                ? MakeMat(BuildQualityInfo.StructureTint(quality, true), 0.50f, 0.42f)
                : MakeTimberMat(BuildQualityInfo.StructureTint(quality, false).Darkened(0.18f), 0.86f, 0.02f);
            var trimMat = r.UsesMetal ? _poleMat : _woodTrimMat;
            if (string.Equals(r.PieceId, "watchtower", StringComparison.OrdinalIgnoreCase))
            {
                float px = sz.X * 0.42f, pz = sz.Z * 0.42f;
                for (var sx = -1; sx <= 1; sx += 2) for (var szs = -1; szs <= 1; szs += 2)
                    AddBox(node, new Vector3(0.24f, sz.Y, 0.24f), new Vector3(sx * px, sz.Y * 0.5f, szs * pz), mainMat);
                AddBox(node, new Vector3(sz.X, 0.22f, sz.Z), new Vector3(0f, sz.Y - 0.85f, 0f), mainMat);
                AddBox(node, new Vector3(sz.X, 0.18f, 0.14f), new Vector3(0f, sz.Y - 0.12f, pz), trimMat);
                AddBox(node, new Vector3(sz.X, 0.18f, 0.14f), new Vector3(0f, sz.Y - 0.12f, -pz), trimMat);
            }
            else { AddBox(node, sz, new Vector3(0f, sz.Y * 0.5f, 0f), mainMat); AddTimberWallFraming(node, sz.X, sz.Y, sz.Z, trimMat); }
            node.AddChild(new Label3D { Text = $"[{BuildQualityInfo.BadgeLabel(quality)}]", Position = new Vector3(0f, sz.Y + 0.34f, 0f), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FontSize = 18, OutlineSize = 4, Modulate = BuildQualityInfo.BadgeColor(quality), OutlineModulate = new Color(0.04f, 0.05f, 0.07f, 0.92f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 35f });
            _root.AddChild(node);
        }

        private StandardMaterial3D MakeTimberMat(Color col, float rough, float metal) => new()
        { AlbedoColor = col, AlbedoTexture = _timberPlankTex, Uv1Triplanar = true, Uv1Scale = new Vector3(0.55f, 0.55f, 0.55f), Roughness = rough, Metallic = metal };

        private static ImageTexture BuildTimberPlankTexture()
        {
            const int s = 64;
            var img = Image.CreateEmpty(s, s, false, Image.Format.Rgb8);
            for (var y = 0; y < s; y++)
            {
                int plank = y >> 3, localY = y & 7;
                float boardShade = 0.80f + ((plank * 37) % 17) * 0.011f;
                for (var x = 0; x < s; x++)
                {
                    var seam = localY == 0 || ((x + (plank & 1) * 32) & 63) == 0;
                    var grain = MathF.Sin(x * 0.22f + plank * 2.1f) * 0.045f + MathF.Sin(y * 1.35f + x * 0.08f) * 0.03f;
                    var v = seam ? 0.36f : Math.Clamp(boardShade + grain, 0.58f, 0.98f);
                    img.SetPixel(x, y, new Color(v, v * 0.94f, v * 0.85f));
                }
            }
            return ImageTexture.CreateFromImage(img);
        }

        private void AddBox(Node3D parent, Vector3 size, Vector3 pos, Material mat, bool shadow = true, Vector3 rot = default, float visEndM = 65f) =>
            parent.AddChild(new MeshInstance3D { Mesh = _unitBoxMesh, MaterialOverride = mat, Position = pos, Rotation = rot, Scale = size, CastShadow = shadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = visEndM });

        private float SampleY(WorldTerrainSampler terrain, float x, float z) => SampleGroundedY(terrain, x, z);
        private static StandardMaterial3D MakeMat(Color col, float rough, float metal) => new() { AlbedoColor = col, Roughness = rough, Metallic = metal };
        private static StandardMaterial3D MakeEmissiveMat(Color col, float energy) => new() { AlbedoColor = col, EmissionEnabled = true, Emission = col, EmissionEnergyMultiplier = energy, Roughness = 0.25f };
    }
}
