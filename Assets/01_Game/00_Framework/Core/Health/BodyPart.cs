// Body part identities and their max-HP table.
namespace Zombera.Health
{
    public enum BodyPart : byte
    {
        Head = 0,
        Torso = 1,
        LeftArm = 2,
        RightArm = 3,
        LeftLeg = 4,
        RightLeg = 5,
        None = 255
    }

    public static class BodyPartTable
    {
        public const int Count = 6;

        public static float BaseMax(BodyPart part)
        {
            switch (part)
            {
                case BodyPart.Head: return HealthTuning.HeadMax;
                case BodyPart.Torso: return HealthTuning.TorsoMax;
                case BodyPart.LeftArm:
                case BodyPart.RightArm: return HealthTuning.ArmMax;
                case BodyPart.LeftLeg:
                case BodyPart.RightLeg: return HealthTuning.LegMax;
                default: return 0f;
            }
        }

        public static float Max(BodyPart part, float maxHp)
        {
            return BaseMax(part) * maxHp / HealthTuning.BaseMaxHp;
        }

        public static bool IsVital(BodyPart part)
        {
            return part == BodyPart.Head || part == BodyPart.Torso;
        }

        public static bool IsLimb(BodyPart part)
        {
            return part == BodyPart.LeftArm || part == BodyPart.RightArm
                || part == BodyPart.LeftLeg || part == BodyPart.RightLeg;
        }
    }
}
