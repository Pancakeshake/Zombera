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
        private readonly List<MeshInstance3D> _powerLines = new(16);
        private readonly List<MeshInstance3D> _containerItems = new(6);
        private readonly List<SpotLight3D> _vehicleHeadlights = new(2);

        private GodotWalkableSurfaceSampler _surfaceSampler;
        private Node3D _containerRoot, _containerLidPivot;
        private MeshInstance3D _containerClasp;
        private CylinderMesh _ashDiscMesh;
        private StandardMaterial3D _wireMat, _ashMat, _crateBodyMat, _crateTrimMat, _crateOpenMat, _crateClaspMat, _crateLootMat;
        private StandardMaterial3D _vehicleHeadMat, _vehicleBrakeMat;
        private bool _externalDriveActive;
        private int _lastPowerLineHash = -1;
        private int _lastLootCount = -1;
        private int _initialLootCount = -1;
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

        public void ApplyDrivenPose(GodotMountedDrivingController drive)
        {
            _externalDriveActive = drive != null && drive.IsActive;
            if (!_externalDriveActive) return;

            var pos = drive.Position;
            var basis = Basis.FromEuler(new Vector3(drive.PitchRad, drive.YawRad, drive.RollRad));
            if (_inVehicle && _vehicleRoot != null)
            {
                _vehicleRoot.Transform = new Transform3D(basis, pos);
                for (var i = 0; i < _vehicleHeadlights.Count; i++)
                    if (GodotObject.IsInstanceValid(_vehicleHeadlights[i])) _vehicleHeadlights[i].Visible = drive.HeadlightsOn;
                if (_vehicleHeadMat != null) _vehicleHeadMat.EmissionEnergyMultiplier = drive.HeadlightsOn ? 3.2f : 0.1f;
                if (_vehicleBrakeMat != null) _vehicleBrakeMat.EmissionEnergyMultiplier = drive.IsBraking ? 5.2f : 1.4f;
            }
            if (_mountedHorse && _mountRoot != null)
            {
                var bob = drive.SpeedKmh > 1.5f ? MathF.Abs(MathF.Sin(_flickerTime * (drive.IsBoosting ? 11f : 7f))) * 0.08f : 0f;
                _mountRoot.Transform = new Transform3D(basis, new Vector3(pos.X, pos.Y + bob, pos.Z));
            }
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
            var ash = new MeshInstance3D
            {
                Name = "FireAshRing",
                Mesh = _ashDiscMesh,
                MaterialOverride = _ashMat,
                Position = new Vector3(0f, 0.02f, 0f),
                Visible = !lit
            };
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
                Name = $"PtPowerLine_{_powerLines.Count}",
                Mesh = _unitBoxMesh,
                MaterialOverride = _wireMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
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
            AddBox(_containerRoot, new Vector3(1.18f, 0.62f, 0.74f), new Vector3(0f, 0.31f, 0f), _crateBodyMat);
            AddBox(_containerRoot, new Vector3(1.22f, 0.08f, 0.78f), new Vector3(0f, 0.05f, 0f), _crateTrimMat);

            _containerClasp = new MeshInstance3D
            {
                Name = "LootClasp", Mesh = _unitBoxMesh, MaterialOverride = _crateClaspMat,
                Position = new Vector3(0f, 0.54f, 0.39f), Scale = new Vector3(0.22f, 0.14f, 0.06f)
            };
            _containerRoot.AddChild(_containerClasp);

            _containerLidPivot = new Node3D { Name = "LootLidPivot", Position = new Vector3(0f, 0.62f, -0.37f) };
            AddBox(_containerLidPivot, new Vector3(1.22f, 0.10f, 0.78f), new Vector3(0f, 0.05f, 0.37f), _crateTrimMat);
            _containerRoot.AddChild(_containerLidPivot);

            for (var i = 0; i < 6; i++)
            {
                var col = i % 3;
                var row = i / 3;
                var itemBox = new MeshInstance3D
                {
                    Name = $"LootPack_{i}", Mesh = _unitBoxMesh, MaterialOverride = _crateLootMat,
                    Position = new Vector3(-0.32f + col * 0.32f, 0.50f + row * 0.14f, -0.10f + row * 0.20f),
                    Scale = new Vector3(0.24f, 0.14f, 0.22f)
                };
                _containerRoot.AddChild(itemBox);
                _containerItems.Add(itemBox);
            }

            _root.AddChild(_containerRoot);
        }

        private void UpdateLootContainerLidPose()
        {
            if (_containerLidPivot != null)
                _containerLidPivot.Rotation = new Vector3(_containerOpened ? Mathf.DegToRad(-72f) : 0f, 0f, 0f);
            if (_containerClasp != null)
                _containerClasp.MaterialOverride = _containerOpened ? _crateOpenMat : _crateClaspMat;
        }

        private int CountLitFires()
        {
            var lit = 0;
            for (var i = 0; i < _fireList.Count; i++)
                if (_fireList[i].Lit) lit++;
            return lit;
        }

        private static bool IsPowerSourceNode(PlaytestPowerNodeDto n) =>
            (n.Kind != null && n.Kind.Contains("gen", StringComparison.OrdinalIgnoreCase))
            || (n.Role != null && n.Role.Contains("source", StringComparison.OrdinalIgnoreCase));

        private static int ComputePowerTopologyHash(List<PlaytestPowerNodeDto> nodes)
        {
            if (nodes == null) return 0;
            unchecked
            {
                var h = nodes.Count * 397;
                for (var i = 0; i < nodes.Count; i++)
                    h = (h * 31) ^ (nodes[i].Id?.GetHashCode() ?? 0) ^ (int)(nodes[i].X * 10f) ^ ((int)(nodes[i].Z * 10f) << 8);
                return h;
            }
        }
    }
}
