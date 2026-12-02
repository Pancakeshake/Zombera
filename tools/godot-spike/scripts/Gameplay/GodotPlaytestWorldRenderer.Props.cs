// GodotPlaytestWorldRenderer.Props.cs — Partial adding GodotWalkableSurfaceSampler grounding,
// overhead power lines connecting generators to loads, extinguished campfire ash beds, and
// a grounded 3D lootable supply container whose hinged lid opens as items are looted.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotPlaytestWorldRenderer
    {
        private sealed class ParkedExtraVehicle { public Node3D Root; public MeshInstance3D Body; public Vector3 Pos; public float YawRad; public Aabb LocalAabb; }

        private readonly List<MeshInstance3D> _powerLines = new(16);
        private readonly List<MeshInstance3D> _containerItems = new(6);
        private readonly List<SpotLight3D> _vehicleHeadlights = new(2);
        private readonly List<MeshInstance3D> _vehicleHeadlightLenses = new(2);
        private readonly List<MeshInstance3D> _vehicleTaillightLenses = new(2);
        private readonly List<ParkedExtraVehicle> _extraParkedVehicles = new(4);

        private ZomberaMain _host;
        private GodotWalkableSurfaceSampler _surfaceSampler;
        private Node3D _containerRoot, _containerLidPivot;
        private MeshInstance3D _containerClasp, _vehicleBodyMeshInst;
        private StandardMaterial3D _vehicleTaillightMat;
        private Aabb _vehicleLocalAabb = new(new Vector3(-0.95f, 0.05f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f));
        private Label3D _parkedVehicleLabel;
        private CylinderMesh _ashDiscMesh;
        private StandardMaterial3D _wireMat, _ashMat, _crateBodyMat, _crateTrimMat, _crateOpenMat, _crateClaspMat, _crateLootMat;
        private string _vehicleGlbKind = "svp_sedan1";
        private bool _externalDriveActive, _vehicleGlbLoaded, _hasStarterVehicle, _starterVehicleEverDriven;
        private bool _wasDrivingCar, _g34BodySuppressed;
        private int _lastPowerLineHash = -1, _lastLootCount = -1, _initialLootCount = -1;
        private float _shadowCullAccum;
        private bool _containerOpened;

        public int RenderedPieceCount => _pieceNodes.Count;
        public int RenderedPowerNodeCount => _powerNodes.Count;
        public int RenderedPowerLineCount => _powerLines.Count;
        public int RenderedFarmPlotCount => _farmNodes.Count;
        public int RenderedFireCount => _fireNodes.Count;
        public int RenderedLitFireCount => CountLitFires();
        public bool IsLootContainerOpen => _containerOpened;
        public int RenderedContainerLootCount => Math.Max(0, _lastLootCount);
        public int SurfaceSamplerTriangles => _surfaceSampler?.IndexedTriangleCount ?? 0;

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
            _hasStarterVehicle = false; _starterVehicleEverDriven = false;
            if (_vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && !_inVehicle) _vehicleRoot.Visible = false;
            if (_parkedVehicleLabel != null && GodotObject.IsInstanceValid(_parkedVehicleLabel)) _parkedVehicleLabel.Visible = false;
            for (var i = 0; i < _extraParkedVehicles.Count; i++)
                if (_extraParkedVehicles[i].Root != null && GodotObject.IsInstanceValid(_extraParkedVehicles[i].Root)) _extraParkedVehicles[i].Root.QueueFree();
            _extraParkedVehicles.Clear();
            driveCtrl?.ClearRegisteredVehicle();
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

            if (_parkedVehicleLabel != null && GodotObject.IsInstanceValid(_parkedVehicleLabel))
            {
                _parkedVehicleLabel.Text = $"{v.VehicleClass.ToUpperInvariant()} ({v.FuelPct}% FUEL)";
                _parkedVehicleLabel.Visible = _host?.HideHud != true;
            }
            driveCtrl?.EnsureCollisionContext(_host?.AssetPaths?.SceneJsonPath, _host?.WorldScene?.Buildings);
            driveCtrl?.RegisterParkedVehicle(pos, v.YawRad);
            SuppressDuplicateG34VehicleVisual();
        }

        public void AddExtraParkedVehicle(ResolvedOwnedVehicle v, float groundY)
        {
            if (v == null || _root == null || !GodotObject.IsInstanceValid(_root)) return;
            var mesh = LoadVehicleGlbMesh(ResolveVehicleGlbKind(v.VehicleClass), out var bottomY, out _);
            if (mesh == null) return;
            var pos = new Vector3(v.X, groundY, v.Z);
            var root = new Node3D { Name = $"ParkedOwnedVehicle_{v.VehicleIndex}", Position = pos, Rotation = new Vector3(0f, v.YawRad, 0f) };
            var body = new MeshInstance3D { Name = "Body", Mesh = mesh, Position = new Vector3(0f, -bottomY + 0.03f, 0f), VisibilityRangeEnd = 110f };
            root.AddChild(body);
            root.AddChild(CreateParkedVehicleLabel($"{v.VehicleClass.ToUpperInvariant()} ({v.FuelPct}% FUEL)"));
            _root.AddChild(root);
            var extraAabb = GodotVehicleLampAnchors.GetVisualLocalAabb(root, new Aabb(new Vector3(-0.95f, 0.03f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f)));
            _extraParkedVehicles.Add(new ParkedExtraVehicle { Root = root, Body = body, Pos = pos, YawRad = v.YawRad, LocalAabb = extraAabb });
        }

        public Aabb ActiveVehicleLocalAabb => _vehicleLocalAabb;

        public bool TryGetStarterVehicleObb(out Vector3 pos, out Basis basis, out Aabb localAabb)
        {
            if (_hasStarterVehicle && _vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && _vehicleRoot.Visible)
            {
                pos = _vehicleRoot.Position; basis = _vehicleRoot.Transform.Basis; localAabb = _vehicleLocalAabb;
                return true;
            }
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
            vehPos = Vector3.Zero; vehYaw = 0f;
            if (maxDistM <= 0f) return false;
            var bestD2 = maxDistM * maxDistM; var found = false;

            if (_hasStarterVehicle && _vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && _vehicleRoot.Visible)
                TryAcceptCandidate(_vehicleRoot.Position, _vehicleRoot.Rotation.Y, playerPos, ref bestD2, ref vehPos, ref vehYaw, ref found);
            for (var i = 0; i < _extraParkedVehicles.Count; i++)
                TryAcceptCandidate(_extraParkedVehicles[i].Pos, _extraParkedVehicles[i].YawRad, playerPos, ref bestD2, ref vehPos, ref vehYaw, ref found);
            var cars = _host?.LastFrame?.Cars;
            if (cars != null)
                for (var i = 0; i < cars.Count; i++)
                    TryAcceptCandidate(new Vector3(cars[i].X, SampleGroundedY(_terrain, cars[i].X, cars[i].Z), cars[i].Z), cars[i].Yaw, playerPos, ref bestD2, ref vehPos, ref vehYaw, ref found);
            return found;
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
            if (_parkedVehicleLabel != null && GodotObject.IsInstanceValid(_parkedVehicleLabel)) _parkedVehicleLabel.Visible = false;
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
            _wasDrivingCar = false;
            _hasStarterVehicle = true;
            SetVehicleHeadlightsVisible(false);
            if (_vehicleRoot != null && GodotObject.IsInstanceValid(_vehicleRoot) && drive != null)
            {
                var p = drive.HasRegisteredVehicle ? drive.RegisteredVehiclePos : drive.Position;
                var y = MathF.Max(p.Y, SampleGroundedY(_terrain, p.X, p.Z)) + drive.SlopeWheelLiftM;
                var basis = Basis.FromEuler(new Vector3(drive.RegisteredVehiclePitchRad, drive.RegisteredVehicleYawRad, drive.RegisteredVehicleRollRad));
                _vehicleRoot.Transform = new Transform3D(basis, new Vector3(p.X, y, p.Z));
                _vehicleRoot.Visible = true;
            }
            if (_parkedVehicleLabel != null && GodotObject.IsInstanceValid(_parkedVehicleLabel)) _parkedVehicleLabel.Visible = false;
            if (drive == null || !drive.JustExitedVehicle) return;

            var ex = drive.LastExitPosition;
            var exitGrounded = new Vector3(ex.X, SampleGroundedY(_terrain, ex.X, ex.Z), ex.Z);
            var playerRoot = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (playerRoot != null && GodotObject.IsInstanceValid(playerRoot))
            {
                playerRoot.GlobalPosition = exitGrounded;
                playerRoot.Visible = _host?.CameraController?.ControlMode != GodotCameraControlMode.FirstPerson;
            }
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
            _parkedVehicleLabel = CreateParkedVehicleLabel("SEDAN (50% FUEL)");
            _parkedVehicleLabel.Visible = false;
            _vehicleRoot.AddChild(_parkedVehicleLabel); _root.AddChild(_vehicleRoot);
            EnsureRealVehicleGlbMesh(_vehicleGlbKind);
            SuppressDuplicateG34VehicleVisual();
        }

        private void EnsureRealVehicleGlbMesh(string preferredKind)
        {
            if (_vehicleGlbLoaded || _vehicleBodyMeshInst == null || !GodotObject.IsInstanceValid(_vehicleBodyMeshInst)) return;
            var mesh = LoadVehicleGlbMesh(preferredKind, out var bottomY, out var boundsSize);
            if (mesh == null) return;
            var rawAabb = mesh.GetAabb();
            var minY = MathF.Min(bottomY, rawAabb.Position.Y);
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
            HideChildIfPresent(rig, "Body");
            HideChildIfPresent(rig, "HeadlightL");
            HideChildIfPresent(rig, "HeadlightR");
            for (var i = 0; i < 4; i++) HideChildIfPresent(rig, $"Wheel{i}");
            _g34BodySuppressed = true;
        }

        private static void HideChildIfPresent(Node3D parent, string childName)
        {
            if (parent.GetNodeOrNull<Node3D>(childName) is { } node && GodotObject.IsInstanceValid(node)) node.Visible = false;
        }

        private void SetVehicleHeadlightsVisible(bool visible) =>
            GodotVehicleLampAnchors.SetLampRigState(_vehicleHeadlights, _vehicleHeadlightLenses, _vehicleTaillightLenses, _vehicleTaillightMat, visible, visible, braking: false);

        private static Label3D CreateParkedVehicleLabel(string text) => new()
        {
            Name = "ParkedVehicleLabel", Text = text, Position = new Vector3(0f, 2.20f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.00060f,
            FontSize = 28, OutlineSize = 8, Modulate = new Color(0.98f, 0.84f, 0.34f, 1f),
            OutlineModulate = new Color(0.04f, 0.04f, 0.06f, 1f), NoDepthTest = true, Shaded = false,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 40f
        };

        private static void TryAcceptCandidate(
            Vector3 candPos, float candYaw, Vector3 playerPos,
            ref float bestD2, ref Vector3 outPos, ref float outYaw, ref bool found)
        {
            var dx = candPos.X - playerPos.X; var dz = candPos.Z - playerPos.Z;
            var d2 = dx * dx + dz * dz;
            if (d2 > bestD2) return;
            bestD2 = d2; outPos = candPos; outYaw = candYaw; found = true;
        }

        public void MarkContainerOpened(bool opened)
        {
            _containerOpened = opened;
            UpdateLootContainerLidPose();
        }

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
        }

        private float SampleGroundedY(WorldTerrainSampler terrain, float x, float z)
        {
            if (_surfaceSampler != null)
                return _surfaceSampler.SampleGroundY(terrain, x, z);
            return terrain != null ? terrain.Sample(x, z) : 0f;
        }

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

            for (var i = 0; i < _powerLines.Count; i++)
                if (GodotObject.IsInstanceValid(_powerLines[i])) _powerLines[i].QueueFree();
            _powerLines.Clear();

            if (count < 2) return;
            for (var i = 0; i < count; i++)
            {
                var src = nodes[i];
                if (!IsPowerSourceNode(src)) continue;
                var p1 = new Vector3(src.X, SampleGroundedY(terrain, src.X, src.Z) + 0.92f, src.Z);

                for (var j = 0; j < count; j++)
                {
                    if (i == j) continue;
                    var dst = nodes[j];
                    if (IsPowerSourceNode(dst)) continue;
                    var p2 = new Vector3(dst.X, SampleGroundedY(terrain, dst.X, dst.Z) + 3.42f, dst.Z);
                    if (p1.DistanceTo(p2) > 45f) continue;
                    AddPowerLineSpan(p1, p2);
                }
            }
        }

        private void AddPowerLineSpan(Vector3 a, Vector3 b)
        {
            var diff = b - a;
            var len = MathF.Max(0.15f, diff.Length());
            var dir = diff / len;
            var up = MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up;
            var right = up.Cross(dir).Normalized();
            var orthoUp = dir.Cross(right).Normalized();
            var line = new MeshInstance3D
            {
                Name = $"PtPowerLine_{_powerLines.Count}", Mesh = _unitBoxMesh, MaterialOverride = _wireMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 65f,
                Transform = new Transform3D(new Basis(right * 0.045f, orthoUp * 0.045f, dir * len), (a + b) * 0.5f)
            };
            _root.AddChild(line);
            _powerLines.Add(line);
        }

        private void SyncLootContainer(PlaytestInventorySnapshot inv, PlaytestBaseSnapshot baseSnap, WorldTerrainSampler terrain)
        {
            var lootCount = inv?.NearbyLoot?.Count ?? 0;
            if (_initialLootCount < 0 && lootCount > 0) _initialLootCount = lootCount;
            if (_initialLootCount > 0 && lootCount < _initialLootCount) _containerOpened = true;
            if (_initialLootCount > 0 && lootCount >= _initialLootCount && _lastLootCount >= 0 && lootCount > _lastLootCount)
                _containerOpened = false;

            EnsureLootContainerNode(baseSnap, terrain);
            if (_lastLootCount == lootCount) return;
            _lastLootCount = lootCount;

            for (var i = 0; i < _containerItems.Count; i++)
                _containerItems[i].Visible = i < lootCount;
            UpdateLootContainerLidPose();
        }

        private void EnsureLootContainerNode(PlaytestBaseSnapshot baseSnap, WorldTerrainSampler terrain)
        {
            var anchor = ResolveBaseAnchor(baseSnap);
            var cx = anchor.X - 2.6f;
            var cz = anchor.Y + 2.4f;
            var cy = SampleGroundedY(terrain, cx, cz);
            if (_containerRoot != null)
            {
                if (MathF.Abs(_containerRoot.Position.X - cx) > 10f || MathF.Abs(_containerRoot.Position.Z - cz) > 10f)
                    _containerRoot.Position = new Vector3(cx, cy, cz);
                return;
            }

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
                _containerRoot.AddChild(itemBox);
                _containerItems.Add(itemBox);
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
            if ((_shadowCullAccum += dt) < 0.35f) return;
            _shadowCullAccum = 0f;
            var cam = _host?.CameraController?.Camera;
            if (cam == null || !GodotObject.IsInstanceValid(cam)) return;
            var camPos = cam.GlobalPosition;
            const float cutSq = 40f * 40f;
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

        private int CountLitFires()
        {
            var lit = 0;
            for (var i = 0; i < _fireList.Count; i++) if (_fireList[i].Lit) lit++;
            return lit;
        }

        private static bool IsPowerSourceNode(PlaytestPowerNodeDto n) =>
            (n.Kind != null && n.Kind.Contains("gen", StringComparison.OrdinalIgnoreCase)) || (n.Role != null && n.Role.Contains("source", StringComparison.OrdinalIgnoreCase));

        private static int ComputePowerTopologyHash(List<PlaytestPowerNodeDto> nodes)
        {
            if (nodes == null) return 0;
            unchecked
            {
                var h = nodes.Count * 397;
                for (var i = 0; i < nodes.Count; i++) h = (h * 31) ^ (nodes[i].Id?.GetHashCode() ?? 0) ^ (int)(nodes[i].X * 10f) ^ ((int)(nodes[i].Z * 10f) << 8);
                return h;
            }
        }
    }
}
