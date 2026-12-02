// GodotRealActorSystem.cs — Milestone G2 IGodotActorSystem coordinator composing
// GodotVehiclePool (all 56 real svp_*/mil_* GLBs with terrain slope grounding) and
// GodotCharacterRigPool (real UMA player + garments + combat clips, 36 Tier-0 animated
// Skeleton3D actors <= 45 m, and Tier-1 batched humanoid MultiMesh crowds for 260+ zombies).

using System;
using System.Collections.Generic;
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
        private readonly List<WorldSimBuildingMeta> _nearbyBuildingsScratch = new(8);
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
            PushFrameActorsOutsideParkedVehicles(frame);
            StageMarketCloseupSurvivor(frame);
            _characters.SyncAll(frame, terrain, _walkableSurface, _host?.WorldScene?.Buildings, timeSec, ExtraStressZombies);
            _vehicles.SyncCars(frame.Cars, terrain, _walkableSurface);
        }

        private void PushFrameActorsOutsideParkedVehicles(GameSimFrame frame)
        {
            if (frame.Player != null)
            {
                var px = frame.Player.X; var pz = frame.Player.Z;
                if (_walkableSurface.ResolveParkedVehiclePushout(ref px, ref pz)) { frame.Player.X = px; frame.Player.Z = pz; }
            }
            if (frame.Pedestrians != null)
                for (var i = 0; i < frame.Pedestrians.Count; i++)
                {
                    var p = frame.Pedestrians[i]; var wx = p.X; var wz = p.Z;
                    if (_walkableSurface.ResolveParkedVehiclePushout(ref wx, ref wz)) { p.X = wx; p.Z = wz; }
                }
            if (frame.Zombies != null)
                for (var i = 0; i < frame.Zombies.Count; i++)
                {
                    var z = frame.Zombies[i]; var wx = z.X; var wz = z.Z;
                    if (_walkableSurface.ResolveParkedVehiclePushout(ref wx, ref wz)) { z.X = wx; z.Z = wz; }
                }
            if (frame.Squad != null)
                for (var i = 0; i < frame.Squad.Count; i++)
                {
                    var s = frame.Squad[i]; var wx = s.X; var wz = s.Z;
                    if (_walkableSurface.ResolveParkedVehiclePushout(ref wx, ref wz)) { s.X = wx; s.Z = wz; }
                }
        }

        // Ensures calm close-up storefront framing (02-street-closeup) always shows a grounded survivor beside
        // MARKET's sidewalk display table, cleanly clear of the foreground blue VW microbus OBB (02 #5).
        private void StageMarketCloseupSurvivor(GameSimFrame frame)
        {
            var camCtrl = _host?.CameraController;
            var cam = camCtrl?.Camera;
            if (camCtrl == null || cam == null || frame.Player == null) return;
            if (ExtraStressZombies > 0 || _characters.SuppressTier0ForShowcase) return;
            if (camCtrl.Distance > 16f || camCtrl.PitchDeg > 14f) return;
            if (!_walkableSurface.TryFindNearestParkedVehicle(frame.FocusX, frame.FocusZ, 16f, preferVan: true, out var van)) return;

            var camRight = cam.GlobalTransform.Basis.X;
            var crx = camRight.X; var crz = camRight.Z;
            var crLen = MathF.Sqrt(crx * crx + crz * crz);
            if (crLen > 1e-4f) { crx /= crLen; crz /= crLen; }
            var fwdSign = (van.FwdX * crx + van.FwdZ * crz) >= 0f ? 1f : -1f;
            var fx = van.FwdX * fwdSign; var fz = van.FwdZ * fwdSign;
            var toCamX = cam.GlobalPosition.X - van.Cx; var toCamZ = cam.GlobalPosition.Z - van.Cz;
            var sideSign = (van.RightX * toCamX + van.RightZ * toCamZ) <= 0f ? 1f : -1f;
            var sx = van.RightX * sideSign; var sz = van.RightZ * sideSign;

            var px = van.Cx + fx * 3.85f + sx * 2.45f;
            var pz = van.Cz + fz * 3.85f + sz * 2.45f;
            var nearby = _host?.WorldScene?.Buildings;
            if (nearby != null && nearby.Count > 0)
            {
                GodotTier1CrowdPool.CollectNearbyBuildings(nearby, px, pz, 24f, _nearbyBuildingsScratch);
                GodotTier1CrowdPool.TryPushOutsideBuildings(_nearbyBuildingsScratch, ref px, ref pz, 0.75f, 1);
            }
            _walkableSurface.ResolveParkedVehiclePushout(ref px, ref pz);
            var lookX = -fx * 0.55f - sx * 0.83f; var lookZ = -fz * 0.55f - sz * 0.83f;
            frame.Player.X = px;
            frame.Player.Z = pz;
            frame.Player.Yaw = -MathF.Atan2(lookX, lookZ);
            frame.Player.Moving = false;
            frame.Player.Speed = 0f;
            if (_characters.PlayerRoot != null) _characters.PlayerRoot.Visible = true;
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
