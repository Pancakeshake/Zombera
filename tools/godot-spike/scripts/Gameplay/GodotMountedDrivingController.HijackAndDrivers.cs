// GodotMountedDrivingController.HijackAndDrivers.cs — Carjacking consequences (visible articulated
// ejected civilian driver stumbling & fleeing with shout bark, Wanted escalation, ghost AI slot
// suppression) plus on-foot vehicle impact damage/feedback/SimHost side-effects bridge.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Wanted;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMountedDrivingController
    {
        private const float EjectedDriverMaxLifeSec = 12.0f;
        private const int MaxEjectedDrivers = 6;

        private static readonly string[] DriverHijackBarks =
        {
            "HEY! THAT'S MY CAR!",
            "MY CAR! CALL THE COPS!",
            "GET OUT OF MY CAR!"
        };

        private static readonly Color[] DriverJacketColors =
        {
            new(0.22f, 0.36f, 0.56f),
            new(0.54f, 0.22f, 0.20f),
            new(0.28f, 0.44f, 0.30f),
            new(0.58f, 0.46f, 0.24f)
        };

        private sealed class EjectedDriverAgent
        {
            public bool Active;
            public Vector3 Position;
            public Vector2 FleeDirXZ;
            public float YawRad, ElapsedSec;
            public string Bark = "";
            public Node3D Root, TorsoPivot, LeftArm, RightArm, LeftLeg, RightLeg;
            public Label3D ShoutLabel;
        }

        private readonly List<EjectedDriverAgent> _ejectedDrivers = new(MaxEjectedDrivers);
        private BoxMesh _driverTorsoMesh, _driverHeadMesh, _driverLimbMesh;
        private StandardMaterial3D _driverSkinMat, _driverPantsMat;

        public int TotalDriversEjected { get; private set; }
        public Vector3 LastEjectedDriverPos { get; private set; }
        public string LastEjectedDriverBark { get; private set; } = "";

        public void UpdateEjectedDrivers(float dt, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface)
        {
            if (_ejectedDrivers.Count == 0 || dt <= 0f) return;
            var clampedDt = Math.Clamp(dt, 0.001f, 0.1f);
            for (var i = 0; i < _ejectedDrivers.Count; i++)
            {
                var d = _ejectedDrivers[i];
                if (!d.Active) continue;
                StepSingleEjectedDriver(d, clampedDt, terrain, surface);
            }
        }

        public void ApplyImpactSideEffectsToPlayer(
            Vector3 hitPos, in OnFootVehicleCollisionReport rep,
            GameSimWorldHost simHost, ZomberaMain main,
            GodotCombatFeedback3D combatFeedback, GodotAudioBridge audio,
            ref PlaytestStateSnapshot cachedPlaytest)
        {
            if (!rep.HitByMovingCar) return;
            if (simHost != null)
            {
                try
                {
                    var dmgArgs = new Dictionary<string, JsonElement>(3)
                    {
                        ["damage"] = JsonSerializer.SerializeToElement((float)rep.DamageHp),
                        ["part"] = JsonSerializer.SerializeToElement("Chest"),
                        ["kind"] = JsonSerializer.SerializeToElement("Impact")
                    };
                    var res = simHost.ExecutePlaytestAction(new PlaytestActionRequest { Action = "health.damage", Args = dmgArgs });
                    if (res?.State != null) cachedPlaytest = res.State;
                    simHost.Step(new GameSimStepRequest
                    {
                        Ticks = 1, FocusMode = "player", FocusX = hitPos.X, FocusZ = hitPos.Z,
                        TeleportPlayerX = hitPos.X, TeleportPlayerZ = hitPos.Z
                    });
                }
                catch { /* non-fatal if SimHost busy */ }
            }

            main?.MedicalNeeds?.ApplyZoneInjury(
                MedicalZone.Torso,
                rep.DamageHp >= 28 ? MedicalCondition.Fracture : MedicalCondition.None,
                rep.DamageHp * 0.65f);
            combatFeedback?.SpawnDamage(hitPos + new Vector3(0f, 2.15f, 0f), rep.DamageHp, isCrit: rep.DamageHp >= 25);
            audio?.PlaySpatialCue("tire_screech", hitPos);
            audio?.PlaySpatialCue("melee_hit", hitPos);
            audio?.PlaySpatialCue("car_horn", hitPos);
        }

        public bool TickWorldOnFootVehiclesAndDrivers(
            GameSimFrame frame, float dt, bool directPoseInitialized, ref Vector2 directPosXZ,
            float playerJumpOffsetY, LoadedWorldSimScene scene, ZomberaMain main, IGodotActorSystem actors,
            ZomberaCameraController camera, GameSimWorldHost simHost,
            GodotCombatFeedback3D combatFeedback, GodotAudioBridge audio,
            ref PlaytestStateSnapshot cachedPlaytest, out OnFootVehicleCollisionReport report)
        {
            report = default;
            var surface = (actors as GodotRealActorSystem)?.WalkableSurface;
            FilterSuppressedSimCars(frame?.Cars);
            UpdateEjectedDrivers(dt, scene?.Terrain, surface);
            TickCameraImpactShake(camera, dt);
            if (_active)
            {
                if (!_isHorse && main?.VehiclePhysics?.State is { } vp) SyncActiveVehiclePoseToRegistry(vp.Maintenance.Fuel, vp.Kinematics.Health);
                return false;
            }
            if (!directPoseInitialized) return false;

            float px = directPosXZ.X, pz = directPosXZ.Y;
            if (!ResolveTrafficAndParkedCarCollision(ref px, ref pz, dt, frame?.Cars, main?.AutonomousTraffic?.Agents, surface, out report))
                return false;
            directPosXZ = new Vector2(px, pz);
            var py = SampleGround(scene?.Terrain, surface, px, pz) + playerJumpOffsetY;
            if (actors?.PlayerRoot != null) actors.PlayerRoot.GlobalPosition = new Vector3(px, py, pz);
            if (frame?.Player != null) { frame.Player.X = px; frame.Player.Y = py; frame.Player.Z = pz; }
            if (report.HitByMovingCar)
                ApplyImpactSideEffectsToPlayer(new Vector3(px, py, pz), in report, simHost, main, combatFeedback, audio, ref cachedPlaytest);
            return true;
        }

        private void ApplyCarjackConsequences(
            in VehicleEnterCandidate cand,
            IReadOnlyList<WorldSimCarDto> simCars,
            IReadOnlyList<AutonomousTrafficAgent> trafficAgents,
            ZomberaMain main, Node3D visualParent, GodotAudioBridge audio,
            GodotCombatFeedback3D combatFeedback, WorldTerrainSampler terrain,
            GodotWalkableSurfaceSampler surface,
            GodotFactionPatrolAndWantedSystem wantedOverride)
        {
            var doorPos = SpawnEjectedCivilianDriver(visualParent, cand.Position, cand.YawRad, terrain, surface);

            var wantedSys = wantedOverride ?? main?.FactionsWanted;
            var crime = cand.IsEmergency ? CrimeKind.PoliceVehicleTheft : CrimeKind.VehicleTheft;
            wantedSys?.ReportCrime(crime, $"Stolen {cand.DisplayName}", new Vector2(cand.Position.X, cand.Position.Z));

            SuppressHijackedTrafficSlot(in cand, simCars, trafficAgents, main);

            audio?.PlayCue("wanted_alert");
            audio?.PlaySpatialCue("car_horn", cand.Position);
            audio?.PlaySpatialCue("door_open", cand.Position);
            combatFeedback?.SpawnOrder(doorPos + new Vector3(0f, 2.25f, 0f), LastEjectedDriverBark);
        }

        private void SuppressHijackedTrafficSlot(
            in VehicleEnterCandidate cand,
            IReadOnlyList<WorldSimCarDto> simCars,
            IReadOnlyList<AutonomousTrafficAgent> trafficAgents,
            ZomberaMain main)
        {
            if (cand.Source == EnterableVehicleSource.SimTrafficCar)
            {
                _suppressedSimCarIds.Add(cand.SourceId);
                if (simCars is List<WorldSimCarDto> mutableCars) FilterSuppressedSimCars(mutableCars);
                return;
            }
            if (cand.Source != EnterableVehicleSource.AutonomousTraffic) return;

            main?.AutonomousTraffic?.ClearTrafficNear(new Vector2(cand.Position.X, cand.Position.Z), radiusM: 5.2f, suppressSec: 1.5f);
            if (trafficAgents == null || cand.SourceIndex < 0 || cand.SourceIndex >= trafficAgents.Count) return;
            var agent = trafficAgents[cand.SourceIndex];
            if (agent == null || agent.AgentId != cand.SourceId) return;
            var dx = agent.X - cand.Position.X;
            var dz = agent.Z - cand.Position.Z;
            if (dx * dx + dz * dz < 36f)
            {
                agent.X += 140f;
                agent.CurrentSpeedMps = 0f;
            }
        }

        private Vector3 SpawnEjectedCivilianDriver(
            Node3D visualParent, Vector3 carPos, float carYawRad,
            WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface)
        {
            float leftX = -MathF.Cos(carYawRad), leftZ = MathF.Sin(carYawRad);
            float sx = carPos.X + leftX * 1.45f, sz = carPos.Z + leftZ * 1.45f;
            ResolveObstaclesForPoint(ref sx, ref sz, carPos.X, carPos.Z, 0.45f);
            var sy = SampleGround(terrain, surface, sx, sz);
            var spawnPos = new Vector3(sx, sy, sz);

            var bark = DriverHijackBarks[TotalDriversEjected % DriverHijackBarks.Length];
            TotalDriversEjected++;
            LastEjectedDriverPos = spawnPos;
            LastEjectedDriverBark = bark;

            var slot = AcquireEjectedDriverSlot(visualParent);
            slot.Active = true;
            slot.Position = spawnPos;
            slot.FleeDirXZ = new Vector2(leftX - MathF.Sin(carYawRad) * 0.35f, leftZ - MathF.Cos(carYawRad) * 0.35f).Normalized();
            slot.YawRad = MathF.Atan2(slot.FleeDirXZ.X, slot.FleeDirXZ.Y);
            slot.ElapsedSec = 0f;
            slot.Bark = bark;

            if (slot.Root != null && GodotObject.IsInstanceValid(slot.Root))
            {
                slot.Root.Position = spawnPos;
                slot.Root.Rotation = new Vector3(0f, slot.YawRad, 0f);
                slot.Root.Visible = true;
                if (slot.ShoutLabel != null) { slot.ShoutLabel.Text = bark; slot.ShoutLabel.Visible = true; }
            }
            return spawnPos;
        }

        private EjectedDriverAgent AcquireEjectedDriverSlot(Node3D visualParent)
        {
            EjectedDriverAgent reuse = null;
            for (var i = 0; i < _ejectedDrivers.Count; i++)
            {
                if (!_ejectedDrivers[i].Active) { reuse = _ejectedDrivers[i]; break; }
                if (reuse == null || _ejectedDrivers[i].ElapsedSec > reuse.ElapsedSec) reuse = _ejectedDrivers[i];
            }
            if (reuse == null || (_ejectedDrivers.Count < MaxEjectedDrivers && reuse.Active))
            {
                reuse = new EjectedDriverAgent();
                _ejectedDrivers.Add(reuse);
            }
            if (reuse.Root == null && visualParent != null && GodotObject.IsInstanceValid(visualParent))
                BuildEjectedDriverVisual(reuse, visualParent, TotalDriversEjected);
            return reuse;
        }

        private void BuildEjectedDriverVisual(EjectedDriverAgent d, Node3D parent, int colorSalt)
        {
            _driverTorsoMesh ??= new BoxMesh { Size = new Vector3(0.42f, 0.56f, 0.24f) };
            _driverHeadMesh ??= new BoxMesh { Size = new Vector3(0.24f, 0.26f, 0.24f) };
            _driverLimbMesh ??= new BoxMesh { Size = new Vector3(0.14f, 0.62f, 0.14f) };
            _driverSkinMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.84f, 0.68f, 0.56f), Roughness = 0.78f };
            _driverPantsMat ??= new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.20f, 0.28f), Roughness = 0.88f };
            var jacketMat = new StandardMaterial3D { AlbedoColor = DriverJacketColors[colorSalt % DriverJacketColors.Length], Roughness = 0.82f };

            d.Root = new Node3D { Name = $"EjectedDriver_{_ejectedDrivers.Count}", Visible = false };
            d.TorsoPivot = new Node3D { Name = "Torso", Position = new Vector3(0f, 0.84f, 0f) };
            d.TorsoPivot.AddChild(new MeshInstance3D { Mesh = _driverTorsoMesh, MaterialOverride = jacketMat, Position = new Vector3(0f, 0.28f, 0f), VisibilityRangeEnd = 75f });
            d.TorsoPivot.AddChild(new MeshInstance3D { Mesh = _driverHeadMesh, MaterialOverride = _driverSkinMat, Position = new Vector3(0f, 0.72f, 0f), VisibilityRangeEnd = 75f });
            d.LeftArm = CreateDriverLimb(d.TorsoPivot, new Vector3(-0.28f, 0.50f, 0f), jacketMat);
            d.RightArm = CreateDriverLimb(d.TorsoPivot, new Vector3(0.28f, 0.50f, 0f), jacketMat);
            d.LeftLeg = CreateDriverLimb(d.Root, new Vector3(-0.12f, 0.72f, 0f), _driverPantsMat);
            d.RightLeg = CreateDriverLimb(d.Root, new Vector3(0.12f, 0.72f, 0f), _driverPantsMat);
            d.Root.AddChild(d.TorsoPivot);

            d.ShoutLabel = new Label3D
            {
                Text = "HEY! THAT'S MY CAR!", Position = new Vector3(0f, 2.05f, 0f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.00054f,
                FontSize = 22, OutlineSize = 6, Modulate = new Color(1.0f, 0.86f, 0.32f),
                OutlineModulate = new Color(0.05f, 0.04f, 0.04f), Shaded = false, NoDepthTest = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 40f
            };
            d.Root.AddChild(d.ShoutLabel);
            parent.AddChild(d.Root);
        }

        private Node3D CreateDriverLimb(Node3D parent, Vector3 pivotPos, Material mat)
        {
            var pivot = new Node3D { Position = pivotPos };
            pivot.AddChild(new MeshInstance3D { Mesh = _driverLimbMesh, MaterialOverride = mat, Position = new Vector3(0f, -0.30f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 70f });
            parent.AddChild(pivot);
            return pivot;
        }

        private void StepSingleEjectedDriver(EjectedDriverAgent d, float dt, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface)
        {
            d.ElapsedSec += dt;
            if (d.ElapsedSec >= EjectedDriverMaxLifeSec)
            {
                d.Active = false;
                if (d.Root != null && GodotObject.IsInstanceValid(d.Root)) d.Root.Visible = false;
                return;
            }

            var stumbling = d.ElapsedSec < 0.65f;
            var speed = stumbling ? MathF.Max(1.1f, 3.2f * (1f - d.ElapsedSec / 0.65f)) : 4.6f;
            float nx = d.Position.X + d.FleeDirXZ.X * speed * dt;
            float nz = d.Position.Z + d.FleeDirXZ.Y * speed * dt;
            if (ResolveObstaclesForPoint(ref nx, ref nz, d.Position.X, d.Position.Z, 0.45f))
                d.FleeDirXZ = new Vector2(-d.FleeDirXZ.Y, d.FleeDirXZ.X);

            var ny = SampleGround(terrain, surface, nx, nz);
            d.Position = new Vector3(nx, ny, nz);
            d.YawRad = MathF.Atan2(d.FleeDirXZ.X, d.FleeDirXZ.Y);
            if (d.Root == null || !GodotObject.IsInstanceValid(d.Root)) return;

            var stride = MathF.Sin(d.ElapsedSec * (stumbling ? 8.5f : 13.5f)) * (stumbling ? 0.35f : 0.72f);
            var hop = stumbling ? MathF.Sin((d.ElapsedSec / 0.65f) * MathF.PI) * 0.14f : MathF.Abs(stride) * 0.06f;
            d.Root.Position = new Vector3(nx, ny + hop, nz);
            d.Root.Rotation = new Vector3(0f, d.YawRad, 0f);
            if (d.TorsoPivot != null) d.TorsoPivot.Rotation = new Vector3(stumbling ? -0.42f : 0.16f, 0f, stumbling ? 0.22f : 0f);
            if (d.LeftLeg != null) d.LeftLeg.Rotation = new Vector3(stride, 0f, 0f);
            if (d.RightLeg != null) d.RightLeg.Rotation = new Vector3(-stride, 0f, 0f);
            if (d.LeftArm != null) d.LeftArm.Rotation = new Vector3(stumbling ? -1.45f : -stride * 0.9f, 0f, stumbling ? 0.35f : 0f);
            if (d.RightArm != null) d.RightArm.Rotation = new Vector3(stumbling ? -1.25f : stride * 0.9f, 0f, stumbling ? -0.35f : 0f);
            if (d.ShoutLabel != null) d.ShoutLabel.Visible = d.ElapsedSec < 4.5f;
        }
    }
}
