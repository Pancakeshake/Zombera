// GodotGoreModels.cs — Milestone G32/L13 data models for 5-zone gore dismemberment,
// anatomical closed-stump geometry, actor gore/wetness/infection shader state, pooled ballistic
// severed limbs with blood trail, and 6-part articulated terrain-settling ragdolls.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    /// <summary>5 severable anatomical zones matching Unity ModularRig DismemberZone bits.</summary>
    [Flags]
    public enum GoreZone : byte
    {
        None = 0,
        Head = 1 << 0,
        LeftArm = 1 << 1,
        RightArm = 1 << 2,
        LeftLeg = 1 << 3,
        RightLeg = 1 << 4,
        All = Head | LeftArm | RightArm | LeftLeg | RightLeg
    }

    public enum GoreBurstKind : byte
    {
        StandardHit = 0,
        HeavyLaceration = 1,
        LimbSever = 2,
        Decapitation = 3,
        Explosive = 4
    }

    public static class GoreZoneGeometry
    {
        public static readonly GoreZone[] AllZones =
        {
            GoreZone.Head, GoreZone.LeftArm, GoreZone.RightArm, GoreZone.LeftLeg, GoreZone.RightLeg
        };

        public static Vector3 ResolveStumpLocalOffset(GoreZone zone) => zone switch
        {
            GoreZone.Head => new Vector3(0f, 1.44f, 0f),
            GoreZone.LeftArm => new Vector3(-0.24f, 1.32f, 0f),
            GoreZone.RightArm => new Vector3(0.24f, 1.32f, 0f),
            GoreZone.LeftLeg => new Vector3(-0.11f, 0.78f, 0f),
            GoreZone.RightLeg => new Vector3(0.11f, 0.78f, 0f),
            _ => new Vector3(0f, 1.15f, 0f)
        };

        public static Vector3 ResolveStumpCutNormal(GoreZone zone) => zone switch
        {
            GoreZone.Head => Vector3.Up,
            GoreZone.LeftArm => new Vector3(-0.88f, -0.47f, 0f).Normalized(),
            GoreZone.RightArm => new Vector3(0.88f, -0.47f, 0f).Normalized(),
            GoreZone.LeftLeg => new Vector3(-0.14f, -0.99f, 0f).Normalized(),
            GoreZone.RightLeg => new Vector3(0.14f, -0.99f, 0f).Normalized(),
            _ => Vector3.Up
        };

        public static float ResolveStumpRadius(GoreZone zone) => zone switch
        {
            GoreZone.Head => 0.118f,
            GoreZone.LeftArm or GoreZone.RightArm => 0.082f,
            GoreZone.LeftLeg or GoreZone.RightLeg => 0.106f,
            _ => 0.095f
        };

        public static float ResolveBoneRadius(GoreZone zone) => zone switch
        {
            GoreZone.Head => 0.044f,
            GoreZone.LeftArm or GoreZone.RightArm => 0.028f,
            GoreZone.LeftLeg or GoreZone.RightLeg => 0.040f,
            _ => 0.032f
        };

        public static float ResolveDecalRadius(GoreZone zone) => zone switch
        {
            GoreZone.Head => 0.82f,
            GoreZone.LeftLeg or GoreZone.RightLeg => 0.64f,
            GoreZone.LeftArm or GoreZone.RightArm => 0.56f,
            _ => 0.42f
        };
    }

    public sealed class ActorGoreState
    {
        public int ActorId;
        public uint BodyHideMask;
        public GoreZone SeveredZones;
        public float BloodAmount;
        public float InfectedProgress;
        public float Wetness;
        public bool IsRagdolling;
        public int HitCount;

        public bool IsZoneSevered(GoreZone zone) => zone != GoreZone.None && (SeveredZones & zone) == zone;

        public int SeveredCount
        {
            get
            {
                var c = 0;
                var bits = (int)SeveredZones;
                for (var i = 0; i < 5; i++) if ((bits & (1 << i)) != 0) c++;
                return c;
            }
        }
    }

    public sealed class SeveredLimbPiece
    {
        public const float GravityMps2 = 16.5f;

        public bool Active;
        public bool Settled;
        public GoreZone Zone;
        public Vector3 Position;
        public Vector3 Velocity;
        public Vector3 RotationEuler;
        public Vector3 AngularVelocity;
        public Vector3 Scale = new(0.18f, 0.42f, 0.18f);
        public Color TintColor = new(0.46f, 0.48f, 0.42f);
        public float GroundOffsetY = 0.09f;
        public float AgeSec;
        public float TrailAccumSec;
        public float MaxLifeSec = 45f;
        public bool LandedDecalEmitted;

        public void Launch(GoreZone zone, Vector3 startPos, Vector3 impulse, Color tint)
        {
            Active = true; Settled = false; LandedDecalEmitted = false; Zone = zone;
            Position = startPos; Velocity = impulse; TintColor = tint;
            RotationEuler = new Vector3(0.25f, MathF.Atan2(impulse.X, impulse.Z), 0.15f);
            AngularVelocity = new Vector3(5.8f, 4.2f, -6.4f);
            Scale = ResolveLimbScale(zone);
            GroundOffsetY = Scale.X * 0.52f;
            AgeSec = 0f;
            TrailAccumSec = 0f;
        }

        public bool Step(float dt, float groundY, out bool bouncedOnGround, out bool emitTrailDroplet)
        {
            bouncedOnGround = false; emitTrailDroplet = false;
            if (!Active) return false;
            AgeSec += dt;
            if (AgeSec >= MaxLifeSec) { Active = false; return true; }
            if (Settled) return false;

            Velocity.Y -= GravityMps2 * dt;
            Position += Velocity * dt;
            RotationEuler += AngularVelocity * dt;
            TrailAccumSec += dt;
            if (TrailAccumSec >= 0.08f && Velocity.LengthSquared() > 1.2f)
            {
                TrailAccumSec = 0f;
                emitTrailDroplet = true;
            }

            var minY = groundY + GroundOffsetY;
            if (Position.Y <= minY)
            {
                Position.Y = minY;
                if (!LandedDecalEmitted) { LandedDecalEmitted = true; bouncedOnGround = true; }
                Velocity = new Vector3(Velocity.X * 0.42f, MathF.Abs(Velocity.Y) * 0.24f, Velocity.Z * 0.42f);
                AngularVelocity *= 0.45f;
                if (Velocity.Y < 0.45f && Velocity.X * Velocity.X + Velocity.Z * Velocity.Z < 0.14f)
                {
                    Velocity = Vector3.Zero; AngularVelocity = Vector3.Zero;
                    RotationEuler = new Vector3(Mathf.Pi * 0.5f, RotationEuler.Y, RotationEuler.Z);
                    Settled = true;
                }
            }
            return true;
        }

        private static Vector3 ResolveLimbScale(GoreZone z) => z switch
        {
            GoreZone.Head => new Vector3(0.22f, 0.24f, 0.22f),
            GoreZone.LeftArm or GoreZone.RightArm => new Vector3(0.13f, 0.52f, 0.13f),
            GoreZone.LeftLeg or GoreZone.RightLeg => new Vector3(0.16f, 0.68f, 0.16f),
            _ => new Vector3(0.16f, 0.36f, 0.16f)
        };
    }

    public readonly record struct GoreHitResult(
        int ActorId, GoreZone SeveredNow, GoreZone TotalSeveredMask,
        float BloodAmount, bool TriggeredRagdoll, int SprayDroplets, bool DecalPlaced);

    public sealed record GoreSelfTestResult(
        bool Ok, int Zones, bool SeverMaskOk, int LimbsSpawned, bool LimbSettledOk,
        int DecalsActive, bool RagdollFreezeOk, bool ShaderOk, bool PoolsExpandOk = true,
        bool StumpsClosedOk = true, bool SacredHeadOk = true)
    {
        public string FormatSmokeLine() =>
            $"[GoreRagdoll] SelfTest={(Ok ? "PASS" : "FAIL")} Zones={Zones} SeverMaskOk={SeverMaskOk} " +
            $"LimbsSpawned={LimbsSpawned} RagdollFreezeOk={RagdollFreezeOk} ShaderOk={ShaderOk} " +
            $"PoolsExpandOk={PoolsExpandOk} StumpsClosedOk={StumpsClosedOk} SacredHeadOk={SacredHeadOk}";
    }
}
