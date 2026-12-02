// GodotVehicleLampAnchors.cs — Shared AABB-anchored headlight/taillight placement helper & K9 OBB clearance
// for parked/starter vehicles (GodotPlaytestWorldRenderer.Props), driven vehicles (GodotMountedDrivingController),
// pooled GLB traffic vehicles (GodotVehiclePool), and extended fleet visuals (GodotExtendedVehiclesSystem).
// Guarantees sleek recessed lamp housings strictly flush (<= 0.05m) onto each vehicle GLB's real local AABB.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly struct VehicleLampRigSpec
    {
        public static readonly Vector3 LensMeshSize = new(0.22f, 0.09f, 0.04f);

        public readonly Aabb LocalAabb;
        public readonly float ForwardSign;
        public readonly Vector3 HeadlightLeft;
        public readonly Vector3 HeadlightRight;
        public readonly Vector3 TaillightLeft;
        public readonly Vector3 TaillightRight;
        public readonly Vector3 HeadlightSpotLeft;
        public readonly Vector3 HeadlightSpotRight;

        public VehicleLampRigSpec(
            Aabb localAabb, float forwardSign,
            Vector3 headL, Vector3 headR, Vector3 tailL, Vector3 tailR,
            Vector3 spotL, Vector3 spotR)
        {
            LocalAabb = localAabb;
            ForwardSign = forwardSign;
            HeadlightLeft = headL;
            HeadlightRight = headR;
            TaillightLeft = tailL;
            TaillightRight = tailR;
            HeadlightSpotLeft = spotL;
            HeadlightSpotRight = spotR;
        }
    }

    public static class GodotVehicleLampAnchors
    {
        public const float DefaultRecessInsetM = 0.03f;
        public const float MaxAllowedFaceOffsetM = 0.05f;
        public const float K9ClearanceRadiusM = 0.68f;
        public const float LateralWidthFactor = 0.34f;
        public const float HeadlightHeightFactor = 0.42f;
        public const float TaillightHeightFactor = 0.46f;

        private const float SpotPitchDownDeg = 4.5f;
        private const float SpotLightEnergy = 11.5f;
        private const float SpotRangeM = 58.0f;
        private const float SpotAngleDeg = 36.0f;

        // Computes the true combined local-space visual AABB of all body MeshInstance3D children under root,
        // reading Mesh.GetAabb() directly so CustomAabb frustum-cull padding never inflates lamp anchors.
        public static Aabb GetVisualLocalAabb(Node3D root, Aabb fallback)
        {
            if (root == null || !GodotObject.IsInstanceValid(root)) return fallback;
            var found = false;
            var combined = default(Aabb);
            AccumulateMeshAabbs(root, Transform3D.Identity, ref found, ref combined);
            return found && combined.Size.X > 0.2f && combined.Size.Y > 0.2f && combined.Size.Z > 0.4f
                ? combined
                : fallback;
        }

        public static Aabb TransformAabb(Aabb aabb, Transform3D xform)
        {
            var p = aabb.Position;
            var e = aabb.End;
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (var mask = 0; mask < 8; mask++)
            {
                var corner = new Vector3(
                    (mask & 1) == 0 ? p.X : e.X,
                    (mask & 2) == 0 ? p.Y : e.Y,
                    (mask & 4) == 0 ? p.Z : e.Z);
                var w = xform * corner;
                min = new Vector3(MathF.Min(min.X, w.X), MathF.Min(min.Y, w.Y), MathF.Min(min.Z, w.Z));
                max = new Vector3(MathF.Max(max.X, w.X), MathF.Max(max.Y, w.Y), MathF.Max(max.Z, w.Z));
            }
            return new Aabb(min, max - min);
        }

        public static VehicleLampRigSpec ComputeFromMesh(Mesh mesh, Vector3 localOffset, float forwardSign = 1f)
        {
            var raw = mesh != null ? mesh.GetAabb() : new Aabb(new Vector3(-0.95f, 0f, -2.06f), new Vector3(1.90f, 1.18f, 4.12f));
            var shifted = new Aabb(raw.Position + localOffset, raw.Size);
            return ComputeAnchors(shifted, forwardSign);
        }

        public static VehicleLampRigSpec ComputeAnchors(Aabb localAabb, float forwardSign = 1f)
        {
            var sign = forwardSign < 0f ? -1f : 1f;
            var center = localAabb.GetCenter();
            var insetZ = MathF.Min(DefaultRecessInsetM, MathF.Max(0.01f, localAabb.Size.Z * 0.02f));
            var frontZ = sign > 0f ? (localAabb.End.Z - insetZ) : (localAabb.Position.Z + insetZ);
            var rearZ = sign > 0f ? (localAabb.Position.Z + insetZ) : (localAabb.End.Z - insetZ);

            var maxLat = MathF.Max(0.20f, localAabb.Size.X * 0.44f);
            var lateralX = Math.Clamp(localAabb.Size.X * LateralWidthFactor, MathF.Min(0.32f, maxLat), maxLat);
            var headlightY = localAabb.Position.Y + localAabb.Size.Y * HeadlightHeightFactor;
            var taillightY = localAabb.Position.Y + localAabb.Size.Y * TaillightHeightFactor;

            var headL = new Vector3(center.X - lateralX, headlightY, frontZ);
            var headR = new Vector3(center.X + lateralX, headlightY, frontZ);
            var tailL = new Vector3(center.X - lateralX, taillightY, rearZ);
            var tailR = new Vector3(center.X + lateralX, taillightY, rearZ);
            return new VehicleLampRigSpec(localAabb, sign, headL, headR, tailL, tailR, headL, headR);
        }

        public static void CreateStarterLampRig(
            Node3D vehicleRoot,
            List<SpotLight3D> spots,
            List<MeshInstance3D> headLenses,
            List<MeshInstance3D> tailLenses,
            out StandardMaterial3D taillightMat)
        {
            spots.Clear();
            headLenses.Clear();
            tailLenses.Clear();

            var headMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(1.0f, 0.96f, 0.86f),
                EmissionEnabled = true,
                Emission = new Color(1.0f, 0.92f, 0.74f),
                EmissionEnergyMultiplier = 1.65f,
                Roughness = 0.14f,
                Metallic = 0.20f
            };
            taillightMat = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.58f, 0.06f, 0.05f),
                EmissionEnabled = true,
                Emission = new Color(0.92f, 0.08f, 0.06f),
                EmissionEnergyMultiplier = 1.15f,
                Roughness = 0.16f,
                Metallic = 0.15f
            };
            var lensMesh = new BoxMesh { Size = VehicleLampRigSpec.LensMeshSize };

            for (var side = -1; side <= 1; side += 2)
            {
                var spot = new SpotLight3D
                {
                    Name = side < 0 ? "HeadlightL" : "HeadlightR",
                    Rotation = new Vector3(-Mathf.DegToRad(SpotPitchDownDeg), Mathf.Pi, 0f),
                    LightColor = new Color(1.0f, 0.94f, 0.82f),
                    LightEnergy = SpotLightEnergy,
                    SpotRange = SpotRangeM,
                    SpotAngle = SpotAngleDeg,
                    SpotAngleAttenuation = 2.4f,
                    SpotAttenuation = 1.4f,
                    ShadowEnabled = false,
                    Visible = false
                };
                var headLens = new MeshInstance3D
                {
                    Name = side < 0 ? "LensL" : "LensR",
                    Mesh = lensMesh,
                    MaterialOverride = headMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Visible = false
                };
                var tailLens = new MeshInstance3D
                {
                    Name = side < 0 ? "TaillightL" : "TaillightR",
                    Mesh = lensMesh,
                    MaterialOverride = taillightMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Visible = false
                };
                vehicleRoot.AddChild(spot); spots.Add(spot);
                vehicleRoot.AddChild(headLens); headLenses.Add(headLens);
                vehicleRoot.AddChild(tailLens); tailLenses.Add(tailLens);
            }
        }

        public static void ApplyAnchorsToRig(
            in VehicleLampRigSpec spec,
            List<SpotLight3D> spots,
            List<MeshInstance3D> headLenses,
            List<MeshInstance3D> tailLenses)
        {
            var spotYaw = spec.ForwardSign >= 0f ? Mathf.Pi : 0f;
            var spotRot = new Vector3(-Mathf.DegToRad(SpotPitchDownDeg), spotYaw, 0f);
            if (spots.Count == 2)
            {
                spots[0].Position = spec.HeadlightSpotLeft; spots[0].Rotation = spotRot;
                spots[1].Position = spec.HeadlightSpotRight; spots[1].Rotation = spotRot;
            }
            if (headLenses.Count == 2)
            {
                headLenses[0].Position = spec.HeadlightLeft;
                headLenses[1].Position = spec.HeadlightRight;
            }
            if (tailLenses.Count == 2)
            {
                tailLenses[0].Position = spec.TaillightLeft;
                tailLenses[1].Position = spec.TaillightRight;
            }
        }

        public static void SetLampRigState(
            List<SpotLight3D> spots,
            List<MeshInstance3D> headLenses,
            List<MeshInstance3D> tailLenses,
            StandardMaterial3D tailMat,
            bool headlightsOn,
            bool taillightsOn,
            bool braking)
        {
            for (var i = 0; i < spots.Count; i++)
                if (GodotObject.IsInstanceValid(spots[i])) spots[i].Visible = headlightsOn;
            for (var i = 0; i < headLenses.Count; i++)
                if (GodotObject.IsInstanceValid(headLenses[i])) headLenses[i].Visible = headlightsOn;
            if (tailMat != null)
                tailMat.EmissionEnergyMultiplier = braking ? 2.35f : 1.15f;
            for (var i = 0; i < tailLenses.Count; i++)
                if (GodotObject.IsInstanceValid(tailLenses[i])) tailLenses[i].Visible = taillightsOn;
        }

        // Pushes an actor (such as the K9 companion) cleanly out of a vehicle's horizontal OBB so its head/body
        // never clips into the rear trunk or side doors.
        public static bool TryPushOutOfVehicleObb(
            ref Vector3 actorPos, Vector3 vehOrigin, Basis vehBasis, Aabb vehLocalAabb, float actorRadiusM = K9ClearanceRadiusM)
        {
            var sx = MathF.Sqrt(vehBasis.X.X * vehBasis.X.X + vehBasis.X.Z * vehBasis.X.Z);
            var sz = MathF.Sqrt(vehBasis.Z.X * vehBasis.Z.X + vehBasis.Z.Z * vehBasis.Z.Z);
            if (sx < 0.05f || sz < 0.05f) return false;

            float rx = vehBasis.X.X / sx, rz = vehBasis.X.Z / sx;
            float fx = vehBasis.Z.X / sz, fz = vehBasis.Z.Z / sz;
            var mc = vehLocalAabb.GetCenter();
            var cx = vehOrigin.X + vehBasis.X.X * mc.X + vehBasis.Z.X * mc.Z;
            var cz = vehOrigin.Z + vehBasis.X.Z * mc.X + vehBasis.Z.Z * mc.Z;

            var padHalfW = vehLocalAabb.Size.X * sx * 0.5f + actorRadiusM;
            var padHalfL = vehLocalAabb.Size.Z * sz * 0.5f + actorRadiusM;
            float dx = actorPos.X - cx, dz = actorPos.Z - cz;
            float du = dx * rx + dz * rz;
            float dv = dx * fx + dz * fz;
            if (MathF.Abs(du) >= padHalfW || MathF.Abs(dv) >= padHalfL) return false;

            float penU = padHalfW - MathF.Abs(du);
            float penV = padHalfL - MathF.Abs(dv);
            if (penU <= penV)
            {
                float push = (du >= 0f ? 1f : -1f) * (penU + 0.16f);
                actorPos.X += rx * push;
                actorPos.Z += rz * push;
            }
            else
            {
                float push = (dv >= 0f ? 1f : -1f) * (penV + 0.16f);
                actorPos.X += fx * push;
                actorPos.Z += fz * push;
            }
            return true;
        }

        public static bool VerifyAnchorsWithinTolerance(in VehicleLampRigSpec spec, float maxFaceOffsetM = MaxAllowedFaceOffsetM)
        {
            var aabb = spec.LocalAabb;
            var frontFaceZ = spec.ForwardSign >= 0f ? aabb.End.Z : aabb.Position.Z;
            var rearFaceZ = spec.ForwardSign >= 0f ? aabb.Position.Z : aabb.End.Z;

            bool frontOk = MathF.Abs(spec.HeadlightLeft.Z - frontFaceZ) <= maxFaceOffsetM
                && MathF.Abs(spec.HeadlightRight.Z - frontFaceZ) <= maxFaceOffsetM
                && MathF.Abs(spec.HeadlightSpotLeft.Z - frontFaceZ) <= maxFaceOffsetM
                && MathF.Abs(spec.HeadlightSpotRight.Z - frontFaceZ) <= maxFaceOffsetM
                && spec.HeadlightLeft.Z >= aabb.Position.Z && spec.HeadlightLeft.Z <= aabb.End.Z;
            bool rearOk = MathF.Abs(spec.TaillightLeft.Z - rearFaceZ) <= maxFaceOffsetM
                && MathF.Abs(spec.TaillightRight.Z - rearFaceZ) <= maxFaceOffsetM
                && spec.TaillightLeft.Z >= aabb.Position.Z && spec.TaillightLeft.Z <= aabb.End.Z;
            bool xyOk = spec.HeadlightLeft.X >= aabb.Position.X && spec.HeadlightRight.X <= aabb.End.X
                && spec.TaillightLeft.X >= aabb.Position.X && spec.TaillightRight.X <= aabb.End.X
                && spec.HeadlightLeft.Y >= aabb.Position.Y && spec.HeadlightLeft.Y <= aabb.End.Y
                && spec.TaillightLeft.Y >= aabb.Position.Y && spec.TaillightLeft.Y <= aabb.End.Y
                && spec.HeadlightLeft.X < spec.HeadlightRight.X;
            return frontOk && rearOk && xyOk;
        }

        public static bool HeadlightAnchorSelfTest(IReadOnlyList<Aabb> loadedVehicleAabbs = null)
        {
            var presets = new[]
            {
                new Aabb(new Vector3(-0.95f, 0.05f, -2.063f), new Vector3(1.90f, 1.18f, 4.126f)), // svp_sedan1
                new Aabb(new Vector3(-1.01f, 0.05f, -1.64f),  new Vector3(2.02f, 1.56f, 3.28f)),  // svp_jeep1
                new Aabb(new Vector3(-0.92f, 0.05f, -2.12f),  new Vector3(1.84f, 1.22f, 4.24f)),  // svp_car1
                new Aabb(new Vector3(-1.04f, 0.05f, -2.44f),  new Vector3(2.08f, 2.20f, 4.88f)),  // svp_microbus1
                new Aabb(new Vector3(-0.98f, 0.05f, -1.96f),  new Vector3(1.96f, 1.04f, 3.92f)),  // svp_sportcar1
                new Aabb(new Vector3(-1.23f, 0.05f, -2.36f),  new Vector3(2.46f, 2.83f, 4.72f)),  // svp_truck1
                new Aabb(new Vector3(-1.02f, 0.05f, -3.12f),  new Vector3(2.04f, 2.20f, 6.24f)),  // svp_specialcar5
            };

            for (var i = 0; i < presets.Length; i++)
            {
                var specPos = ComputeAnchors(presets[i], forwardSign: 1f);
                var specNeg = ComputeAnchors(presets[i], forwardSign: -1f);
                if (!VerifyAnchorsWithinTolerance(in specPos) || !VerifyAnchorsWithinTolerance(in specNeg))
                    return false;
            }
            if (loadedVehicleAabbs != null)
            {
                for (var i = 0; i < loadedVehicleAabbs.Count; i++)
                {
                    var spec = ComputeAnchors(loadedVehicleAabbs[i], forwardSign: 1f);
                    if (!VerifyAnchorsWithinTolerance(in spec)) return false;
                }
            }
            return true;
        }

        public static bool VerifyK9TrunkClearance()
        {
            var sedanAabb = new Aabb(new Vector3(-0.95f, 0.05f, -2.063f), new Vector3(1.90f, 1.18f, 4.126f));
            var vehPos = new Vector3(12f, 0f, -8f);
            var vehBasis = Basis.FromEuler(new Vector3(0f, 0.4f, 0f));
            // Simulate K9 nose clipping into the rear trunk (local z = -1.95m).
            var k9Pos = vehPos + vehBasis * new Vector3(0.05f, 0f, -1.95f);
            bool pushed = TryPushOutOfVehicleObb(ref k9Pos, vehPos, vehBasis, sedanAabb, K9ClearanceRadiusM);
            bool stillClear = !TryPushOutOfVehicleObb(ref k9Pos, vehPos, vehBasis, sedanAabb, K9ClearanceRadiusM);
            return pushed && stillClear;
        }

        private static void AccumulateMeshAabbs(Node node, Transform3D parentLocal, ref bool found, ref Aabb combined)
        {
            for (var i = 0; i < node.GetChildCount(); i++)
            {
                var child = node.GetChild(i);
                if (child is not Node3D child3D || IsLampOrLabelHelper(child3D.Name)) continue;
                var localXf = parentLocal * child3D.Transform;
                if (child3D is MeshInstance3D mi && mi.Mesh != null)
                {
                    var box = TransformAabb(mi.Mesh.GetAabb(), localXf);
                    combined = found ? combined.Merge(box) : box;
                    found = true;
                }
                if (child3D.GetChildCount() > 0)
                    AccumulateMeshAabbs(child3D, localXf, ref found, ref combined);
            }
        }

        private static bool IsLampOrLabelHelper(StringName name)
        {
            var s = name.ToString();
            return s.StartsWith("Headlight", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("Taillight", StringComparison.OrdinalIgnoreCase)
                || s.StartsWith("Lens", StringComparison.OrdinalIgnoreCase)
                || s.Equals("ParkedVehicleLabel", StringComparison.OrdinalIgnoreCase);
        }
    }
}
