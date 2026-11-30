// SwingTraceLibrary.Fallback.cs — Deterministic parametric 3D swing trace generators for offline fallback coverage.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public sealed partial class SwingTraceSet
    {
        /// <summary>Builds a complete deterministic set of parametric 3D traces for offline tests and fallbacks.</summary>
        public static SwingTraceSet CreateDefaultFallback()
        {
            var set = new SwingTraceSet();
            AddKatanaAndUalClips(set);
            AddKevinMeleeClips(set);
            AddRangedAndUtilityClips(set);
            AddZombieClips(set);
            return set;
        }

        private static void AddKatanaAndUalClips(SwingTraceSet set)
        {
            set.AddOrReplace(BuildArcClip("UAL_Sword_Light_A", "ual_combat", CombatWeaponKind.Katana, SwingDirection.Right, 0.72f, 0.24f, 0.64f, 1.05f, 0.20f));
            set.AddOrReplace(BuildArcClip("UAL_Sword_Light_B", "ual_combat", CombatWeaponKind.Katana, SwingDirection.Left, 0.72f, 0.24f, 0.64f, 1.05f, 0.22f));
            set.AddOrReplace(BuildArcClip("UAL_Sword_Regular_A", "ual_combat", CombatWeaponKind.Katana, SwingDirection.Sweep, 0.82f, 0.26f, 0.68f, 1.05f, 0.26f));
            set.AddOrReplace(BuildArcClip("UAL_Sword_Regular_B", "ual_combat", CombatWeaponKind.Katana, SwingDirection.Thrust, 0.78f, 0.24f, 0.62f, 1.05f, 0.34f));
            set.AddOrReplace(BuildArcClip("UAL_Sword_Heavy_A", "ual_combat", CombatWeaponKind.Katana, SwingDirection.Overhead, 0.96f, 0.32f, 0.68f, 1.05f, 0.30f));
            set.AddOrReplace(BuildArcClip("UAL_Sword_Heavy_B", "ual_combat", CombatWeaponKind.Katana, SwingDirection.Sweep, 0.98f, 0.30f, 0.70f, 1.05f, 0.32f));
            set.AddOrReplace(BuildArcClip("UAL_Kick", "ual_combat", CombatWeaponKind.Unarmed, SwingDirection.Thrust, 0.62f, 0.22f, 0.58f, 0.55f, 0.28f, "shove"));

            AddMetaClip(set, "UAL_Sword_Light_A_Rec", "ual_combat", "recovery", CombatWeaponKind.Katana, 0.32f, false);
            AddMetaClip(set, "UAL_Sword_Light_B_Rec", "ual_combat", "recovery", CombatWeaponKind.Katana, 0.32f, false);
            AddMetaClip(set, "UAL_Sword_Regular_A_Rec", "ual_combat", "recovery", CombatWeaponKind.Katana, 0.36f, false);
            AddMetaClip(set, "UAL_Sword_Heavy_A_Rec", "ual_combat", "recovery", CombatWeaponKind.Katana, 0.44f, false);
            AddMetaClip(set, "UAL_Sword_Block", "ual_combat", "guard", CombatWeaponKind.Katana, 0.60f, true);
            AddMetaClip(set, "UAL_Dodge_L", "ual_combat", "dodge", CombatWeaponKind.Katana, 0.46f, false);
            AddMetaClip(set, "UAL_Dodge_R", "ual_combat", "dodge", CombatWeaponKind.Katana, 0.46f, false);
            AddMetaClip(set, "UAL_Hit_Head", "ual_combat", "hit", CombatWeaponKind.Katana, 0.45f, false);
            AddMetaClip(set, "UAL_Hit_Chest", "ual_combat", "hit", CombatWeaponKind.Katana, 0.45f, false);
            AddMetaClip(set, "UAL_Hit_Shoulder_L", "ual_combat", "hit", CombatWeaponKind.Katana, 0.45f, false);
            AddMetaClip(set, "UAL_Hit_Shoulder_R", "ual_combat", "hit", CombatWeaponKind.Katana, 0.45f, false);
            AddMetaClip(set, "UAL_Hit_Knockback", "ual_combat", "stagger", CombatWeaponKind.Katana, 0.75f, false);
            AddMetaClip(set, "UAL_KipUp", "ual_combat", "getup", CombatWeaponKind.Katana, 0.85f, false);
        }

        private static void AddKevinMeleeClips(SwingTraceSet set)
        {
            set.AddOrReplace(BuildArcClip("KI_1H_Slash_R1", "ki_melee", CombatWeaponKind.Sword1H, SwingDirection.Right, 0.76f, 0.26f, 0.64f, 0.95f, 0.18f));
            set.AddOrReplace(BuildArcClip("KI_1H_Slash_R2", "ki_melee", CombatWeaponKind.Sword1H, SwingDirection.Left, 0.76f, 0.26f, 0.64f, 0.95f, 0.18f));
            set.AddOrReplace(BuildArcClip("KI_1H_Slash_R3", "ki_melee", CombatWeaponKind.Sword1H, SwingDirection.Overhead, 0.82f, 0.28f, 0.66f, 0.95f, 0.22f));
            set.AddOrReplace(BuildArcClip("KI_1H_Slash_R4", "ki_melee", CombatWeaponKind.Sword1H, SwingDirection.Thrust, 0.78f, 0.25f, 0.60f, 0.95f, 0.28f));
            set.AddOrReplace(BuildArcClip("KI_1H_Slash_L1", "ki_melee", CombatWeaponKind.Sword1H, SwingDirection.Left, 0.76f, 0.26f, 0.64f, 0.95f, 0.18f));
            set.AddOrReplace(BuildArcClip("KI_Shield_Bash_1", "ki_melee", CombatWeaponKind.SwordAndShield, SwingDirection.Thrust, 0.72f, 0.24f, 0.60f, 0.65f, 0.24f));

            set.AddOrReplace(BuildArcClip("KI_2H_Swing_1", "ki_melee", CombatWeaponKind.FireAxe2H, SwingDirection.Right, 1.02f, 0.34f, 0.68f, 1.08f, 0.24f));
            set.AddOrReplace(BuildArcClip("KI_2H_Swing_2", "ki_melee", CombatWeaponKind.Sledgehammer2H, SwingDirection.Overhead, 1.12f, 0.38f, 0.70f, 1.05f, 0.26f));
            set.AddOrReplace(BuildArcClip("KI_2H_Swing_3", "ki_melee", CombatWeaponKind.FireAxe2H, SwingDirection.Sweep, 1.04f, 0.34f, 0.70f, 1.08f, 0.24f));
            set.AddOrReplace(BuildArcClip("KI_2H_Swing_4", "ki_melee", CombatWeaponKind.Sledgehammer2H, SwingDirection.Left, 1.10f, 0.36f, 0.70f, 1.05f, 0.24f));

            set.AddOrReplace(BuildArcClip("KI_Pole_Attack_1", "ki_melee", CombatWeaponKind.Polearm, SwingDirection.Thrust, 0.86f, 0.26f, 0.62f, 1.60f, 0.30f));
            set.AddOrReplace(BuildArcClip("KI_Pole_Attack_2", "ki_melee", CombatWeaponKind.Polearm, SwingDirection.Right, 0.92f, 0.28f, 0.66f, 1.60f, 0.22f));
            set.AddOrReplace(BuildArcClip("KI_Pole_Attack_3", "ki_melee", CombatWeaponKind.Polearm, SwingDirection.Overhead, 0.96f, 0.30f, 0.68f, 1.60f, 0.24f));

            set.AddOrReplace(BuildArcClip("KI_Punch_R1", "ki_melee", CombatWeaponKind.Unarmed, SwingDirection.Right, 0.60f, 0.22f, 0.58f, 0.35f, 0.16f));
            set.AddOrReplace(BuildArcClip("KI_Punch_L1", "ki_melee", CombatWeaponKind.Unarmed, SwingDirection.Left, 0.60f, 0.22f, 0.58f, 0.35f, 0.16f));
            set.AddOrReplace(BuildArcClip("KI_Kick_R1", "ki_melee", CombatWeaponKind.Unarmed, SwingDirection.Low, 0.68f, 0.24f, 0.60f, 0.48f, 0.22f));

            AddMetaClip(set, "KI_Combat_Idle", "ki_melee", "idle", CombatWeaponKind.Unarmed, 1.0f, true);
            AddMetaClip(set, "KI_1H_Idle", "ki_melee", "idle", CombatWeaponKind.Sword1H, 1.0f, true);
            AddMetaClip(set, "KI_2H_Idle", "ki_melee", "idle", CombatWeaponKind.Sledgehammer2H, 1.0f, true);
            AddMetaClip(set, "KI_Pole_Idle", "ki_melee", "idle", CombatWeaponKind.Polearm, 1.0f, true);
            AddMetaClip(set, "KI_1H_Parry_Loop", "ki_melee", "guard", CombatWeaponKind.Sword1H, 0.8f, true);
            AddMetaClip(set, "KI_1H_Parry_Hit", "ki_melee", "parry", CombatWeaponKind.Sword1H, 0.4f, false);
            AddMetaClip(set, "KI_2H_Parry_Loop", "ki_melee", "guard", CombatWeaponKind.Sledgehammer2H, 0.8f, true);
            AddMetaClip(set, "KI_2H_Parry_Hit", "ki_melee", "parry", CombatWeaponKind.Sledgehammer2H, 0.45f, false);
            AddMetaClip(set, "KI_Pole_Parry_Loop", "ki_melee", "guard", CombatWeaponKind.Polearm, 0.8f, true);
            AddMetaClip(set, "KI_Pole_Parry_Hit", "ki_melee", "parry", CombatWeaponKind.Polearm, 0.45f, false);
            AddMetaClip(set, "KI_Shield_Block_Loop", "ki_melee", "guard", CombatWeaponKind.SwordAndShield, 0.8f, true);
            AddMetaClip(set, "KI_Shield_Block_Hit", "ki_melee", "parry", CombatWeaponKind.SwordAndShield, 0.4f, false);
            AddMetaClip(set, "KI_Dodge", "ki_melee", "dodge", CombatWeaponKind.Unarmed, 0.46f, false);
            AddMetaClip(set, "KI_Stun", "ki_melee", "stagger", CombatWeaponKind.Unarmed, 0.70f, false);
            AddMetaClip(set, "KI_Damage_1", "ki_melee", "hit", CombatWeaponKind.Unarmed, 0.42f, false);
            AddMetaClip(set, "KI_Damage_2", "ki_melee", "hit", CombatWeaponKind.Unarmed, 0.42f, false);
            AddMetaClip(set, "KI_Knockdown_Fall", "ki_melee", "knockdown", CombatWeaponKind.Unarmed, 0.75f, false);
            AddMetaClip(set, "KI_Knockdown_Ground", "ki_melee", "down", CombatWeaponKind.Unarmed, 1.0f, true);
            AddMetaClip(set, "KI_Knockdown_StandUp", "ki_melee", "getup", CombatWeaponKind.Unarmed, 0.90f, false);
            AddMetaClip(set, "KI_Death_1", "ki_melee", "death", CombatWeaponKind.Unarmed, 1.10f, false);
            AddMetaClip(set, "KI_Death_2", "ki_melee", "death", CombatWeaponKind.Unarmed, 1.10f, false);
        }

        private static void AddRangedAndUtilityClips(SwingTraceSet set)
        {
            AddMetaClip(set, "KI_Bow_Idle", "ki_ranged", "idle", CombatWeaponKind.Bow, 1.0f, true);
            AddMetaClip(set, "KI_Bow_Load", "ki_ranged", "aim", CombatWeaponKind.Bow, 0.55f, false);
            AddMetaClip(set, "KI_Bow_Hold", "ki_ranged", "aim", CombatWeaponKind.Bow, 0.80f, true);
            AddMetaClip(set, "KI_Bow_Release", "ki_ranged", "fire", CombatWeaponKind.Bow, 0.35f, false);
            AddMetaClip(set, "KI_Gun_Aim", "ki_ranged", "aim", CombatWeaponKind.Pistol, 0.80f, true);
            AddMetaClip(set, "KI_Gun_Shoot", "ki_ranged", "fire", CombatWeaponKind.Pistol, 0.28f, false);
            AddMetaClip(set, "KI_Gun_Reload", "ki_ranged", "reload", CombatWeaponKind.Pistol, 1.40f, false);
            AddMetaClip(set, "KI_Rifle_Aim", "ki_ranged", "aim", CombatWeaponKind.Rifle, 0.80f, true);
            AddMetaClip(set, "KI_Rifle_Shoot", "ki_ranged", "fire", CombatWeaponKind.Rifle, 0.30f, false);
            AddMetaClip(set, "KI_Rifle_Reload", "ki_ranged", "reload", CombatWeaponKind.Rifle, 1.70f, false);
            AddMetaClip(set, "KI_AR_Aim", "ki_ranged", "aim", CombatWeaponKind.AssaultRifle, 0.80f, true);
            AddMetaClip(set, "KI_AR_Shoot", "ki_ranged", "fire", CombatWeaponKind.AssaultRifle, 0.22f, false);
            AddMetaClip(set, "KI_AR_Reload", "ki_ranged", "reload", CombatWeaponKind.AssaultRifle, 1.60f, false);
            AddMetaClip(set, "KI_Grenade_Throw", "ki_ranged", "throw", CombatWeaponKind.Grenade, 0.82f, false);
        }

        private static void AddZombieClips(SwingTraceSet set)
        {
            set.AddOrReplace(BuildArcClip("ZF_Attack_Combo_1", "zombie_combat", CombatWeaponKind.ZombieClaw, SwingDirection.Right, 0.96f, 0.34f, 0.66f, 0.42f, 0.22f));
            set.AddOrReplace(BuildArcClip("ZF_Attack_Fwd_1", "zombie_combat", CombatWeaponKind.ZombieClaw, SwingDirection.Left, 0.92f, 0.34f, 0.64f, 0.42f, 0.24f));
            set.AddOrReplace(BuildArcClip("ZF_Attack_InPlace_1", "zombie_combat", CombatWeaponKind.ZombieClaw, SwingDirection.Overhead, 0.94f, 0.35f, 0.65f, 0.40f, 0.14f));
            set.AddOrReplace(BuildArcClip("ZF_Attack_Lunge_1", "zombie_combat", CombatWeaponKind.ZombieLunge, SwingDirection.Thrust, 1.02f, 0.34f, 0.66f, 0.46f, 0.45f));
            set.AddOrReplace(BuildArcClip("ZF_Attack_Lunge_2", "zombie_combat", CombatWeaponKind.ZombieLunge, SwingDirection.Right, 1.00f, 0.34f, 0.66f, 0.46f, 0.42f));
            set.AddOrReplace(BuildArcClip("ZF_Grab_Start", "zombie_combat", CombatWeaponKind.ZombieLunge, SwingDirection.Thrust, 0.80f, 0.26f, 0.62f, 0.42f, 0.32f, "grab_start"));

            AddMetaClip(set, "ZF_Idle", "zombie_combat", "idle", CombatWeaponKind.ZombieClaw, 1.2f, true);
            AddMetaClip(set, "ZF_Grab_Loop", "zombie_combat", "grab_loop", CombatWeaponKind.ZombieLunge, 1.0f, true);
            AddMetaClip(set, "ZF_Grab_Bite", "zombie_combat", "grab_bite", CombatWeaponKind.ZombieLunge, 0.9f, true);
            AddMetaClip(set, "ZF_Grab_PushOff", "zombie_combat", "grab_pushoff", CombatWeaponKind.ZombieLunge, 0.7f, false);
            AddMetaClip(set, "ZF_Victim_Grab_Start", "zombie_combat", "grab_victim_start", CombatWeaponKind.Unarmed, 0.7f, false);
            AddMetaClip(set, "ZF_Victim_Grab_Loop", "zombie_combat", "grab_victim_loop", CombatWeaponKind.Unarmed, 1.0f, true);
            AddMetaClip(set, "ZF_Victim_Grab_Bite", "zombie_combat", "grab_victim_bite", CombatWeaponKind.Unarmed, 0.9f, true);
            AddMetaClip(set, "ZF_Victim_Grab_PushOff", "zombie_combat", "grab_victim_pushoff", CombatWeaponKind.Unarmed, 0.7f, false);
            AddMetaClip(set, "ZF_Hit_Head", "zombie_combat", "hit", CombatWeaponKind.ZombieClaw, 0.46f, false);
            AddMetaClip(set, "ZF_Hit_LArm", "zombie_combat", "hit", CombatWeaponKind.ZombieClaw, 0.46f, false);
            AddMetaClip(set, "ZF_Hit_RArm", "zombie_combat", "hit", CombatWeaponKind.ZombieClaw, 0.46f, false);
            AddMetaClip(set, "ZF_Hit_LLeg", "zombie_combat", "hit", CombatWeaponKind.ZombieClaw, 0.46f, false);
            AddMetaClip(set, "ZF_Hit_RLeg", "zombie_combat", "hit", CombatWeaponKind.ZombieClaw, 0.46f, false);
            AddMetaClip(set, "ZF_Death_1", "zombie_combat", "death", CombatWeaponKind.ZombieClaw, 1.15f, false);
            AddMetaClip(set, "ZF_Death_2", "zombie_combat", "death", CombatWeaponKind.ZombieClaw, 1.15f, false);
        }

        private static void AddMetaClip(
            SwingTraceSet set,
            string id,
            string pack,
            string category,
            CombatWeaponKind weaponKind,
            float duration,
            bool loop)
        {
            set.AddOrReplace(new SwingTraceClip
            {
                ClipName = id,
                Pack = pack,
                Category = category,
                WeaponKind = weaponKind,
                Direction = SwingDirection.None,
                Loop = loop,
                Duration = duration,
                ReleaseStart = 0.30f,
                ReleaseEnd = 0.65f,
                PeakHandSpeed = 1.0f,
                ReachM = 0.55f,
                RootLungeZ = 0f,
                UprightOk = true,
                Samples = new[]
                {
                    new SwingTraceSample(0f, -0.20f, 1.10f, 0.30f, -0.20f, 1.10f, 0.55f, 0f, 0f),
                    new SwingTraceSample(1f, -0.20f, 1.10f, 0.30f, -0.20f, 1.10f, 0.55f, 0f, 0f)
                }
            });
        }

        private static SwingTraceClip BuildArcClip(
            string id,
            string pack,
            CombatWeaponKind kind,
            SwingDirection dir,
            float duration,
            float relStart,
            float relEnd,
            float bladeLen,
            float rootLungeZ,
            string category = "attack")
        {
            const int sampleCount = 31;
            var samples = new SwingTraceSample[sampleCount];
            var maxReach = 0f;
            var peakSpeed = 0f;

            for (var i = 0; i < sampleCount; i++)
            {
                var t = i / (float)(sampleCount - 1);
                EvaluateParametricPose(dir, t, relStart, relEnd, bladeLen, rootLungeZ, out var baseP, out var tipP, out var rz);
                samples[i] = new SwingTraceSample(t, baseP.x, baseP.y, baseP.z, tipP.x, tipP.y, tipP.z, 0f, rz);

                var r = SimMath.Sqrt(tipP.x * tipP.x + tipP.z * tipP.z);
                if (r > maxReach) maxReach = r;

                if (i > 0)
                {
                    var prev = samples[i - 1];
                    var dt = duration / (sampleCount - 1);
                    var dx = tipP.x - prev.Tx;
                    var dy = tipP.y - prev.Ty;
                    var dz = tipP.z - prev.Tz;
                    var spd = SimMath.Sqrt(dx * dx + dy * dy + dz * dz) / dt;
                    if (spd > peakSpeed) peakSpeed = spd;
                }
            }

            return new SwingTraceClip
            {
                ClipName = id,
                Pack = pack,
                Category = category,
                WeaponKind = kind,
                Direction = dir,
                Loop = false,
                Duration = duration,
                ReleaseStart = relStart,
                ReleaseEnd = relEnd,
                PeakHandSpeed = peakSpeed,
                ReachM = maxReach,
                RootLungeZ = rootLungeZ,
                UprightOk = true,
                Samples = samples
            };
        }

        private static void EvaluateParametricPose(
            SwingDirection dir,
            float t,
            float relStart,
            float relEnd,
            float bladeLen,
            float rootLungeZ,
            out SimVec3 baseP,
            out SimVec3 tipP,
            out float rootZ)
        {
            var swingU = ComputeSwingProgress(t, relStart, relEnd);
            rootZ = rootLungeZ * SimMath.Sin(SimMath.Clamp01(t / SimMath.Max(0.2f, relEnd)) * SimMath.HalfPi);

            if (dir == SwingDirection.Overhead)
            {
                var pitch = SimMath.Lerp(-1.15f, 0.65f, swingU);
                var handZ = 0.25f + 0.42f * SimMath.Sin(swingU * SimMath.Pi);
                var handY = SimMath.Lerp(1.62f, 0.92f, swingU);
                baseP = new SimVec3(-0.08f, handY, handZ);
                var dirV = new SimVec3(0f, -SimMath.Sin(pitch), SimMath.Cos(pitch)).Normalized;
                tipP = baseP + dirV * bladeLen;
                return;
            }

            if (dir == SwingDirection.Thrust)
            {
                var ext = SimMath.Sin(swingU * SimMath.Pi);
                baseP = new SimVec3(-0.10f * (1f - ext), 1.18f, 0.20f + 0.56f * ext);
                tipP = baseP + new SimVec3(0f, 0.04f, bladeLen);
                return;
            }

            var sign = (dir == SwingDirection.Left) ? 1f : -1f;
            var arcHalf = (dir == SwingDirection.Sweep) ? 1.38f : 1.12f;
            var angle = sign * SimMath.Lerp(-arcHalf, arcHalf, swingU);
            var handYHoriz = (dir == SwingDirection.Low) ? 0.68f : 1.16f;
            var handRadius = 0.58f;
            baseP = new SimVec3(
                SimMath.Sin(angle) * handRadius,
                handYHoriz + 0.08f * SimMath.Cos(angle),
                0.10f + SimMath.Cos(angle) * handRadius);
            var dirH = new SimVec3(SimMath.Sin(angle), 0f, SimMath.Cos(angle)).Normalized;
            tipP = baseP + dirH * bladeLen;
        }

        private static float ComputeSwingProgress(float t, float relStart, float relEnd)
        {
            if (t <= relStart)
            {
                return 0.08f * SimMath.Clamp01(t / SimMath.Max(0.05f, relStart));
            }

            if (t <= relEnd)
            {
                var u = (t - relStart) / SimMath.Max(0.05f, relEnd - relStart);
                return 0.08f + 0.84f * u;
            }

            var r = (t - relEnd) / SimMath.Max(0.05f, 1f - relEnd);
            return 0.92f + 0.08f * SimMath.Clamp01(r);
        }
    }
}
