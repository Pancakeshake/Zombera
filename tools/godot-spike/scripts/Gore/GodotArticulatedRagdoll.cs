// GodotArticulatedRagdoll.cs — Milestone G32/A11: 6-part articulated corpse collapse
// (Pelvis, Torso, Head, LeftArm, RightArm, Legs) honoring 5-zone SeveredMask, with
// 2-iteration joint length constraints, smooth prone settling, and 2.2s automatic static freeze.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class ArticulatedRagdoll
    {
        public const int PartCount = 6; // 0=Pelvis, 1=Torso, 2=Head, 3=LeftArm, 4=RightArm, 5=Legs
        public const float FreezeAfterSec = 2.2f;

        public bool Active;
        public bool Frozen;
        public bool SettledPoolSpawned;
        public int ActorId;
        public GoreZone SeveredMask;
        public float AgeSec;
        public Color SkinColor = new(0.45f, 0.48f, 0.41f);
        public Color OutfitColor = new(0.26f, 0.29f, 0.25f);
        public Color PantsColor = new(0.18f, 0.19f, 0.22f);

        public readonly Vector3[] PartPos = new Vector3[PartCount];
        public readonly Vector3[] PartVel = new Vector3[PartCount];
        public readonly Vector3[] PartRot = new Vector3[PartCount];
        public readonly Vector3[] PartAngVel = new Vector3[PartCount];
        public readonly bool[] PartVisible = new bool[PartCount];

        private static readonly Vector3[] RestOffsets =
        {
            new(0f, 0.92f, 0f), new(0f, 1.28f, 0f), new(0f, 1.64f, 0f),
            new(-0.28f, 1.24f, 0f), new(0.28f, 1.24f, 0f), new(0f, 0.46f, 0f)
        };

        private static readonly int[] ParentPart = { -1, 0, 1, 1, 1, 0 };
        private static readonly float[] LinkLengths = { 0f, 0.36f, 0.36f, 0.30f, 0.30f, 0.46f };

        public static readonly Vector3[] PartSizes =
        {
            new(0.32f, 0.22f, 0.22f), new(0.36f, 0.44f, 0.22f), new(0.22f, 0.24f, 0.22f),
            new(0.13f, 0.52f, 0.13f), new(0.13f, 0.52f, 0.13f), new(0.30f, 0.68f, 0.18f)
        };

        public void Spawn(
            int actorId, Vector3 rootWorldPos, Vector3 hitDir, GoreZone severedMask,
            Color skin, Color outfit, Color? pants = null)
        {
            Active = true; Frozen = false; SettledPoolSpawned = false;
            ActorId = actorId; SeveredMask = severedMask; AgeSec = 0f;
            SkinColor = skin; OutfitColor = outfit;
            if (pants.HasValue) PantsColor = pants.Value;

            var dir = hitDir.LengthSquared() > 1e-4f ? hitDir.Normalized() : Vector3.Forward;
            var yaw = MathF.Atan2(dir.X, dir.Z);
            var rotY = Basis.FromEuler(new Vector3(0f, yaw, 0f));

            for (var i = 0; i < PartCount; i++)
            {
                PartPos[i] = rootWorldPos + rotY * RestOffsets[i];
                var scalePush = i == 2 ? 3.2f : (i == 1 ? 2.6f : (i == 5 ? 0.9f : 1.9f));
                PartVel[i] = dir * scalePush + new Vector3((i - 2.5f) * 0.22f, 0.85f + (i == 1 ? 0.5f : 0f), 0f);
                PartRot[i] = new Vector3(0f, yaw, 0f);
                PartAngVel[i] = new Vector3(2.4f + i * 0.4f, (i & 1) == 0 ? 1.1f : -1.1f, (i - 2) * 0.6f);
                PartVisible[i] = IsPartAttached(i, severedMask);
            }
        }

        public bool Step(float dt, Func<float, float, float> sampleGroundY)
        {
            if (!Active || Frozen) return false;
            AgeSec += dt;
            var settleLerp = Math.Clamp((AgeSec - 1.2f) / (FreezeAfterSec - 1.2f), 0f, 1f);

            for (var i = 0; i < PartCount; i++)
            {
                if (!PartVisible[i]) continue;
                PartVel[i].Y -= SeveredLimbPiece.GravityMps2 * dt;
                PartPos[i] += PartVel[i] * dt;
                PartRot[i] += PartAngVel[i] * dt;
                if (settleLerp > 0f)
                {
                    var targetPitch = Mathf.Pi * 0.5f;
                    var splayZ = i == 3 ? 0.28f : (i == 4 ? -0.28f : 0f);
                    PartRot[i].X = Mathf.Lerp(PartRot[i].X, targetPitch, settleLerp * Math.Min(1f, dt * 6f));
                    PartRot[i].Z = Mathf.Lerp(PartRot[i].Z, splayZ, settleLerp * Math.Min(1f, dt * 6f));
                }
            }
            for (var iter = 0; iter < 2; iter++) SolveLinkConstraints(sampleGroundY);

            if (AgeSec >= FreezeAfterSec)
            {
                for (var i = 0; i < PartCount; i++)
                {
                    PartVel[i] = Vector3.Zero; PartAngVel[i] = Vector3.Zero;
                    var splayZ = i == 3 ? 0.28f : (i == 4 ? -0.28f : 0f);
                    PartRot[i] = new Vector3(Mathf.Pi * 0.5f, PartRot[i].Y, splayZ);
                }
                Frozen = true;
            }
            return true;
        }

        private void SolveLinkConstraints(Func<float, float, float> sampleGroundY)
        {
            for (var i = 0; i < PartCount; i++)
            {
                if (!PartVisible[i]) continue;
                var parent = ParentPart[i];
                if (parent >= 0 && PartVisible[parent])
                {
                    var delta = PartPos[i] - PartPos[parent];
                    var d = delta.Length();
                    if (d > 1e-4f)
                    {
                        var corr = delta * ((d - LinkLengths[i]) / d) * 0.5f;
                        PartPos[i] -= corr; PartPos[parent] += corr;
                    }
                }
                var floorY = sampleGroundY(PartPos[i].X, PartPos[i].Z) + PartSizes[i].Z * 0.52f;
                if (PartPos[i].Y < floorY)
                {
                    PartPos[i].Y = floorY;
                    PartVel[i] = new Vector3(PartVel[i].X * 0.52f, MathF.Max(0f, -PartVel[i].Y * 0.14f), PartVel[i].Z * 0.52f);
                    PartAngVel[i] *= 0.58f;
                }
            }
        }

        private static bool IsPartAttached(int idx, GoreZone mask) => idx switch
        {
            2 => (mask & GoreZone.Head) == 0,
            3 => (mask & GoreZone.LeftArm) == 0,
            4 => (mask & GoreZone.RightArm) == 0,
            5 => (mask & (GoreZone.LeftLeg | GoreZone.RightLeg)) != (GoreZone.LeftLeg | GoreZone.RightLeg),
            _ => true
        };
    }
}
