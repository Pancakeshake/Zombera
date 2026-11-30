// GodotRealActorSystem.cs — Milestone G2 IGodotActorSystem coordinator composing
// GodotVehiclePool (all 56 real svp_*/mil_* GLBs with terrain slope grounding) and
// GodotCharacterRigPool (real UMA player + garments + combat clips, 36 Tier-0 animated
// Skeleton3D actors <= 45 m, and Tier-1 batched humanoid MultiMesh crowds for 260+ zombies).

using System;
using System.Diagnostics;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotRealActorSystem : IGodotActorSystem
    {
        private readonly GodotVehiclePool _vehicles = new();
        private readonly GodotCharacterRigPool _characters = new();
        private readonly GodotWalkableSurfaceSampler _walkableSurface = new();
        private Node3D _root;
        private ZomberaMain _host;

        public bool PlayerGlbLoaded => _characters.PlayerGlbLoaded;
        public int ExtraStressZombies { get; set; }
        public int LoadedVehicleGlbCount => _vehicles.LoadedVehicleGlbCount;
        public Node3D PlayerRoot => _characters.PlayerRoot;

        public GodotVehiclePool Vehicles => _vehicles;
        public GodotCharacterRigPool Characters => _characters;
        public GodotWalkableSurfaceSampler WalkableSurface => _walkableSurface;
        public int ActiveTier0Actors => _characters.ActiveTier0Count;
        public int ActiveTier1Actors => _characters.ActiveTier1Count;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths)
        {
            var sw = Stopwatch.StartNew();
            _host = parent as ZomberaMain;
            _root = new Node3D { Name = "RealActorSystem" };
            parent.AddChild(_root);

            _vehicles.Initialize(_root, paths);
            _characters.Initialize(_root, paths);

            sw.Stop();
            GD.Print(
                $"[Actors] InitMs={sw.ElapsedMilliseconds} PlayerGlb={PlayerGlbLoaded} " +
                $"VehGlbs={_vehicles.LoadedVehicleGlbCount}/{_vehicles.AvailableVehicleGlbCount} " +
                $"Garments={_characters.LoadedGarmentCount} CombatClips={_characters.CombatClipCount}");
        }

        public void SyncFrame(GameSimFrame frame, WorldTerrainSampler terrain, float timeSec)
        {
            if (frame == null) return;
            // Keep horde/Tier-0/Tier-1 focus synced to live camera TargetXZ immediately on QA shot jumps.
            if (_host?.CameraController != null)
            {
                var camXZ = _host.CameraController.TargetXZ;
                frame.FocusX = camXZ.X;
                frame.FocusZ = camXZ.Y;
            }
            _walkableSurface.SyncFromRoot(_host);
            _characters.SyncAll(frame, terrain, _walkableSurface, _host?.WorldScene?.Buildings, timeSec, ExtraStressZombies);
            _vehicles.SyncCars(frame.Cars, terrain, _walkableSurface);
        }

        public void ApplySurvivorDraft(GodotSurvivorDraft draft) => _characters.ApplySurvivorDraft(draft);
        public void ApplyAppearanceProfile(CharacterAppearanceProfile profile, GodotSurvivorDraft draft = null) =>
            _characters.ApplyAppearanceProfile(profile, draft);
        public CharacterAppearanceProfile ActiveAppearanceProfile => _characters.ActiveAppearanceProfile;
        public bool PlayerIsFemale => _characters.PlayerIsFemale;
        public int AttachedPlayerGarmentCount => _characters.AttachedPlayerGarmentCount;

        /// <summary>
        /// Exposes any loaded/lazy vehicle ArrayMesh (and exact grounding bottomY/bounds) for
        /// Track A parked vehicles or Track B drivable gameplay vehicles.
        /// </summary>
        public ArrayMesh GetVehicleMesh(string kind, out float bottomY, out Vector3 boundsSize) =>
            _vehicles.GetVehicleMesh(kind, out bottomY, out boundsSize);

        public ArrayMesh GetVehicleMesh(string kind) => _vehicles.GetVehicleMesh(kind);
    }
}
