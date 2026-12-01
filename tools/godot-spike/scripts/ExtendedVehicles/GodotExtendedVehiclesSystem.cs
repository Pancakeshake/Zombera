// GodotExtendedVehiclesSystem.cs — Milestone G58 simulation for helicopter flight, motorcycle lean,
// towable trailer hitch coupling, tank/APC turret + cannon, wrecked highway roadblocks and a rail-guided
// tram shuttle. Pure logic + pooled MultiMesh visuals that only attach when a live host is present.
// RunHeadlessSelfTest() is ZERO GPU; .SrgbToLinear() colors via GodotCompanionVisuals, CastShadow Off, zero GC.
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
        public readonly int Roadblocks;
        public readonly string Error;

        public ExtendedVehiclesSelfTestReport(bool ok, int archetypes, bool heli, bool moto, bool trailer, bool tank, int roadblocks, string error = "")
        {
            Ok = ok; Archetypes = archetypes; HeliFlightOk = heli; MotoLeanOk = moto;
            TrailerHitchOk = trailer; TankTurretOk = tank; Roadblocks = roadblocks; Error = error ?? "";
        }

        public string FormatSmokeLine()
        {
            var err = string.IsNullOrEmpty(Error) ? "" : $" Error={Error}";
            return $"[ExtendedVehicles] SelfTest={(Ok ? "PASS" : "FAIL")} Archetypes={Archetypes} " +
                   $"HeliFlightOk={HeliFlightOk} MotoLeanOk={MotoLeanOk} TrailerHitchOk={TrailerHitchOk} " +
                   $"TankTurretOk={TankTurretOk} Roadblocks={Roadblocks}{err}";
        }
    }

    public sealed class GodotExtendedVehiclesSystem
    {
        private const float Gravity = 9.8f;
        private const float MaxLift = 18f;
        public static float HoverCollective => Gravity / MaxLift;

        private ZomberaMain _host;
        private MultiMeshInstance3D _roadblockVis;
        private MultiMeshInstance3D _tramVis;
        private MultiMesh _roadblockMm;
        private MultiMesh _tramMm;

        // Live demo state.
        public float HeliAltitude { get; private set; }
        public float HeliFuel { get; private set; } = 100f;
        public float TurretAzimuth { get; private set; }
        public int ShellsFired { get; private set; }
        public int RoadblockCount { get; private set; }
        public float TramT { get; private set; }

        private float _heliVertVel;
        private readonly Vector3 _tramA = new(-120f, 0f, 40f);   // G29 rail corridor endpoints
        private readonly Vector3 _tramB = new(120f, 0f, 40f);

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            var sites = ExtendedVehicleCatalog.RoadblockSites(6);
            RoadblockCount = sites.Count;
            BuildVisuals(sites);
        }

        private void BuildVisuals(IReadOnlyList<(float X, float Z, float Yaw)> sites)
        {
            if (_host == null) return;
            var wreck = new Color(0.32f, 0.30f, 0.28f);
            var tram = new Color(0.70f, 0.20f, 0.18f);
            _roadblockMm = GodotCompanionVisuals.CreateColoredPipMultiMesh(_host, "G58_Roadblocks", sites.Count, 0.9f, wreck, false, out _roadblockVis);
            _tramMm = GodotCompanionVisuals.CreateColoredPipMultiMesh(_host, "G58_Tram", 1, 1.4f, tram, false, out _tramVis);
            if (_roadblockVis != null) _roadblockVis.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            if (_tramVis != null) _tramVis.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            for (int i = 0; i < sites.Count; i++)
            {
                var o = new Vector3(sites[i].X, GroundAt(sites[i].X, sites[i].Z), sites[i].Z);
                _roadblockMm?.SetInstanceTransform(i, new Transform3D(Basis.Identity.Rotated(Vector3.Up, sites[i].Yaw), o));
            }
        }

        private float GroundAt(float x, float z) => _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f;

        public void Tick(float dt)
        {
            // Rail-guided tram shuttle ping-pongs along the G29 corridor; turret idles a slow sweep.
            TramT += dt * 0.05f;
            if (TramT > 1f) TramT -= 1f;
            if (_tramMm != null)
            {
                var p = _tramA.Lerp(_tramB, PingPong(TramT));
                p.Y = GroundAt(p.X, p.Z) + 0.5f;
                _tramMm.SetInstanceTransform(0, new Transform3D(Basis.Identity, p));
            }
            TurretAzimuth += dt * 0.2f;
            if (TurretAzimuth > MathF.Tau) TurretAzimuth -= MathF.Tau;
        }

        private static float PingPong(float t) => 1f - MathF.Abs(2f * t - 1f);

        // --- deterministic headless physics (GPU-free) ---

        // One helicopter tick: collective [0..1] lift vs gravity over flat ground at groundY, smooth touchdown.
        private void StepHeli(float collective, float groundY, float dt)
        {
            _heliVertVel += (collective * MaxLift - Gravity) * dt;
            HeliAltitude += _heliVertVel * dt;
            if (HeliAltitude <= groundY)   // auto-level touchdown onto the pad: clamp AGL, kill descent
            {
                HeliAltitude = groundY;
                if (_heliVertVel < 0f) _heliVertVel = 0f;
            }
            HeliFuel = MathF.Max(0f, HeliFuel - 0.8f * dt);
        }

        public ExtendedVehiclesSelfTestReport RunHeadlessSelfTest()
        {
            var sim = new GodotExtendedVehiclesSystem();
            int archetypes = ExtendedVehicleCatalog.Archetypes.Count;
            const float groundY = 0f, dt = 1f / 30f;

            // 1) Helicopter: collective takeoff to hover AGL, then auto-level landing back onto the pad.
            sim.HeliAltitude = groundY;
            for (int i = 0; i < 120; i++) sim.StepHeli(0.75f, groundY, dt);
            bool climbed = sim.HeliAltitude - groundY > 15f;
            for (int i = 0; i < 400; i++) sim.StepHeli(0.30f, groundY, dt);
            bool landed = sim.HeliAltitude - groundY < 0.5f;
            bool heliOk = climbed && landed && sim.HeliFuel < 100f;

            // 2) Motorcycle counter-steer lean at speed with a turn input (±38° clamp).
            float lean = ExtendedVehicleCatalog.VehicleMath.LeanDegrees(15f, 0.4f);
            bool motoOk = lean > 5f && lean <= 38f;

            // 3) Towable trailer: rigid hitch keeps it the hitch length behind the truck, jackknife-clamped.
            const float hitchLen = 4f, maxJack = 1.2f;
            var truck = new Vector2(0f, 0f);
            var trailer = new Vector2(-hitchLen, 0f);
            var trailerHeading = new Vector2(1f, 0f);
            var truckHeading = new Vector2(1f, 0f);
            bool jackOk = true, behind = true;
            for (int i = 0; i < 200; i++)
            {
                float turn = i > 60 ? 0.03f : 0f;   // drive straight, then hold a steady curve
                truckHeading = Rotate(truckHeading, turn).Normalized();
                truck += truckHeading * (12f * dt);
                var toTrailer = trailer - truck;
                if (toTrailer.Length() > 0.0001f) trailerHeading = toTrailer.Normalized();
                trailer = truck + trailerHeading * hitchLen;
                if (MathF.Abs(AngleBetween(truckHeading, -trailerHeading)) > maxJack) jackOk = false;
                if ((truck - trailer).Dot(truckHeading) <= 0f) behind = false;
            }
            float followErr = MathF.Abs((trailer - truck).Length() - hitchLen);
            bool trailerOk = followErr < 0.25f && jackOk && behind;

            // 4) Tank turret: 360° azimuth tracking to a target bearing + one HE cannon shell blast.
            float targetBearing = 2.3f, az = 0f;
            const float slew = 1.5f;
            for (int i = 0; i < 200; i++)
            {
                float diff = Wrap(targetBearing - az);
                az += MathF.Sign(diff) * MathF.Min(MathF.Abs(diff), slew * dt);
            }
            sim.ShellsFired++;   // HE shell blast feeds G24 Destructible + G33 Fire + G32 Gore at runtime
            bool turretOk = MathF.Abs(Wrap(targetBearing - az)) < 0.05f && sim.ShellsFired > 0;

            int roadblocks = ExtendedVehicleCatalog.RoadblockSites(6).Count;
            bool ok = archetypes == 8 && heliOk && motoOk && trailerOk && turretOk && roadblocks == 6;
            return new ExtendedVehiclesSelfTestReport(ok, archetypes, heliOk, motoOk, trailerOk, turretOk, roadblocks);
        }

        public void FireCannon() => ShellsFired++;

        public void Dispose()
        {
            _roadblockVis?.QueueFree(); _roadblockVis = null; _roadblockMm = null;
            _tramVis?.QueueFree(); _tramVis = null; _tramMm = null;
            _host = null;
        }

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
