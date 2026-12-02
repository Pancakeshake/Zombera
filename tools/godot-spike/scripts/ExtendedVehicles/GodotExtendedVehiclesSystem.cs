// GodotExtendedVehiclesSystem.cs — Milestone G58 simulation for helicopter flight, motorcycle lean,
// articulated towable trailer hitch coupling, emergency fleet (Police, Ambulance, Fire) with
// alternating red-blue lightbars, tank/APC turret + cannon, wrecked highway roadblocks, and rail-guided
// tram shuttle. Strictly grounded & upright on walkable roads/terrain; zero GC in Tick; zero UnityEngine refs.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct ExtendedVehiclesSelfTestReport
    {
        public readonly bool Ok;
        public readonly int Archetypes;
        public readonly bool HeliFlightOk;
        public readonly bool MotoLeanOk;
        public readonly bool TrailerHitchOk;
        public readonly bool TankTurretOk;
        public readonly bool SirenOk;
        public readonly int Roadblocks;
        public readonly bool SuspensionSignOk;
        public readonly bool DamageTiersOk;
        public readonly bool LightbarsOk;
        public readonly bool DoorAnimOk;
        public readonly bool HeadlightAnchorOk;
        public readonly bool K9ClearanceOk;
        public readonly string Error;

        public ExtendedVehiclesSelfTestReport(
            bool ok, int archetypes, bool heli, bool moto, bool trailer, bool tank, bool siren, int roadblocks,
            bool suspensionSignOk = true, bool damageTiersOk = true, bool lightbarsOk = true, bool doorAnimOk = true,
            bool headlightAnchorOk = true, bool k9ClearanceOk = true, string error = "")
        {
            Ok = ok;
            Archetypes = archetypes;
            HeliFlightOk = heli;
            MotoLeanOk = moto;
            TrailerHitchOk = trailer;
            TankTurretOk = tank;
            SirenOk = siren;
            Roadblocks = roadblocks;
            SuspensionSignOk = suspensionSignOk;
            DamageTiersOk = damageTiersOk;
            LightbarsOk = lightbarsOk;
            DoorAnimOk = doorAnimOk;
            HeadlightAnchorOk = headlightAnchorOk;
            K9ClearanceOk = k9ClearanceOk;
            Error = error ?? "";
        }

        public string FormatSmokeLine()
        {
            var err = string.IsNullOrEmpty(Error) ? "" : $" Error={Error}";
            return $"[ExtendedVehicles] SelfTest={(Ok ? "PASS" : "FAIL")} Archetypes={Archetypes} " +
                   $"HeliFlightOk={HeliFlightOk} MotoLeanOk={MotoLeanOk} TrailerHitchOk={TrailerHitchOk} " +
                   $"TankTurretOk={TankTurretOk} SirenOk={SirenOk} Roadblocks={Roadblocks} " +
                   $"SuspensionSignOk={SuspensionSignOk} DamageTiersOk={DamageTiersOk} " +
                   $"LightbarsOk={LightbarsOk} DoorAnimOk={DoorAnimOk} " +
                   $"HeadlightAnchorOk={HeadlightAnchorOk} K9ClearanceOk={K9ClearanceOk}{err}";
        }
    }

    public sealed partial class GodotExtendedVehiclesSystem
    {
        private const float Gravity = 9.8f;
        private const float MaxLift = 18f;
        private const float HitchLengthM = 4.0f;
        private const float MaxJackknifeRad = 1.2f;
        public static float HoverCollective => Gravity / MaxLift;

        private ZomberaMain _host;
        private Node3D _root;
        private Node3D _cachedK9Root;

        // Live demo state.
        public float HeliAltitude { get; private set; }
        public float HeliFuel { get; private set; } = 100f;
        public float TurretAzimuth { get; private set; }
        public int ShellsFired { get; private set; }
        public int RoadblockCount { get; private set; }
        public float TramT { get; private set; }
        public bool SirenOn { get; private set; } = true;
        public float RotorAngle { get; private set; }
        public float TrailerArticulationRad { get; private set; }

        private float _heliVertVel;
        private float _clockSec;
        private float _motoWheelAngle;
        private float _trailerDemoPhase;

        private VehicleSuspensionState _policeSusp;
        private VehicleSuspensionState _ambulanceSusp;
        private VehicleSuspensionState _fireSusp;
        private VehicleSuspensionState _truckSusp;
        private VehicleSuspensionState _trailerSusp;
        private VehicleLightingState _policeLights;
        private VehicleLightingState _ambulanceLights;
        private VehicleLightingState _fireLights;
        private VehicleDoorSwingState _policeDoors;

        private readonly Vector3 _tramA = new(-120f, 0f, 40f);   // G29 rail corridor endpoints
        private readonly Vector3 _tramB = new(120f, 0f, 40f);
        private static readonly Vector3 PoliceAnchor = new(20f, 0f, 10f);
        private static readonly Vector3 AmbulanceAnchor = new(28f, 0f, 14f);
        private static readonly Vector3 FireAnchor = new(36f, 0f, 18f);
        private static readonly Vector3 TruckAnchor = new(-24f, 0f, 24f);
        private static readonly Vector3 MotoAnchor = new(0f, 0f, -30f);

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            var sites = ExtendedVehicleCatalog.RoadblockSites(6);
            RoadblockCount = sites.Count;
            if (_host != null)
            {
                _root = new Node3D { Name = "G58ExtendedVehicles" };
                _host.AddChild(_root);
                BuildAllVisuals(sites);
            }
        }

        public void ToggleSiren() => SirenOn = !SirenOn;

        public void TriggerPoliceDoorCue(bool driverSide = true) =>
            VehicleDoorSwingSolver.TriggerEnterExitCue(ref _policeDoors, driverSide);

        public void FireCannon() => ShellsFired++;

        public void Tick(float dt)
        {
            float clampedDt = Math.Clamp(dt, 0f, 0.1f);
            if (clampedDt <= 0f) return;
            _clockSec += clampedDt;

            TramT += clampedDt * 0.05f;
            if (TramT > 1f) TramT -= 1f;

            TurretAzimuth += clampedDt * 0.2f;
            if (TurretAzimuth > MathF.Tau) TurretAzimuth -= MathF.Tau;

            RotorAngle += clampedDt * (6f + HeliAltitude * 0.5f);
            if (RotorAngle > MathF.Tau) RotorAngle -= MathF.Tau;

            // Articulated trailer hitch yaw sweep (clamped safely within ±MaxJackknifeRad).
            _trailerDemoPhase += clampedDt * 0.45f;
            TrailerArticulationRad = Math.Clamp(MathF.Sin(_trailerDemoPhase) * 0.42f, -MaxJackknifeRad, MaxJackknifeRad);

            // Evaluate emergency fleet lighting (Police, Ambulance, Fire) + subtle idle/alert door & suspension state.
            bool liveSiren = SirenOn || (_host?.VehiclePhysics?.State?.SirenOn == true);
            VehicleLightingSolver.Evaluate(ref _policeLights, 0f, 0f, false, false, 0f, true, false, EmergencyServiceKind.Police, liveSiren, _clockSec);
            VehicleLightingSolver.Evaluate(ref _ambulanceLights, 0f, 0f, false, false, 0f, true, false, EmergencyServiceKind.Ambulance, liveSiren, _clockSec);
            VehicleLightingSolver.Evaluate(ref _fireLights, 0f, 0f, false, false, 0f, true, false, EmergencyServiceKind.Fire, liveSiren, _clockSec);
            VehicleDoorSwingSolver.Step(ref _policeDoors, clampedDt);

            if (_root != null)
                SyncAllVisuals(clampedDt);

            EnforceK9ZeroVehicleClipping();
        }

        public void Dispose()
        {
            DisposeVisuals();
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null;
            _cachedK9Root = null;
            _host = null;
        }

        // Runs after TickParityG37 (K9Companion.Update) every frame so the K9 never clips into
        // the starter sedan trunk, extra parked vehicles, road traffic, or extended fleet vehicles.
        private void EnforceK9ZeroVehicleClipping()
        {
            var k9 = _host?.K9Companion;
            if (k9 == null || k9.IsFenceLeaping) return;
            var pos = k9.Dog.Position;
            if (!TryPushK9OutOfWorldVehicles(ref pos)) return;

            pos.Y = GroundAt(pos.X, pos.Z);
            k9.Dog.Position = pos;
            SyncK9VisualRootPosition(pos);
        }

        private bool TryPushK9OutOfWorldVehicles(ref Vector3 pos)
        {
            var moved = false;
            if (_host.Subsystems?.GameplaySystem is GodotPlaytestController pt && pt.WorldRenderer is { } wr)
            {
                if (wr.TryGetStarterVehicleObb(out var vPos, out var vBasis, out var vAabb))
                    moved |= GodotVehicleLampAnchors.TryPushOutOfVehicleObb(ref pos, vPos, vBasis, vAabb);
                moved |= wr.ResolveK9ExtraVehiclesPushout(ref pos);
            }
            var surface = (_host.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            if (surface != null)
            {
                float wx = pos.X, wz = pos.Z;
                if (surface.ResolveParkedVehiclePushout(ref wx, ref wz)) { pos.X = wx; pos.Z = wz; moved = true; }
            }
            if (_fleetPlaced) moved |= PushK9OutOfExtendedFleet(ref pos);
            return moved;
        }

        private void SyncK9VisualRootPosition(Vector3 pos)
        {
            if (_cachedK9Root == null || !GodotObject.IsInstanceValid(_cachedK9Root))
                _cachedK9Root = _host.GetNodeOrNull<Node3D>("G37_K9Companion");
            if (_cachedK9Root != null && GodotObject.IsInstanceValid(_cachedK9Root))
                _cachedK9Root.Position = new Vector3(pos.X, pos.Y + 0.02f, pos.Z);
        }

        // --- Walkable road/terrain grounding helpers (zero GC) ---

        private float GroundAt(float x, float z)
        {
            var terrain = _host?.WorldScene?.Terrain;
            var surface = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            if (surface != null) return surface.SampleGroundY(terrain, x, z);
            return terrain != null ? terrain.Sample(x, z) : 0f;
        }

        private void SampleFourPointGround(
            float x, float z, float yawRad, float halfLen, float halfWid,
            out float yCenter, out float yFront, out float yRear, out float yLeft, out float yRight)
        {
            float fx = MathF.Sin(yawRad);
            float fz = MathF.Cos(yawRad);
            float lx = fz;
            float lz = -fx;

            yCenter = GroundAt(x, z);
            yFront = GroundAt(x + fx * halfLen, z + fz * halfLen);
            yRear = GroundAt(x - fx * halfLen, z - fz * halfLen);
            yLeft = GroundAt(x + lx * halfWid, z + lz * halfWid);
            yRight = GroundAt(x - lx * halfWid, z - lz * halfWid);
        }

        private Transform3D BuildGroundedTransform(float x, float z, float yawRad, float halfLen, float halfWid, float liftY, ref VehicleSuspensionState susp, float dt)
        {
            SampleFourPointGround(x, z, yawRad, halfLen, halfWid, out float yc, out float yf, out float yr, out float yl, out float yri);
            VehicleSuspensionSolver.Step(ref susp, yf, yr, yl, yri, halfLen * 2f, halfWid * 2f, 0f, 0f, dt);
            var basis = VehicleSuspensionSolver.BuildUprightBasis(yawRad, susp.TotalPitchRad, susp.TotalRollRad);
            float avgY = (yc * 2f + yf + yr) * 0.25f;
            return new Transform3D(basis, new Vector3(x, MathF.Max(yc, avgY) + liftY + susp.DynamicHeaveM, z));
        }

        // --- Deterministic headless physics helpers (GPU-free) ---

        private void StepHeli(float collective, float groundY, float dt)
        {
            _heliVertVel += (collective * MaxLift - Gravity) * dt;
            HeliAltitude += _heliVertVel * dt;
            if (HeliAltitude <= groundY)
            {
                HeliAltitude = groundY;
                if (_heliVertVel < 0f) _heliVertVel = 0f;
            }
            HeliFuel = MathF.Max(0f, HeliFuel - 0.8f * dt);
        }

        // Rigid-bar hitch articulation step with jackknife clamp (<= MaxJackknifeRad).
        public static void StepTrailerHitch(
            ref Vector2 trailerPos, ref Vector2 trailerHeading,
            Vector2 towPos, Vector2 towHeading,
            float hitchLen = HitchLengthM, float maxJackknifeRad = MaxJackknifeRad)
        {
            var toTrailer = trailerPos - towPos;
            if (toTrailer.LengthSquared() > 1e-6f)
                trailerHeading = toTrailer.Normalized();

            float jackAngle = AngleBetween(towHeading, -trailerHeading);
            if (MathF.Abs(jackAngle) > maxJackknifeRad)
            {
                float clamped = MathF.Sign(jackAngle) * maxJackknifeRad;
                trailerHeading = -Rotate(towHeading, clamped).Normalized();
            }
            trailerPos = towPos + trailerHeading * hitchLen;
        }

        private static float PingPong(float t) => 1f - MathF.Abs(2f * t - 1f);

        private static Vector2 Rotate(Vector2 v, float r)
        {
            float c = MathF.Cos(r), s = MathF.Sin(r);
            return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
        }

        private static float AngleBetween(Vector2 a, Vector2 b) => Wrap(MathF.Atan2(b.Y, b.X) - MathF.Atan2(a.Y, a.X));

        private static float Wrap(float a)
        {
            while (a > MathF.PI) a -= MathF.Tau;
            while (a < -MathF.PI) a += MathF.Tau;
            return a;
        }
    }
}
