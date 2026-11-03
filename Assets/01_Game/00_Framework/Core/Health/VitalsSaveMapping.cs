// Save-model mapping: model 2 vitals plus the legacy single-health restore.
using System;

namespace Zombera.Health
{
    public sealed class VitalsSaveData
    {
        public int healthModel;
        public float[] partWound;
        public float[] partStun;
        public int splinted;
        public float bloodLost;
        public float bleedRate;
        public float koSecondsLeft;
        public byte koCause;
        public bool dead;
    }

    public static class VitalsSaveMapping
    {
        public const int CurrentModel = 2;

        public static VitalsSaveData Capture(VitalsState s)
        {
            var data = new VitalsSaveData();
            data.healthModel = CurrentModel;
            data.partWound = CopyParts(s.Wound);
            data.partStun = CopyParts(s.Stun);
            data.splinted = s.SplintedMask;
            data.bloodLost = s.BloodLost;
            data.bleedRate = s.BleedRate;
            data.koCause = (byte)s.OutCause;
            data.dead = s.IsDead;
            if (s.IsOut)
            {
                float left = s.OutMinSeconds - s.OutElapsed;
                data.koSecondsLeft = left > HealthTuning.MinKoSecondsLeft
                    ? left : HealthTuning.MinKoSecondsLeft;
            }
            return data;
        }

        public static VitalsState Restore(VitalsSaveData d, float maxHp, float con01,
            float legacyHealth)
        {
            var s = new VitalsState(maxHp, con01);
            if (d == null || d.healthModel == 0)
            {
                RestoreLegacy(s, maxHp, legacyHealth);
                return s;
            }

            CopyIntoParts(s.Wound, d.partWound);
            CopyIntoParts(s.Stun, d.partStun);
            s.SplintedMask = d.splinted;
            s.BloodLost = d.bloodLost;
            s.BleedRate = d.bleedRate;
            DeriveCrippled(s);

            if (d.koSecondsLeft > 0f)
            {
                s.IsOut = true;
                s.OutCause = (KnockoutCause)d.koCause;
                s.OutElapsed = 0f;
                s.OutMinSeconds = d.koSecondsLeft;
            }
            if (d.dead) s.IsDead = true;
            return s;
        }

        private static void RestoreLegacy(VitalsState s, float maxHp, float legacyHealth)
        {
            float fraction = maxHp > 0f ? HealthMath.Clamp01(legacyHealth / maxHp) : 0f;
            s.Wound[(int)BodyPart.Torso] = (1f - fraction) * s.PartMax(BodyPart.Torso);
            if (legacyHealth <= 0f)
            {
                s.IsDead = true;
                s.DeathCause = DeathCause.None;
            }
        }

        private static void DeriveCrippled(VitalsState s)
        {
            s.CrippledMask = 0;
            for (int i = (int)BodyPart.LeftArm; i <= (int)BodyPart.RightLeg; i++)
            {
                BodyPart part = (BodyPart)i;
                if (s.PartHp(part) <= 0f) s.CrippledMask |= 1 << i;
            }
        }

        private static float[] CopyParts(float[] source)
        {
            var copy = new float[BodyPartTable.Count];
            Array.Copy(source, copy, BodyPartTable.Count);
            return copy;
        }

        private static void CopyIntoParts(float[] target, float[] source)
        {
            if (source == null) return;
            int count = source.Length < BodyPartTable.Count ? source.Length : BodyPartTable.Count;
            for (int i = 0; i < count; i++) target[i] = source[i];
        }
    }
}
