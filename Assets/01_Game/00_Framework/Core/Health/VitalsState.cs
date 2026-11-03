// Mutable per-unit vitals: six parts, blood, knockout and death flags.
namespace Zombera.Health
{
    public sealed class VitalsState
    {
        public float MaxHp;
        public float Con01;
        public readonly float[] Wound = new float[BodyPartTable.Count];
        public readonly float[] Stun = new float[BodyPartTable.Count];
        public float BloodLost;
        public float BleedRate;
        public int CrippledMask;
        public int SplintedMask;
        public bool IsOut;
        public bool WakeHeldExternally;
        public KnockoutCause OutCause;
        public float OutElapsed;
        public float OutMinSeconds;
        public float GroggyLeft;
        public float SecondsSinceWake;
        public bool IsDead;
        public DeathCause DeathCause;

        public VitalsState(float maxHp, float con01)
        {
            MaxHp = maxHp;
            Con01 = con01;
            SecondsSinceWake = HealthTuning.InitialSecondsSinceWake;
        }

        public float Blood
        {
            get { return HealthTuning.BloodMax - BloodLost; }
        }

        public float PartMax(BodyPart p)
        {
            return BodyPartTable.Max(p, MaxHp);
        }

        public float PartHp(BodyPart p)
        {
            int i = (int)p;
            if (i < 0 || i >= BodyPartTable.Count) return 0f;
            return PartMax(p) - Wound[i] - Stun[i];
        }

        public float Part01(BodyPart p)
        {
            float max = PartMax(p);
            if (max <= 0f) return 0f;
            return HealthMath.Clamp01(PartHp(p) / max);
        }
    }

    public enum KnockoutCause : byte
    {
        Takedown = 0,
        Trauma = 1,
        BloodLoss = 2
    }

    public enum DeathCause : byte
    {
        None = 0,
        Critical = 1,
        DamageWhileOut = 2,
        BleedOut = 3
    }
}
