// GodotPlaytestWorldRenderer.Props.cs — Partial adding GodotWalkableSurfaceSampler grounding,
// proximity-gated parked vehicle labels, terrain-conforming concrete front driveway pads,
// overhead power lines, extinguished campfire ash beds, and the 3D lootable supply container.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestWorldRenderer
    {
        private sealed class ParkedExtraVehicle { public int VehicleId; public string Kind; public Node3D Root; public MeshInstance3D Body; public Label3D Label; public Vector3 Pos; public float YawRad; public Aabb LocalAabb; }

        private const float VehicleLabelProximityM = 5.5f;
        private readonly List<MeshInstance3D> _powerLines = new(16), _containerItems = new(6), _drivewayPads = new(4);
        private readonly List<SpotLight3D> _vehicleHeadlights = new(2);
        private readonly List<MeshInstance3D> _vehicleHeadlightLenses = new(2), _vehicleTaillightLenses = new(2);
        private readonly List<ParkedExtraVehicle> _extraParkedVehicles = new(4);

        private ZomberaMain _host;
        private GodotWalkableSurfaceSampler _surfaceSampler;
        private Node3D _containerRoot, _containerLidPivot;
        private MeshInstance3D _containerClasp, _vehicleBodyMeshInst;
        private StandardMaterial3D _vehicleTaillightMat, _drivewayMat;
        private Aabb _vehicleLocalAabb = new(new Vector3(-0.95f, 0.05f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f));
        private Label3D _parkedVehicleLabel, _proxVehicleLabel; // _parkedVehicleLabel kept null so SyncVehicleAndMountState never forces permanent visibility
        private CylinderMesh _ashDiscMesh;
        private StandardMaterial3D _wireMat, _ashMat, _crateBodyMat, _crateTrimMat, _crateOpenMat, _crateClaspMat, _crateLootMat;
        private string _vehicleGlbKind = "svp_sedan1";
        private bool _externalDriveActive, _vehicleGlbLoaded, _hasStarterVehicle, _starterVehicleEverDriven, _wasDrivingCar, _g34BodySuppressed, _containerOpened;
        private int _lastPowerLineHash = -1, _lastLootCount = -1, _initialLootCount = -1, _activeVisualVehicleId;
        private float _shadowCullAccum;

        public int RenderedPieceCount => _pieceNodes.Count;
        public int RenderedPowerNodeCount => _powerNodes.Count;
        public int RenderedPowerLineCount => _powerLines.Count;
        public int RenderedFarmPlotCount => _farmNodes.Count;
        public int RenderedFireCount => _fireNodes.Count;
        public int RenderedLitFireCount => CountLitFires();
        public bool IsLootContainerOpen => _containerOpened;
        public int RenderedContainerLootCount => Math.Max(0, _lastLootCount);
        public int SurfaceSamplerTriangles => _surfaceSampler?.IndexedTriangleCount ?? 0;
        public Aabb ActiveVehicleLocalAabb => _vehicleLocalAabb;
        public Node3D VisualRoot => _root;
        public void SetSurfaceSampler(GodotWalkableSurfaceSampler sampler) => _surfaceSampler = sampler;

        public static string ResolveVehicleGlbKind(string vehicleClass)
        {
            if (string.IsNullOrWhiteSpace(vehicleClass)) return "svp_sedan1";
            if (vehicleClass.Contains("SUV", StringComparison.OrdinalIgnoreCase)
                || vehicleClass.Contains("4x4", StringComparison.OrdinalIgnoreCase)
                || vehicleClass.Contains("Jeep", StringComparison.OrdinalIgnoreCase))
                return "svp_jeep1";
            return "svp_sedan1";
        }

        public void ClearStarterVehicles(GodotMountedDrivingController driveCtrl = null)
        {
            _hasStarterVehicle = false; _starterVehicleEverDriven = false; _activeVisualVehicleId = 0;
            if (_vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && !_inVehicle) _vehicleRoot.Visible = false;
            if (_proxVehicleLabel != null && GodotObject.IsInstanceValid(_proxVehicleLabel)) _proxVehicleLabel.Visible = false;
            for (var i = 0; i < _extraParkedVehicles.Count; i++)
                if (_extraParkedVehicles[i].Root != null && GodotObject.IsInstanceValid(_extraParkedVehicles[i].Root)) _extraParkedVehicles[i].Root.QueueFree();
            _extraParkedVehicles.Clear();
            for (var i = 0; i < _drivewayPads.Count; i++)
                if (_drivewayPads[i] != null && GodotObject.IsInstanceValid(_drivewayPads[i])) _drivewayPads[i].QueueFree();
            _drivewayPads.Clear();
            driveCtrl?.ClearRegisteredVehicle();
        }

        public void AddStarterDrivewayPad(in ResolvedDrivewayPad pad)
        {
            if (!pad.Valid || _root == null || !GodotObject.IsInstanceValid(_root)) return;
            var mesh = GodotGameStartApplier.BuildDrivewaySlabMesh(in pad, _terrain ?? _host?.WorldScene?.Terrain, _surfaceSampler);
            if (mesh == null) return;
            var mi = new MeshInstance3D { Name = $"StarterDrivewayPad_{_drivewayPads.Count}", Mesh = mesh, MaterialOverride = _drivewayMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 160f };
            _root.AddChild(mi); _drivewayPads.Add(mi);
        }

        public void RegisterStarterVehicle(ResolvedOwnedVehicle v, float groundY, GodotMountedDrivingController driveCtrl)
        {
            if (v == null || _vehicleRoot == null || !GodotObject.IsInstanceValid(_vehicleRoot)) return;
            _vehicleGlbKind = ResolveVehicleGlbKind(v.VehicleClass);
            _vehicleGlbLoaded = false;
            EnsureRealVehicleGlbMesh(_vehicleGlbKind);

            var pos = new Vector3(v.X, groundY, v.Z);
            _vehicleRoot.Position = pos; _vehicleRoot.Rotation = new Vector3(0f, v.YawRad, 0f); _vehicleRoot.Visible = true;
            _hasStarterVehicle = true; _starterVehicleEverDriven = false;
            _visualPos = pos; _visualYawRad = v.YawRad; _visualPoseInitialized = true;
            SetVehicleHeadlightsVisible(false);

            if (_proxVehicleLabel != null && GodotObject.IsInstanceValid(_proxVehicleLabel))
            { _proxVehicleLabel.Text = $"{v.VehicleClass.ToUpperInvariant()} ({v.FuelPct}% FUEL)"; _proxVehicleLabel.Visible = false; }
            driveCtrl?.EnsureCollisionContext(_host?.AssetPaths?.SceneJsonPath, _host?.WorldScene?.Buildings);
            _activeVisualVehicleId = driveCtrl?.RegisterOwnedParkedVehicle(pos, v.YawRad, _vehicleGlbKind, v.VehicleClass, v.FuelPct, isPrimary: true) ?? 0;
            SuppressDuplicateG34VehicleVisual();
        }

        public void AddExtraParkedVehicle(ResolvedOwnedVehicle v, float groundY)
        {
            if (v == null || _root == null || !GodotObject.IsInstanceValid(_root)) return;
            var kind = ResolveVehicleGlbKind(v.VehicleClass);
            var pos = new Vector3(v.X, groundY, v.Z);
            var driveCtrl = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.DriveController;
            var vehId = driveCtrl?.RegisterOwnedParkedVehicle(pos, v.YawRad, kind, v.VehicleClass, v.FuelPct, isPrimary: false) ?? 0;
            UpsertParkedExtraVisual(vehId, kind, $"{v.VehicleClass.ToUpperInvariant()} ({v.FuelPct}% FUEL)", pos, v.YawRad, 0f, 0f, visible: true);
        }

        public void PrepareEnterVehicleVisual(GodotMountedDrivingController drive)
        {
            if (drive == null) return;
            SyncActiveVehicleVisualSwap(drive);
            if (_vehicleRoot == null || !GodotObject.IsInstanceValid(_vehicleRoot)) return;
            _hasStarterVehicle = true;
            _vehicleRoot.Position = drive.Position;
            _vehicleRoot.Rotation = new Vector3(drive.PitchRad, drive.YawRad, drive.RollRad);
            _vehicleRoot.Visible = true;
        }

        private void SyncActiveVehicleVisualSwap(GodotMountedDrivingController drive)
        {
            if (drive == null || drive.ActiveVehicleId <= 0 || drive.ActiveVehicleId == _activeVisualVehicleId) return;
            if (_activeVisualVehicleId > 0 && drive.FindParkedById(_activeVisualVehicleId) is { } prev)
                UpsertParkedExtraVisual(prev.Id, prev.Kind, $"{prev.DisplayName} ({prev.FuelPct:F0}% FUEL)", prev.Position, prev.YawRad, prev.PitchRad, prev.RollRad, visible: true);
            for (var i = 0; i < _extraParkedVehicles.Count; i++)
                if (_extraParkedVehicles[i].VehicleId == drive.ActiveVehicleId && _extraParkedVehicles[i].Root != null && GodotObject.IsInstanceValid(_extraParkedVehicles[i].Root))
                { _extraParkedVehicles[i].Root.Visible = false; if (_extraParkedVehicles[i].Label != null) _extraParkedVehicles[i].Label.Visible = false; }
            _activeVisualVehicleId = drive.ActiveVehicleId;
            if (!string.Equals(_vehicleGlbKind, drive.ActiveVehicleKind, StringComparison.OrdinalIgnoreCase))
            { _vehicleGlbKind = drive.ActiveVehicleKind; _vehicleGlbLoaded = false; EnsureRealVehicleGlbMesh(_vehicleGlbKind); }
            if (_proxVehicleLabel != null && GodotObject.IsInstanceValid(_proxVehicleLabel))
                _proxVehicleLabel.Text = $"{drive.ActiveVehicleDisplayName} ({drive.ActiveFuelPct:F0}% FUEL)";
        }

        private void UpsertParkedExtraVisual(int vehId, string kind, string labelText, Vector3 pos, float yaw, float pitch, float roll, bool visible)
        {
            if (_root == null || !GodotObject.IsInstanceValid(_root)) return;
            for (var i = 0; i < _extraParkedVehicles.Count; i++)
            {
                var ev = _extraParkedVehicles[i];
                if (vehId <= 0 || ev.VehicleId != vehId || ev.Root == null || !GodotObject.IsInstanceValid(ev.Root)) continue;
                ev.Pos = pos; ev.YawRad = yaw;
                ev.Root.Transform = new Transform3D(Basis.FromEuler(new Vector3(pitch, yaw, roll)), pos);
                ev.Root.Visible = visible;
                if (ev.Label != null) { ev.Label.Text = labelText; if (!visible) ev.Label.Visible = false; }
                return;
            }
            var mesh = LoadVehicleGlbMesh(kind, out var bottomY, out _);
            if (mesh == null) return;
            var root = new Node3D { Name = $"ParkedVehicle_{vehId}_{_extraParkedVehicles.Count}", Transform = new Transform3D(Basis.FromEuler(new Vector3(pitch, yaw, roll)), pos), Visible = visible };
            var body = new MeshInstance3D { Name = "Body", Mesh = mesh, Position = new Vector3(0f, -bottomY + 0.03f, 0f), VisibilityRangeEnd = 110f };
            var lbl = CreateParkedVehicleLabel(labelText);
            root.AddChild(body); root.AddChild(lbl); _root.AddChild(root);
            var extraAabb = GodotVehicleLampAnchors.GetVisualLocalAabb(root, new Aabb(new Vector3(-0.95f, 0.03f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f)));
            _extraParkedVehicles.Add(new ParkedExtraVehicle { VehicleId = vehId, Kind = kind, Root = root, Body = body, Label = lbl, Pos = pos, YawRad = yaw, LocalAabb = extraAabb });
        }

        public bool TryGetStarterVehicleObb(out Vector3 pos, out Basis basis, out Aabb localAabb)
        {
            if (_hasStarterVehicle && _vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && _vehicleRoot.Visible)
            { pos = _vehicleRoot.Position; basis = _vehicleRoot.Transform.Basis; localAabb = _vehicleLocalAabb; return true; }
            pos = Vector3.Zero; basis = Basis.Identity; localAabb = _vehicleLocalAabb;
            return false;
        }

        public bool ResolveK9ExtraVehiclesPushout(ref Vector3 k9Pos)
        {
            var moved = false;
            for (var i = 0; i < _extraParkedVehicles.Count; i++)
            {
                var ev = _extraParkedVehicles[i];
                if (ev.Root == null || !GodotObject.IsInstanceValid(ev.Root) || !ev.Root.Visible) continue;
                if (GodotVehicleLampAnchors.TryPushOutOfVehicleObb(ref k9Pos, ev.Root.Position, ev.Root.Transform.Basis, ev.LocalAabb)) moved = true;
            }
            return moved;
        }

        public bool TryFindNearestDrivableVehicle(Vector3 playerPos, float maxDistM, out Vector3 vehPos, out float vehYaw)
        {
            var drv = (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.DriveController;
            if (drv != null && drv.TryFindNearestEnterableVehicle(new Vector2(playerPos.X, playerPos.Z), playerPos.Y, maxDistM, _host?.LastFrame?.Cars, _host?.AutonomousTraffic?.Agents, _surfaceSampler, out var cand))
            { vehPos = cand.Position; vehYaw = cand.YawRad; return true; }
            vehPos = Vector3.Zero; vehYaw = 0f; return false;
        }

        public void ApplyDrivenPose(GodotMountedDrivingController drive)
        {
            drive?.EnsureCollisionContext(_host?.AssetPaths?.SceneJsonPath, _host?.WorldScene?.Buildings);
            SuppressDuplicateG34VehicleVisual();
            _externalDriveActive = drive != null && drive.IsActive;
            if (drive != null && drive.ShouldHideSeatedPlayer) { ApplyActiveCarPose(drive); return; }
            if (_wasDrivingCar) HandleCarExitTransition(drive);
            if (drive == null || !drive.IsHorseMounted || _mountRoot == null) return;
            var pos = drive.Position;
            var bob = drive.SpeedKmh > 1.5f ? MathF.Abs(MathF.Sin(_flickerTime * (drive.IsBoosting ? 11f : 7f))) * 0.08f : 0f;
            _mountRoot.Transform = new Transform3D(Basis.FromEuler(new Vector3(drive.PitchRad, drive.YawRad, drive.RollRad)), new Vector3(pos.X, pos.Y + bob, pos.Z));
        }

        private void ApplyActiveCarPose(GodotMountedDrivingController drive)
        {
            _wasDrivingCar = true; _hasStarterVehicle = true; _starterVehicleEverDriven = true;
            SyncActiveVehicleVisualSwap(drive);
            EnsureRealVehicleGlbMesh(_vehicleGlbKind);
            var pos = drive.Position;
            var groundedPos = new Vector3(pos.X, pos.Y + drive.SlopeWheelLiftM, pos.Z);
            var basis = Basis.FromEuler(new Vector3(drive.PitchRad, drive.YawRad, drive.RollRad));
            var simHour = _host?.LastFrame?.SimHours ?? 10.5f;
            var headlightsOn = drive.HeadlightsOn || simHour < 6.5f || simHour >= 18.5f;
            if (_vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot))
            {
                _vehicleRoot.Visible = true; _vehicleRoot.Transform = new Transform3D(basis, groundedPos);
                GodotVehicleLampAnchors.SetLampRigState(_vehicleHeadlights, _vehicleHeadlightLenses, _vehicleTaillightLenses, _vehicleTaillightMat,
                    headlightsOn, taillightsOn: headlightsOn || drive.IsBraking, braking: drive.IsBraking);
            }
            if (_proxVehicleLabel != null && GodotObject.IsInstanceValid(_proxVehicleLabel)) _proxVehicleLabel.Visible = false;
            var playerRoot = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (playerRoot != null && GodotObject.IsInstanceValid(playerRoot)) { playerRoot.GlobalPosition = pos; playerRoot.Visible = false; }
            if (_host?.LastFrame?.Player is { } lp) { lp.X = pos.X; lp.Y = pos.Y; lp.Z = pos.Z; }

            var g34 = _host?.VehiclePhysics?.State;
            if (g34 == null) return;
            g34.Kinematics.X = pos.X; g34.Kinematics.Z = pos.Z; g34.Kinematics.Yaw = drive.YawRad; g34.WorldY = pos.Y;
            g34.Kinematics.ForwardSpeed = Math.Clamp(drive.SpeedMps, -6f, drive.IsNearBuildingOrColliding ? 8.0f : 10.8f);
            g34.Kinematics.LateralSpeed = 0f;
        }

        private void HandleCarExitTransition(GodotMountedDrivingController drive)
        {
            _wasDrivingCar = false; _hasStarterVehicle = true;
            SetVehicleHeadlightsVisible(false);
            if (_vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && drive != null)
            {
                var p = drive.HasRegisteredVehicle ? drive.RegisteredVehiclePos : drive.Position;
                var y = MathF.Max(p.Y, SampleGroundedY(_terrain, p.X, p.Z)) + drive.SlopeWheelLiftM;
                var basis = Basis.FromEuler(new Vector3(drive.RegisteredVehiclePitchRad, drive.RegisteredVehicleYawRad, drive.RegisteredVehicleRollRad));
                _vehicleRoot.Transform = new Transform3D(basis, new Vector3(p.X, y, p.Z)); _vehicleRoot.Visible = true;
            }
            if (_proxVehicleLabel != null && GodotObject.IsInstanceValid(_proxVehicleLabel))
            { if (drive != null) _proxVehicleLabel.Text = $"{drive.ActiveVehicleDisplayName} ({drive.ActiveFuelPct:F0}% FUEL)"; _proxVehicleLabel.Visible = false; }
            if (drive == null || !drive.JustExitedVehicle) return;

            var ex = drive.LastExitPosition;
            var exitGrounded = new Vector3(ex.X, SampleGroundedY(_terrain, ex.X, ex.Z), ex.Z);
            var playerRoot = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (playerRoot != null && GodotObject.IsInstanceValid(playerRoot))
            { playerRoot.GlobalPosition = exitGrounded; playerRoot.Visible = _host?.CameraController?.ControlMode != GodotCameraControlMode.FirstPerson; }
            if (_host?.LastFrame?.Player is { } lp) { lp.X = exitGrounded.X; lp.Y = exitGrounded.Y; lp.Z = exitGrounded.Z; }
            _host?.SimHost?.Step(new GameSimStepRequest { Ticks = 1, FocusMode = "player", FocusX = exitGrounded.X, FocusZ = exitGrounded.Z, TeleportPlayerX = exitGrounded.X, TeleportPlayerZ = exitGrounded.Z });
        }

        private void InitUnifiedVehicleVisual()
        {
            _vehicleRoot = new Node3D { Name = "PlaytestActiveVehicle", Visible = false };
            _vehicleBodyMeshInst = new MeshInstance3D { Name = "VehicleGlbBody", CastShadow = GeometryInstance3D.ShadowCastingSetting.On, VisibilityRangeEnd = 140f };
            _vehicleRoot.AddChild(_vehicleBodyMeshInst);
            GodotVehicleLampAnchors.CreateStarterLampRig(_vehicleRoot, _vehicleHeadlights, _vehicleHeadlightLenses, _vehicleTaillightLenses, out _vehicleTaillightMat);
            var defaultSpec = GodotVehicleLampAnchors.ComputeAnchors(_vehicleLocalAabb);
            GodotVehicleLampAnchors.ApplyAnchorsToRig(in defaultSpec, _vehicleHeadlights, _vehicleHeadlightLenses, _vehicleTaillightLenses);
            _parkedVehicleLabel = null;
            _proxVehicleLabel = CreateParkedVehicleLabel("SEDAN (50% FUEL)");
            _vehicleRoot.AddChild(_proxVehicleLabel); _root.AddChild(_vehicleRoot);
            EnsureRealVehicleGlbMesh(_vehicleGlbKind);
            SuppressDuplicateG34VehicleVisual();
        }

        private void EnsureRealVehicleGlbMesh(string preferredKind)
        {
            if (_vehicleGlbLoaded || _vehicleBodyMeshInst == null || !GodotObject.IsInstanceValid(_vehicleBodyMeshInst)) return;
            var mesh = LoadVehicleGlbMesh(preferredKind, out var bottomY, out var boundsSize);
            if (mesh == null) return;
            var minY = MathF.Min(bottomY, mesh.GetAabb().Position.Y);
            _vehicleBodyMeshInst.Mesh = mesh; _vehicleBodyMeshInst.MaterialOverride = null;
            _vehicleBodyMeshInst.Position = new Vector3(0f, -minY + 0.05f, 0f);
            var fallback = new Aabb(new Vector3(-boundsSize.X * 0.5f, 0.05f, -boundsSize.Z * 0.5f), boundsSize);
            _vehicleLocalAabb = GodotVehicleLampAnchors.GetVisualLocalAabb(_vehicleRoot, fallback);
            var lampSpec = GodotVehicleLampAnchors.ComputeAnchors(_vehicleLocalAabb);
            GodotVehicleLampAnchors.ApplyAnchorsToRig(in lampSpec, _vehicleHeadlights, _vehicleHeadlightLenses, _vehicleTaillightLenses);
            _vehicleGlbLoaded = true;
        }

        private ArrayMesh LoadVehicleGlbMesh(string preferredKind, out float bottomY, out Vector3 boundsSize)
        {
            if (_host?.Subsystems?.ActorSystem is GodotRealActorSystem actorSys)
            {
                var mesh = actorSys.GetVehicleMesh(preferredKind, out bottomY, out boundsSize)
                    ?? actorSys.GetVehicleMesh("svp_sedan1", out bottomY, out boundsSize)
                    ?? actorSys.GetVehicleMesh("svp_car1", out bottomY, out boundsSize);
                if (mesh != null) return mesh;
            }
            var glbPath = _host?.AssetPaths?.VehicleGlbPath;
            if (!string.IsNullOrEmpty(glbPath) && System.IO.File.Exists(glbPath))
                return GodotGlbMeshExtractor.ExtractMergedMesh(glbPath, out bottomY, out boundsSize, out _);
            bottomY = 0f; boundsSize = new Vector3(1.9f, 1.45f, 4.1f);
            return null;
        }

        private void SuppressDuplicateG34VehicleVisual()
        {
            if (_g34BodySuppressed || _host == null) return;
            var rig = _host.GetNodeOrNull<Node3D>("VehiclePhysicsG34");
            if (rig == null || !GodotObject.IsInstanceValid(rig)) return;
            HideChildIfPresent(rig, "Body"); HideChildIfPresent(rig, "HeadlightL"); HideChildIfPresent(rig, "HeadlightR");
            for (var i = 0; i < 4; i++) HideChildIfPresent(rig, $"Wheel{i}");
            _g34BodySuppressed = true;
        }

        private static void HideChildIfPresent(Node3D parent, string childName)
        { if (parent.GetNodeOrNull<Node3D>(childName) is { } node && GodotObject.IsInstanceValid(node)) node.Visible = false; }

        private void SetVehicleHeadlightsVisible(bool visible) =>
            GodotVehicleLampAnchors.SetLampRigState(_vehicleHeadlights, _vehicleHeadlightLenses, _vehicleTaillightLenses, _vehicleTaillightMat, visible, visible, braking: false);

        private static Label3D CreateParkedVehicleLabel(string text) => new()
        {
            Name = "ParkedVehicleLabel", Text = text, Position = new Vector3(0f, 1.82f, 0f), Visible = false,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.00046f,
            FontSize = 20, OutlineSize = 6, Modulate = new Color(0.98f, 0.86f, 0.42f, 0.95f),
            OutlineModulate = new Color(0.04f, 0.04f, 0.06f, 0.95f), NoDepthTest = false, Shaded = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 7.0f
        };

        private void UpdateParkedVehicleLabelsProximity()
        {
            var hideAll = _inVehicle || _externalDriveActive || _host?.HideHud == true || GodotNpcDialogueOverlay.AnyFullBleedPanelOpen;
            var los = _host?.TacticalVision;
            var clipIndoor = !_inVehicle && !_externalDriveActive && los != null && los.IsVisionFilterActive && los.IsObserverIndoors;
            var pRoot = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            var px = pRoot != null && GodotObject.IsInstanceValid(pRoot) ? pRoot.GlobalPosition.X : _anchorXZ.X;
            var pz = pRoot != null && GodotObject.IsInstanceValid(pRoot) ? pRoot.GlobalPosition.Z : _anchorXZ.Y;

            var starterRootOk = _hasStarterVehicle && _vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && _vehicleRoot.Visible;
            var starterLosOk = !clipIndoor || (starterRootOk && los.IsPointVisible(_vehicleRoot.Position.X, _vehicleRoot.Position.Z, 0.35f));
            if (_vehicleBodyMeshInst != null && GodotObject.IsInstanceValid(_vehicleBodyMeshInst) && _vehicleBodyMeshInst.Visible != starterLosOk) _vehicleBodyMeshInst.Visible = starterLosOk;
            if (_vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot)) UpdateProximityVehicleLabel(_proxVehicleLabel, _vehicleRoot.Position, px, pz, !hideAll && starterRootOk && starterLosOk);
            for (var i = 0; i < _extraParkedVehicles.Count; i++)
            {
                var ev = _extraParkedVehicles[i];
                var evLosOk = !clipIndoor || los.IsPointVisible(ev.Pos.X, ev.Pos.Z, 0.35f);
                if (ev.Body != null && GodotObject.IsInstanceValid(ev.Body) && ev.Body.Visible != evLosOk) ev.Body.Visible = evLosOk;
                UpdateProximityVehicleLabel(ev.Label, ev.Pos, px, pz, !hideAll && evLosOk && ev.Root != null && GodotObject.IsInstanceValid(ev.Root) && ev.Root.Visible);
            }
        }

        private static void UpdateProximityVehicleLabel(Label3D lbl, Vector3 carPos, float px, float pz, bool eligible)
        {
            if (lbl == null || !GodotObject.IsInstanceValid(lbl)) return;
            if (!eligible) { if (lbl.Visible) lbl.Visible = false; return; }
            float dx = carPos.X - px, dz = carPos.Z - pz, d2 = dx * dx + dz * dz;
            if (d2 > VehicleLabelProximityM * VehicleLabelProximityM) { if (lbl.Visible) lbl.Visible = false; return; }
            var alpha = Math.Clamp((VehicleLabelProximityM - MathF.Sqrt(d2)) / 1.4f, 0.08f, 1.0f);
            lbl.Visible = true; lbl.Modulate = new Color(0.98f, 0.86f, 0.42f, alpha); lbl.OutlineModulate = new Color(0.04f, 0.04f, 0.06f, alpha);
        }

        public void MarkContainerOpened(bool opened) { _containerOpened = opened; UpdateLootContainerLidPose(); }

        private void InitPropVisualAssets()
        {
            _ashDiscMesh = new CylinderMesh { TopRadius = 0.44f, BottomRadius = 0.50f, Height = 0.04f, RadialSegments = 10 };
            _wireMat = MakeMat(new Color(0.11f, 0.12f, 0.14f), 0.72f, 0.35f);
            _ashMat = MakeMat(new Color(0.16f, 0.15f, 0.14f), 0.96f, 0f);
            _crateBodyMat = MakeMat(new Color(0.32f, 0.25f, 0.17f), 0.80f, 0.10f);
            _crateTrimMat = MakeMat(new Color(0.24f, 0.27f, 0.30f), 0.45f, 0.52f);
            _crateOpenMat = MakeMat(new Color(0.20f, 0.22f, 0.24f), 0.75f, 0.15f);
            _crateClaspMat = MakeEmissiveMat(new Color(0.96f, 0.72f, 0.22f), 1.6f);
            _crateLootMat = MakeMat(new Color(0.55f, 0.44f, 0.26f), 0.72f, 0.08f);
            _drivewayMat = GodotGameStartApplier.BuildDrivewayConcreteMat();
        }

        private float SampleGroundedY(WorldTerrainSampler terrain, float x, float z) =>
            _surfaceSampler != null ? _surfaceSampler.SampleGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);

        private MeshInstance3D CreateExtinguishedAshDisc(Node3D fireRoot, bool lit)
        {
            var ash = new MeshInstance3D { Name = "FireAshRing", Mesh = _ashDiscMesh, MaterialOverride = _ashMat, Position = new Vector3(0f, 0.02f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 45f, Visible = !lit };
            fireRoot.AddChild(ash);
            return ash;
        }

        private void SyncPowerLines(List<PlaytestPowerNodeDto> nodes, WorldTerrainSampler terrain)
        {
            var count = nodes?.Count ?? 0;
            var hash = ComputePowerTopologyHash(nodes);
            if (hash == _lastPowerLineHash) return;
            _lastPowerLineHash = hash;
            for (var i = 0; i < _powerLines.Count; i++) if (GodotObject.IsInstanceValid(_powerLines[i])) _powerLines[i].QueueFree();
            _powerLines.Clear();
            if (count < 2) return;
            for (var i = 0; i < count; i++)
            {
                var src = nodes[i];
                if (!IsPowerSourceNode(src)) continue;
                var p1 = new Vector3(src.X, SampleGroundedY(terrain, src.X, src.Z) + 0.92f, src.Z);
                for (var j = 0; j < count; j++)
                {
                    if (i == j || IsPowerSourceNode(nodes[j])) continue;
                    var p2 = new Vector3(nodes[j].X, SampleGroundedY(terrain, nodes[j].X, nodes[j].Z) + 3.42f, nodes[j].Z);
                    if (p1.DistanceTo(p2) <= 45f) AddPowerLineSpan(p1, p2);
                }
            }
        }

        private void AddPowerLineSpan(Vector3 a, Vector3 b)
        {
            var diff = b - a; var len = MathF.Max(0.15f, diff.Length()); var dir = diff / len;
            var right = (MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up).Cross(dir).Normalized();
            var line = new MeshInstance3D { Name = $"PtPowerLine_{_powerLines.Count}", Mesh = _unitBoxMesh, MaterialOverride = _wireMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 65f, Transform = new Transform3D(new Basis(right * 0.045f, dir.Cross(right).Normalized() * 0.045f, dir * len), (a + b) * 0.5f) };
            _root.AddChild(line); _powerLines.Add(line);
        }

        private void SyncLootContainer(PlaytestInventorySnapshot inv, PlaytestBaseSnapshot baseSnap, WorldTerrainSampler terrain)
        {
            var lootCount = inv?.NearbyLoot?.Count ?? 0;
            if (_initialLootCount < 0 && lootCount > 0) _initialLootCount = lootCount;
            if (_initialLootCount > 0 && lootCount < _initialLootCount) _containerOpened = true;
            if (_initialLootCount > 0 && lootCount >= _initialLootCount && _lastLootCount >= 0 && lootCount > _lastLootCount) _containerOpened = false;
            EnsureLootContainerNode(baseSnap, terrain);
            if (_lastLootCount == lootCount) return;
            _lastLootCount = lootCount;
            for (var i = 0; i < _containerItems.Count; i++) _containerItems[i].Visible = i < lootCount;
            UpdateLootContainerLidPose();
        }

        private void EnsureLootContainerNode(PlaytestBaseSnapshot baseSnap, WorldTerrainSampler terrain)
        {
            var anchor = ResolveBaseAnchor(baseSnap);
            float cx = anchor.X - 2.6f, cz = anchor.Y + 2.4f, cy = SampleGroundedY(terrain, cx, cz);
            if (_containerRoot != null)
            { if (MathF.Abs(_containerRoot.Position.X - cx) > 10f || MathF.Abs(_containerRoot.Position.Z - cz) > 10f) _containerRoot.Position = new Vector3(cx, cy, cz); return; }
            _containerRoot = new Node3D { Name = "PtLootContainer", Position = new Vector3(cx, cy, cz) };
            AddBox(_containerRoot, new Vector3(1.18f, 0.62f, 0.74f), new Vector3(0f, 0.31f, 0f), _crateBodyMat, shadow: true, visEndM: 55f);
            AddBox(_containerRoot, new Vector3(1.22f, 0.08f, 0.78f), new Vector3(0f, 0.05f, 0f), _crateTrimMat, shadow: false, visEndM: 45f);
            _containerClasp = new MeshInstance3D { Name = "LootClasp", Mesh = _unitBoxMesh, MaterialOverride = _crateClaspMat, Position = new Vector3(0f, 0.54f, 0.39f), Scale = new Vector3(0.22f, 0.14f, 0.06f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 45f };
            _containerRoot.AddChild(_containerClasp);
            _containerLidPivot = new Node3D { Name = "LootLidPivot", Position = new Vector3(0f, 0.62f, -0.37f) };
            AddBox(_containerLidPivot, new Vector3(1.22f, 0.10f, 0.78f), new Vector3(0f, 0.05f, 0.37f), _crateTrimMat, shadow: false, visEndM: 45f);
            _containerRoot.AddChild(_containerLidPivot);
            for (var i = 0; i < 6; i++)
            {
                int col = i % 3, row = i / 3;
                var itemBox = new MeshInstance3D { Name = $"LootPack_{i}", Mesh = _unitBoxMesh, MaterialOverride = _crateLootMat, Position = new Vector3(-0.32f + col * 0.32f, 0.50f + row * 0.14f, -0.10f + row * 0.20f), Scale = new Vector3(0.24f, 0.14f, 0.22f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 45f };
                _containerRoot.AddChild(itemBox); _containerItems.Add(itemBox);
            }
            _root.AddChild(_containerRoot);
        }

        private void PruneRemovedFires()
        {
            _removeInts.Clear();
            foreach (var kv in _fireNodes) if (!_keepInts.Contains(kv.Key)) _removeInts.Add(kv.Key);
            for (var i = 0; i < _removeInts.Count; i++)
                if (_fireNodes.TryGetValue(_removeInts[i], out var v)) { _fireList.Remove(v); v.Root.QueueFree(); _fireNodes.Remove(_removeInts[i]); }
        }

        private void UpdatePropShadowCulling(float dt)
        {
            UpdateParkedVehicleLabelsProximity();
            if ((_shadowCullAccum += dt) < 0.35f) return;
            _shadowCullAccum = 0f;
            var cam = _host?.CameraController?.Camera;
            if (cam == null || !GodotObject.IsInstanceValid(cam)) return;
            var camPos = cam.GlobalPosition; const float cutSq = 40f * 40f;
            for (var i = 0; i < _extraParkedVehicles.Count; i++) SetShadowByDist(_extraParkedVehicles[i].Body, _extraParkedVehicles[i].Pos, camPos, cutSq);
            foreach (var kv in _pieceNodes) if (kv.Value.GetChildCount() > 0 && kv.Value.GetChild(0) is MeshInstance3D m) SetShadowByDist(m, kv.Value.Position, camPos, cutSq);
            foreach (var kv in _powerNodes) if (kv.Value.Root.GetChildCount() > 0 && kv.Value.Root.GetChild(0) is MeshInstance3D m) SetShadowByDist(m, kv.Value.Root.Position, camPos, cutSq);
            if (_containerRoot != null && GodotObject.IsInstanceValid(_containerRoot) && _containerRoot.GetChildCount() > 0 && _containerRoot.GetChild(0) is MeshInstance3D cm)
                SetShadowByDist(cm, _containerRoot.Position, camPos, cutSq);
        }

        private static void SetShadowByDist(MeshInstance3D mi, Vector3 pos, Vector3 camPos, float cutSq)
        {
            if (mi == null || !GodotObject.IsInstanceValid(mi)) return;
            var want = pos.DistanceSquaredTo(camPos) <= cutSq ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            if (mi.CastShadow != want) mi.CastShadow = want;
        }

        private void UpdateLootContainerLidPose()
        {
            if (_containerLidPivot != null) _containerLidPivot.Rotation = new Vector3(_containerOpened ? Mathf.DegToRad(-72f) : 0f, 0f, 0f);
            if (_containerClasp != null) _containerClasp.MaterialOverride = _containerOpened ? _crateOpenMat : _crateClaspMat;
        }

        private int CountLitFires() { var lit = 0; for (var i = 0; i < _fireList.Count; i++) if (_fireList[i].Lit) lit++; return lit; }
        private static bool IsPowerSourceNode(PlaytestPowerNodeDto n) =>
            (n.Kind != null && n.Kind.Contains("gen", StringComparison.OrdinalIgnoreCase)) || (n.Role != null && n.Role.Contains("source", StringComparison.OrdinalIgnoreCase));

        private static int ComputePowerTopologyHash(List<PlaytestPowerNodeDto> nodes)
        {
            if (nodes == null) return 0;
            unchecked { var h = nodes.Count * 397; for (var i = 0; i < nodes.Count; i++) h = (h * 31) ^ (nodes[i].Id?.GetHashCode() ?? 0) ^ (int)(nodes[i].X * 10f) ^ ((int)(nodes[i].Z * 10f) << 8); return h; }
        }
    }
}
