// ZomberaEntityRenderer.cs — Batched MultiMesh renderer for GameSimFrame actors
// (zombies, civilians, vehicles, squad) plus runtime GLB player character loader.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class ZomberaEntityRenderer : IGodotActorSystem
    {
        private const int MaxCars = 128;
        private const int MaxPeds = 160;
        private const int MaxZombies = 512;
        private const int MaxSquad = 24;

        private Node3D _playerRoot;
        private MeshInstance3D _targetRing;
        private MultiMesh _carMesh;
        private MultiMesh _pedMesh;
        private MultiMesh _zombieMesh;
        private MultiMesh _squadMesh;

        public bool PlayerGlbLoaded { get; private set; }
        public int ExtraStressZombies { get; set; }
        public int LoadedVehicleGlbCount => 0;
        public Node3D PlayerRoot => _playerRoot;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths)
        {
            _playerRoot = BuildPlayerNode(paths.PlayerGlbPath);
            parent.AddChild(_playerRoot);

            _targetRing = new MeshInstance3D
            {
                Name = "MoveTargetRing",
                Visible = false,
                Mesh = new CylinderMesh { TopRadius = 0.7f, BottomRadius = 0.7f, Height = 0.08f },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.95f, 0.22f, 0.22f),
                    EmissionEnabled = true,
                    Emission = new Color(0.95f, 0.22f, 0.22f),
                    EmissionEnergyMultiplier = 1.6f
                }
            };
            parent.AddChild(_targetRing);

            _carMesh = CreatePool(parent, "SimVehicles", MaxCars, new BoxMesh { Size = new Vector3(1.95f, 1.45f, 4.3f) }, 0.35f, 0.35f);
            _pedMesh = CreatePool(parent, "SimCivilians", MaxPeds, new CapsuleMesh { Radius = 0.32f, Height = 1.72f }, 0.8f, 0.0f);
            _zombieMesh = CreatePool(parent, "SimZombies", MaxZombies, new CapsuleMesh { Radius = 0.34f, Height = 1.74f }, 0.85f, 0.0f);
            _squadMesh = CreatePool(parent, "SimSquad", MaxSquad, new CapsuleMesh { Radius = 0.35f, Height = 1.80f }, 0.75f, 0.1f);
        }

        public void SyncFrame(GameSimFrame frame, WorldTerrainSampler terrain, float timeSec)
        {
            if (frame == null) return;
            SyncPlayer(frame.Player, terrain);
            SyncCars(frame.Cars, terrain);
            SyncPeds(frame.Pedestrians, terrain);
            SyncSquad(frame.Squad, terrain);
            SyncZombies(frame.Zombies, frame.FocusX, frame.FocusZ, terrain, timeSec);
        }

        private Node3D BuildPlayerNode(string glbPath)
        {
            var root = new Node3D { Name = "PlayerActor" };
            if (!string.IsNullOrEmpty(glbPath) && File.Exists(glbPath))
            {
                var doc = new GltfDocument();
                var state = new GltfState();
                if (doc.AppendFromFile(glbPath, state) == Error.Ok)
                {
                    var model = doc.GenerateScene(state);
                    if (model is Node3D m3)
                    {
                        root.AddChild(m3);
                        PlayerGlbLoaded = true;
                        TryStartFirstAnimation(m3);
                        return root;
                    }
                }
            }

            var fallback = new MeshInstance3D
            {
                Mesh = new CapsuleMesh { Radius = 0.38f, Height = 1.85f },
                Position = new Vector3(0f, 0.92f, 0f),
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(0.18f, 0.78f, 0.95f),
                    Roughness = 0.45f
                }
            };
            root.AddChild(fallback);
            return root;
        }

        private static void TryStartFirstAnimation(Node root)
        {
            foreach (var child in root.GetChildren())
            {
                if (child is AnimationPlayer ap)
                {
                    var list = ap.GetAnimationList();
                    if (list.Length > 0) ap.Play(list[0]);
                    return;
                }
                TryStartFirstAnimation(child);
            }
        }

        private void SyncPlayer(GameSimPlayerDto p, WorldTerrainSampler terrain)
        {
            if (p == null || _playerRoot == null) return;
            var y = terrain != null ? terrain.Sample(p.X, p.Z) : p.Y;
            _playerRoot.GlobalPosition = new Vector3(p.X, y, p.Z);
            _playerRoot.Rotation = new Vector3(0f, -p.Yaw, 0f);

            if (_targetRing != null)
            {
                if (p.Moving && p.TargetX.HasValue && p.TargetZ.HasValue)
                {
                    var ty = terrain != null ? terrain.Sample(p.TargetX.Value, p.TargetZ.Value) + 0.12f : y + 0.12f;
                    _targetRing.GlobalPosition = new Vector3(p.TargetX.Value, ty, p.TargetZ.Value);
                    _targetRing.Visible = true;
                }
                else
                {
                    _targetRing.Visible = false;
                }
            }
        }

        private void SyncCars(List<WorldSimCarDto> cars, WorldTerrainSampler terrain)
        {
            var count = Math.Min(cars?.Count ?? 0, MaxCars);
            _carMesh.VisibleInstanceCount = count;
            for (var i = 0; i < count; i++)
            {
                var c = cars[i];
                var y = (terrain != null ? terrain.Sample(c.X, c.Z) : c.Y) + 0.80f;
                var basis = Basis.FromEuler(new Vector3(0f, -c.Yaw, 0f));
                _carMesh.SetInstanceTransform(i, new Transform3D(basis, new Vector3(c.X, y, c.Z)));
                _carMesh.SetInstanceColor(i, PickVehicleColor(c.Id, c.Kind).SrgbToLinear());
            }
        }

        private void SyncPeds(List<WorldSimPedDto> peds, WorldTerrainSampler terrain)
        {
            var count = Math.Min(peds?.Count ?? 0, MaxPeds);
            _pedMesh.VisibleInstanceCount = count;
            for (var i = 0; i < count; i++)
            {
                var p = peds[i];
                var y = (terrain != null ? terrain.Sample(p.X, p.Z) : p.Y) + 0.86f;
                var basis = Basis.FromEuler(new Vector3(0f, -p.Yaw, 0f));
                _pedMesh.SetInstanceTransform(i, new Transform3D(basis, new Vector3(p.X, y, p.Z)));
                _pedMesh.SetInstanceColor(i, (p.Fleeing ? new Color(0.95f, 0.72f, 0.25f) : new Color(0.74f, 0.78f, 0.84f)).SrgbToLinear());
            }
        }

        private void SyncSquad(List<GameSimSquadDto> squad, WorldTerrainSampler terrain)
        {
            var count = Math.Min(squad?.Count ?? 0, MaxSquad);
            _squadMesh.VisibleInstanceCount = count;
            for (var i = 0; i < count; i++)
            {
                var s = squad[i];
                var y = (terrain != null ? terrain.Sample(s.X, s.Z) : s.Y) + 0.90f;
                var basis = Basis.FromEuler(new Vector3(0f, -s.Yaw, 0f));
                _squadMesh.SetInstanceTransform(i, new Transform3D(basis, new Vector3(s.X, y, s.Z)));
                _squadMesh.SetInstanceColor(i, new Color(0.18f, 0.68f, 0.95f).SrgbToLinear());
            }
        }

        private void SyncZombies(List<GameSimZombieDto> zombies, float focusX, float focusZ, WorldTerrainSampler terrain, float timeSec)
        {
            var simCount = Math.Min(zombies?.Count ?? 0, MaxZombies);
            var extra = Math.Min(ExtraStressZombies, MaxZombies - simCount);
            _zombieMesh.VisibleInstanceCount = simCount + extra;

            for (var i = 0; i < simCount; i++)
            {
                var z = zombies[i];
                var y = (terrain != null ? terrain.Sample(z.X, z.Z) : z.Y) + 0.87f;
                var basis = Basis.FromEuler(new Vector3(0f, -z.Yaw, 0f));
                _zombieMesh.SetInstanceTransform(i, new Transform3D(basis, new Vector3(z.X, y, z.Z)));
                var chasing = string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase);
                _zombieMesh.SetInstanceColor(i, (chasing ? new Color(0.88f, 0.16f, 0.16f) : new Color(0.42f, 0.56f, 0.26f)).SrgbToLinear());
            }

            // Optional 260-cap horde benchmark ring around the active camera focus
            for (var k = 0; k < extra; k++)
            {
                var angle = k * 0.24f + timeSec * (0.06f + (k % 5) * 0.015f);
                var radius = 14f + (k % 18) * 3.8f;
                var wx = focusX + MathF.Cos(angle) * radius;
                var wz = focusZ + MathF.Sin(angle) * radius;
                var wy = (terrain != null ? terrain.Sample(wx, wz) : 0f) + 0.87f;
                var basis = Basis.FromEuler(new Vector3(0f, -angle, 0f));
                _zombieMesh.SetInstanceTransform(simCount + k, new Transform3D(basis, new Vector3(wx, wy, wz)));
                _zombieMesh.SetInstanceColor(simCount + k, new Color(0.78f, 0.18f, 0.20f).SrgbToLinear());
            }
        }

        private static MultiMesh CreatePool(Node3D parent, string name, int capacity, Mesh mesh, float roughness, float metallic)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                Mesh = mesh
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = roughness,
                Metallic = metallic
            };
            parent.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat });
            return mm;
        }

        private static Color PickVehicleColor(int id, string kind)
        {
            if (kind != null && kind.StartsWith("mil_", StringComparison.OrdinalIgnoreCase))
                return new Color(0.28f, 0.34f, 0.24f);
            return (Math.Abs(id) % 6) switch
            {
                0 => new Color(0.72f, 0.16f, 0.16f),
                1 => new Color(0.18f, 0.34f, 0.58f),
                2 => new Color(0.84f, 0.84f, 0.86f),
                3 => new Color(0.22f, 0.24f, 0.27f),
                4 => new Color(0.68f, 0.56f, 0.22f),
                _ => new Color(0.45f, 0.48f, 0.52f)
            };
        }
    }
}
