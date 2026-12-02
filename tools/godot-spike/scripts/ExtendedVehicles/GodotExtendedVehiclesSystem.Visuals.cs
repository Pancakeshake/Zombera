// GodotExtendedVehiclesSystem.Visuals.cs — Pooled MultiMesh visuals for G58 extended fleet:
// Helipad + Heli, Tank + Turret, Police Interceptor, Ambulance, Fire Truck (all 3 with alternating
// red-blue emergency lightbars), +Z-aligned leaning Motorcycle with spinning wheels, articulated
// ConstructionTruck + TrailerURP with hitch bar, Tram shuttle, Roadblocks + smoke wisps.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on ALL SetInstanceColor, zero GC in Tick.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotExtendedVehiclesSystem
    {
        private const float MotoWheelRadius = 0.30f;
        private const float MotoCruiseMps = 8f;
        private const int LightbarPoolCap = 40;
        private const int RoadblockSmokeCap = 12;

        private static readonly Aabb PoliceBodyAabb = new(new Vector3(-0.93f, 0.26f, -2.15f), new Vector3(1.86f, 1.24f, 4.30f));
        private static readonly Aabb AmbulanceBodyAabb = new(new Vector3(-1.07f, 0.28f, -2.525f), new Vector3(2.14f, 1.92f, 4.925f));
        private static readonly Aabb FireBodyAabb = new(new Vector3(-1.175f, 0.225f, -3.40f), new Vector3(2.35f, 1.85f, 6.80f));
        private static readonly Aabb TruckBodyAabb = new(new Vector3(-1.075f, 0.235f, -2.625f), new Vector3(2.15f, 1.45f, 4.775f));
        private static readonly Aabb TrailerBodyAabb = new(new Vector3(-0.99f, 0.35f, -1.80f), new Vector3(1.98f, 0.86f, 3.60f));
        private static readonly Color ColFlushHeadlight = new(1.00f, 0.94f, 0.80f);
        private static readonly Color ColFlushTaillight = new(0.86f, 0.10f, 0.08f);

        private MultiMesh _roadblockMm, _tramMm, _lightbarMm, _roadblockSmokeMm, _fleetBodyMm, _doorMm;
        private MultiMeshInstance3D _heliRotor, _tankTurret, _moto;
        private MeshInstance3D[] _motoWheels;
        private Vector3[] _roadblockWorldPos;
        private Transform3D _policeXform, _ambulanceXform, _fireXform, _truckXform, _trailerXform;
        private bool _fleetPlaced;

        private static readonly Color ColPoliceBody = new(0.08f, 0.09f, 0.12f);
        private static readonly Color ColPoliceStripe = new(0.92f, 0.93f, 0.95f);
        private static readonly Color ColAmbulanceBody = new(0.93f, 0.94f, 0.95f);
        private static readonly Color ColAmbulanceStripe = new(0.84f, 0.14f, 0.14f);
        private static readonly Color ColFireBody = new(0.76f, 0.12f, 0.10f);
        private static readonly Color ColFireLadder = new(0.76f, 0.78f, 0.80f);
        private static readonly Color ColTruckYellow = new(0.84f, 0.64f, 0.14f);
        private static readonly Color ColTrailerBed = new(0.32f, 0.34f, 0.36f);
        private static readonly Color ColHitchSteel = new(0.18f, 0.19f, 0.21f);
        private static readonly Color ColRoadblockSmoke = new(0.20f, 0.20f, 0.22f, 0.55f);

        private void BuildAllVisuals(IReadOnlyList<(float X, float Z, float Yaw)> sites)
        {
            var wreckCol = new Color(0.32f, 0.30f, 0.28f);
            var tramCol = new Color(0.70f, 0.20f, 0.18f);
            _roadblockMm = GodotCompanionVisuals.CreateColoredPipMultiMesh(_root, "G58_Roadblocks", sites.Count, 0.9f, wreckCol, false, out var rbVis);
            _tramMm = GodotCompanionVisuals.CreateColoredPipMultiMesh(_root, "G58_Tram", 1, 1.4f, tramCol, false, out var tramVis);
            if (rbVis != null) rbVis.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            if (tramVis != null) tramVis.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

            _roadblockWorldPos = new Vector3[sites.Count];
            for (int i = 0; i < sites.Count; i++)
            {
                var o = new Vector3(sites[i].X, GroundAt(sites[i].X, sites[i].Z) + 0.45f, sites[i].Z);
                _roadblockWorldPos[i] = o;
                _roadblockMm?.SetInstanceTransform(i, new Transform3D(Basis.Identity.Rotated(Vector3.Up, sites[i].Yaw), o));
            }

            BuildPart("G58_Helipad", 1, 3f, new Color(0.90f, 0.90f, 0.90f), true, new Vector3(60f, 0f, 60f), 0.05f, false);
            BuildPart("G58_HeliBody", 5, 0.8f, new Color(0.15f, 0.18f, 0.22f), false, new Vector3(60f, 0f, 60f), 1.2f, false);
            _heliRotor = BuildPart("G58_HeliRotor", 4, 0.5f, new Color(0.08f, 0.08f, 0.08f), false, new Vector3(60f, 0f, 60f), 3f, true);
            BuildPart("G58_TankHull", 4, 0.9f, new Color(0.20f, 0.24f, 0.15f), false, new Vector3(-40f, 0f, -20f), 0.7f, false);
            _tankTurret = BuildPart("G58_TankTurret", 3, 0.7f, new Color(0.22f, 0.26f, 0.16f), false, new Vector3(-40f, 0f, -20f), 1.6f, false);

            BuildMotorcycleVisual();
            _fleetBodyMm = BuildBoxMultiMesh("G58_FleetBodies", 24, 0.55f, 0.35f, unshaded: false, alpha: false);
            _lightbarMm = BuildBoxMultiMesh("G58_EmergencyLightbars", LightbarPoolCap, 0.1f, 0f, unshaded: true, alpha: false);
            _doorMm = BuildBoxMultiMesh("G58_FleetDoors", 4, 0.45f, 0.40f, unshaded: false, alpha: false);
            _roadblockSmokeMm = BuildSmokeMultiMesh("G58_RoadblockSmoke", RoadblockSmokeCap);
            _fleetPlaced = false;
        }

        private void BuildMotorcycleVisual()
        {
            // +Z-aligned motorcycle cluster so Z-axis roll banks sideways cleanly and wheels spin along +Z.
            var mm = GodotCompanionVisuals.CreateColoredPipMultiMesh(_root, "G58_Motorcycle", 3, 0.34f, new Color(0.11f, 0.11f, 0.14f), false, out _moto);
            if (_moto == null || mm == null) return;
            _moto.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            for (int i = 0; i < 3; i++)
                mm.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(0f, 0.16f + (i == 1 ? 0.14f : 0f), (i - 1) * 0.48f)));

            _motoWheels = new MeshInstance3D[2];
            var wheelMesh = new CylinderMesh
            {
                TopRadius = MotoWheelRadius,
                BottomRadius = MotoWheelRadius,
                Height = 0.12f,
                RadialSegments = 10,
                Rings = 1,
                Material = new StandardMaterial3D { AlbedoColor = new Color(0.04f, 0.04f, 0.05f), Roughness = 0.88f }
            };
            for (int i = 0; i < 2; i++)
            {
                _motoWheels[i] = new MeshInstance3D { Name = $"MotoWheel{i}", Mesh = wheelMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                _moto.AddChild(_motoWheels[i]);
            }
        }

        private MultiMeshInstance3D BuildPart(string name, int n, float r, Color srgb, bool unshaded, Vector3 pos, float height, bool cross)
        {
            var mm = GodotCompanionVisuals.CreateColoredPipMultiMesh(_root, name, n, r, srgb, unshaded, out var inst);
            if (inst != null) inst.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            pos.Y = GroundAt(pos.X, pos.Z) + height;
            if (inst != null) inst.Position = pos;
            for (int i = 0; i < n; i++)
            {
                var local = cross
                    ? new Vector3(MathF.Cos(i * MathF.Tau / n), 0f, MathF.Sin(i * MathF.Tau / n)) * (r * 4f)
                    : new Vector3((i - (n - 1) * 0.5f) * r * 1.6f, 0f, 0f);
                mm?.SetInstanceTransform(i, new Transform3D(Basis.Identity, local));
            }
            return inst;
        }

        private MultiMesh BuildBoxMultiMesh(string name, int cap, float rough, float metallic, bool unshaded, bool alpha)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = cap,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = rough, Metallic = metallic };
            if (unshaded) mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            if (alpha) { mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha; mat.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled; }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        private MultiMesh BuildSmokeMultiMesh(string name, int cap)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = cap,
                VisibleInstanceCount = 0,
                Mesh = new SphereMesh { Radius = 0.45f, Height = 0.85f, RadialSegments = 8, Rings = 4 }
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                Roughness = 1f,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
            };
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }

        private void SyncAllVisuals(float dt)
        {
            if (_tramMm != null)
            {
                var p = _tramA.Lerp(_tramB, PingPong(TramT));
                p.Y = GroundAt(p.X, p.Z) + 0.55f;
                _tramMm.SetInstanceTransform(0, new Transform3D(Basis.Identity, p));
            }
            if (_heliRotor != null) _heliRotor.Rotation = new Vector3(0f, RotorAngle, 0f);
            if (_tankTurret != null) _tankTurret.Rotation = new Vector3(0f, TurretAzimuth, 0f);

            SyncMotorcycleVisual(dt);
            SyncFleetBodiesAndTrailer(dt);
            SyncEmergencyLightbars();
            SyncPoliceDoorVisual();
            SyncRoadblockSmoke();
        }

        private void SyncMotorcycleVisual(float dt)
        {
            if (_moto == null) return;
            SampleFourPointGround(MotoAnchor.X, MotoAnchor.Z, 0f, 0.85f, 0.35f, out float yc, out float yf, out float yr, out float yl, out float yri);
            VehicleSuspensionSolver.ComputeGroundSlope(yf, yr, yl, yri, 1.7f, 0.7f, out float slopePitch, out float slopeRoll);
            float turnRate = 0.5f * MathF.Sin(_clockSec);
            float leanRad = ExtendedVehicleCatalog.VehicleMath.LeanDegrees(18f, turnRate) * (MathF.PI / 180f);
            // Motorcycle banks INWARD into the turn (-leanRad around +Z) while preserving non-inverted hill roll (+slopeRoll).
            float bikeRoll = Math.Clamp(slopeRoll - leanRad, -0.68f, 0.68f);
            _moto.Position = new Vector3(MotoAnchor.X, yc + MotoWheelRadius + 0.08f, MotoAnchor.Z);
            _moto.Rotation = new Vector3(slopePitch, 0f, bikeRoll);

            _motoWheelAngle = (_motoWheelAngle + MotoCruiseMps * dt / MotoWheelRadius) % MathF.Tau;
            float cth = MathF.Cos(_motoWheelAngle), sth = MathF.Sin(_motoWheelAngle);
            // Det +1 right-handed basis rolling around local +X axle for +Z forward travel.
            var wb = new Basis(new Vector3(0f, -cth, -sth), new Vector3(1f, 0f, 0f), new Vector3(0f, -sth, cth));
            _motoWheels[0].Transform = new Transform3D(wb, new Vector3(0f, -0.08f, 0.72f));
            _motoWheels[1].Transform = new Transform3D(wb, new Vector3(0f, -0.08f, -0.72f));
        }

        private void SyncFleetBodiesAndTrailer(float dt)
        {
            if (_fleetBodyMm == null) return;
            if (!_fleetPlaced)
            {
                _policeXform = BuildGroundedTransform(PoliceAnchor.X, PoliceAnchor.Z, 0f, 2.0f, 0.90f, 0.04f, ref _policeSusp, 0.05f);
                _ambulanceXform = BuildGroundedTransform(AmbulanceAnchor.X, AmbulanceAnchor.Z, 0.12f, 2.5f, 1.02f, 0.04f, ref _ambulanceSusp, 0.05f);
                _fireXform = BuildGroundedTransform(FireAnchor.X, FireAnchor.Z, -0.10f, 3.3f, 1.15f, 0.04f, ref _fireSusp, 0.05f);
                _fleetPlaced = true;
            }

            int idx = 0;
            // Police Interceptor (body + cabin + white door trim)
            EmitFleetBox(ref idx, _policeXform, new Vector3(0f, 0.62f, 0f), new Vector3(1.86f, 0.72f, 4.30f), ColPoliceBody);
            EmitFleetBox(ref idx, _policeXform, new Vector3(0f, 1.22f, -0.12f), new Vector3(1.62f, 0.56f, 2.15f), ColPoliceStripe);

            // Ambulance (cab + rear medical box + red medical stripe)
            EmitFleetBox(ref idx, _ambulanceXform, new Vector3(0f, 0.78f, 1.45f), new Vector3(2.04f, 1.05f, 1.90f), ColAmbulanceBody);
            EmitFleetBox(ref idx, _ambulanceXform, new Vector3(0f, 1.24f, -0.85f), new Vector3(2.14f, 1.92f, 3.35f), ColAmbulanceBody);
            EmitFleetBox(ref idx, _ambulanceXform, new Vector3(0f, 1.15f, -0.85f), new Vector3(2.18f, 0.24f, 3.38f), ColAmbulanceStripe);

            // Fire Truck (cab + pump body + roof ladder)
            EmitFleetBox(ref idx, _fireXform, new Vector3(0f, 1.15f, 0f), new Vector3(2.35f, 1.85f, 6.80f), ColFireBody);
            EmitFleetBox(ref idx, _fireXform, new Vector3(0f, 2.22f, -0.45f), new Vector3(0.72f, 0.24f, 5.10f), ColFireLadder);

            // Construction Truck + articulated hitch bar + TrailerURP grounded strictly upright
            float truckYaw = MathF.Sin(_trailerDemoPhase * 0.5f) * 0.24f;
            _truckXform = BuildGroundedTransform(TruckAnchor.X, TruckAnchor.Z, truckYaw, 2.6f, 1.05f, 0.04f, ref _truckSusp, dt);
            EmitFleetBox(ref idx, _truckXform, new Vector3(0f, 0.96f, 0.95f), new Vector3(2.15f, 1.45f, 2.40f), ColTruckYellow);
            EmitFleetBox(ref idx, _truckXform, new Vector3(0f, 0.74f, -1.35f), new Vector3(2.10f, 0.80f, 2.55f), ColTrailerBed);

            var hitchWorld = _truckXform.Origin + _truckXform.Basis * new Vector3(0f, 0.52f, -2.75f);
            float trailerYaw = truckYaw + TrailerArticulationRad;
            var trailerCenterXZ = new Vector2(hitchWorld.X - MathF.Sin(trailerYaw) * 2.15f, hitchWorld.Z - MathF.Cos(trailerYaw) * 2.15f);
            _trailerXform = BuildGroundedTransform(trailerCenterXZ.X, trailerCenterXZ.Y, trailerYaw, 1.9f, 0.96f, 0.04f, ref _trailerSusp, dt);
            EmitFleetBox(ref idx, _trailerXform, new Vector3(0f, 0.52f, 1.95f), new Vector3(0.18f, 0.14f, 0.85f), ColHitchSteel);
            EmitFleetBox(ref idx, _trailerXform, new Vector3(0f, 0.78f, 0f), new Vector3(1.98f, 0.86f, 3.60f), ColTrailerBed);

            _fleetBodyMm.VisibleInstanceCount = idx;
        }

        private void SyncEmergencyLightbars()
        {
            if (_lightbarMm == null) return;
            int idx = 0;
            EmitLightbarForVehicle(ref idx, _policeXform, _policeLights, 1.58f, 0.05f, 0.52f);
            EmitLightbarForVehicle(ref idx, _ambulanceXform, _ambulanceLights, 2.28f, 0.72f, 0.64f);
            EmitLightbarForVehicle(ref idx, _fireXform, _fireLights, 2.18f, 2.45f, 0.74f);
            EmitFlushFleetLamps(ref idx, _policeXform, PoliceBodyAabb);
            EmitFlushFleetLamps(ref idx, _ambulanceXform, AmbulanceBodyAabb);
            EmitFlushFleetLamps(ref idx, _fireXform, FireBodyAabb);
            EmitFlushFleetLamps(ref idx, _truckXform, TruckBodyAabb);
            _lightbarMm.VisibleInstanceCount = idx;
        }

        private void EmitFlushFleetLamps(ref int idx, Transform3D xf, Aabb bodyAabb)
        {
            var spec = GodotVehicleLampAnchors.ComputeAnchors(bodyAabb);
            var sz = VehicleLampRigSpec.LensMeshSize;
            EmitLightPod(ref idx, xf, spec.HeadlightLeft, sz, ColFlushHeadlight);
            EmitLightPod(ref idx, xf, spec.HeadlightRight, sz, ColFlushHeadlight);
            EmitLightPod(ref idx, xf, spec.TaillightLeft, sz, ColFlushTaillight);
            EmitLightPod(ref idx, xf, spec.TaillightRight, sz, ColFlushTaillight);
        }

        private bool PushK9OutOfExtendedFleet(ref Vector3 pos)
        {
            var moved = false;
            moved |= GodotVehicleLampAnchors.TryPushOutOfVehicleObb(ref pos, _policeXform.Origin, _policeXform.Basis, PoliceBodyAabb);
            moved |= GodotVehicleLampAnchors.TryPushOutOfVehicleObb(ref pos, _ambulanceXform.Origin, _ambulanceXform.Basis, AmbulanceBodyAabb);
            moved |= GodotVehicleLampAnchors.TryPushOutOfVehicleObb(ref pos, _fireXform.Origin, _fireXform.Basis, FireBodyAabb);
            moved |= GodotVehicleLampAnchors.TryPushOutOfVehicleObb(ref pos, _truckXform.Origin, _truckXform.Basis, TruckBodyAabb);
            moved |= GodotVehicleLampAnchors.TryPushOutOfVehicleObb(ref pos, _trailerXform.Origin, _trailerXform.Basis, TrailerBodyAabb);
            return moved;
        }

        private void EmitLightbarForVehicle(ref int idx, Transform3D xf, in VehicleLightingState lights, float roofY, float roofZ, float halfSpanX)
        {
            if (!lights.EmergencyRedLit && !lights.EmergencyBlueLit) return;
            if (lights.EmergencyRedLit)
                EmitLightPod(ref idx, xf, new Vector3(halfSpanX, roofY, roofZ), new Vector3(0.46f, 0.15f, 0.24f), VehicleLightingSolver.SrgbEmergencyRed);
            if (lights.EmergencyBlueLit)
                EmitLightPod(ref idx, xf, new Vector3(-halfSpanX, roofY, roofZ), new Vector3(0.46f, 0.15f, 0.24f), VehicleLightingSolver.SrgbEmergencyBlue);
            if (lights.EmergencyAccentLit)
                EmitLightPod(ref idx, xf, new Vector3(0f, roofY + 0.02f, roofZ), new Vector3(0.32f, 0.13f, 0.22f), lights.EmergencyAccentSrgb);
        }

        private void SyncPoliceDoorVisual()
        {
            if (_doorMm == null) return;
            if (!_policeDoors.AnyDoorMoving) { _doorMm.VisibleInstanceCount = 0; return; }
            int idx = 0;
            if (_policeDoors.DriverAngleRad > 0.01f)
            {
                VehicleDoorSwingSolver.ComputeDoorPanelTransform(
                    _policeXform.Origin, _policeXform.Basis, true, _policeDoors.DriverAngleRad,
                    0.94f, 0.78f, 0.62f, 1.04f, out _, out var doorBasis, out var center);
                _doorMm.SetInstanceTransform(idx, new Transform3D(doorBasis * Basis.FromScale(new Vector3(0.08f, 0.68f, 1.04f)), center));
                _doorMm.SetInstanceColor(idx++, ColPoliceStripe.SrgbToLinear());
            }
            _doorMm.VisibleInstanceCount = idx;
        }

        private void SyncRoadblockSmoke()
        {
            if (_roadblockSmokeMm == null || _roadblockWorldPos == null) return;
            int idx = 0;
            for (int i = 0; i < _roadblockWorldPos.Length && idx + 2 <= RoadblockSmokeCap; i++)
            {
                var basePos = _roadblockWorldPos[i];
                for (int p = 0; p < 2; p++)
                {
                    float phase = (_clockSec * 0.42f + i * 0.27f + p * 0.5f) % 1f;
                    var pos = basePos + new Vector3(MathF.Sin(_clockSec + i + p) * 0.25f * phase, 0.65f + phase * 2.4f, 0f);
                    float sc = 0.45f + phase * 0.85f;
                    var col = new Color(ColRoadblockSmoke.R, ColRoadblockSmoke.G, ColRoadblockSmoke.B, (1f - phase) * 0.52f);
                    _roadblockSmokeMm.SetInstanceTransform(idx, new Transform3D(Basis.FromScale(new Vector3(sc, sc * 0.85f, sc)), pos));
                    _roadblockSmokeMm.SetInstanceColor(idx++, col.SrgbToLinear());
                }
            }
            _roadblockSmokeMm.VisibleInstanceCount = idx;
        }

        private void EmitFleetBox(ref int idx, Transform3D xf, Vector3 localOffset, Vector3 size, Color srgb)
        {
            if (idx >= _fleetBodyMm.InstanceCount) return;
            _fleetBodyMm.SetInstanceTransform(idx, new Transform3D(xf.Basis * Basis.FromScale(size), xf.Origin + xf.Basis * localOffset));
            _fleetBodyMm.SetInstanceColor(idx++, srgb.SrgbToLinear());
        }

        private void EmitLightPod(ref int idx, Transform3D xf, Vector3 localOffset, Vector3 size, Color srgb)
        {
            if (idx >= LightbarPoolCap) return;
            _lightbarMm.SetInstanceTransform(idx, new Transform3D(xf.Basis * Basis.FromScale(size), xf.Origin + xf.Basis * localOffset));
            _lightbarMm.SetInstanceColor(idx++, srgb.SrgbToLinear());
        }

        private void DisposeVisuals()
        {
            _roadblockMm = _tramMm = _lightbarMm = _roadblockSmokeMm = _fleetBodyMm = _doorMm = null;
            _heliRotor = _tankTurret = _moto = null;
            _motoWheels = null;
            _roadblockWorldPos = null;
            _fleetPlaced = false;
        }
    }
}
