// Pure hit-location dice: swing tables and capsule hit points.
namespace Zombera.Health
{
    public static class HitLocationRules
    {
        public static BodyPart FromSwing(HitStyle style, float attackerSkill01, ref uint rng)
        {
            float head;
            float torso;
            float arm;
            float leg;
            bool skillAims;
            GetSwingWeights(style, out head, out torso, out arm, out leg, out skillAims);

            if (skillAims)
            {
                float factor = 1f + HealthTuning.SkillAimPerPoint * HealthMath.Clamp01(attackerSkill01);
                head *= factor;
                torso *= factor;
            }

            float total = head + torso + arm + leg;
            float roll = HealthRandom.Next01(ref rng) * total;

            if (roll < head) return BodyPart.Head;
            roll -= head;
            if (roll < torso) return BodyPart.Torso;
            roll -= torso;
            if (roll < arm) return RollSide(ref rng, BodyPart.LeftArm, BodyPart.RightArm);
            return RollSide(ref rng, BodyPart.LeftLeg, BodyPart.RightLeg);
        }

        public static BodyPart FromPoint(float height01, float lateral01, ref uint rng)
        {
            if (height01 >= HealthTuning.HeadPointHeight) return BodyPart.Head;
            if (height01 >= HealthTuning.TorsoPointHeight)
            {
                if (lateral01 > HealthTuning.ArmPointLateral) return BodyPart.RightArm;
                if (lateral01 < -HealthTuning.ArmPointLateral) return BodyPart.LeftArm;
                return BodyPart.Torso;
            }
            if (lateral01 > HealthTuning.LegPointLateral) return BodyPart.RightLeg;
            if (lateral01 < -HealthTuning.LegPointLateral) return BodyPart.LeftLeg;
            return RollSide(ref rng, BodyPart.LeftLeg, BodyPart.RightLeg);
        }

        public static float ExplosiveShare(BodyPart part)
        {
            if (part == BodyPart.Torso) return HealthTuning.ExplosiveTorsoShare;
            return HealthTuning.ExplosiveOtherShare;
        }

        private static BodyPart RollSide(ref uint rng, BodyPart left, BodyPart right)
        {
            return HealthRandom.Next01(ref rng) < HealthTuning.SideSplit ? left : right;
        }

        private static void GetSwingWeights(HitStyle style, out float head, out float torso,
            out float arm, out float leg, out bool skillAims)
        {
            skillAims = true;
            switch (style)
            {
                case HitStyle.Overhead:
                    head = HealthTuning.OverheadHead; torso = HealthTuning.OverheadTorso;
                    arm = HealthTuning.OverheadArm; leg = HealthTuning.OverheadLeg; return;
                case HitStyle.Horizontal:
                    head = HealthTuning.HorizontalHead; torso = HealthTuning.HorizontalTorso;
                    arm = HealthTuning.HorizontalArm; leg = HealthTuning.HorizontalLeg; return;
                case HitStyle.Thrust:
                    head = HealthTuning.ThrustHead; torso = HealthTuning.ThrustTorso;
                    arm = HealthTuning.ThrustArm; leg = HealthTuning.ThrustLeg; return;
                case HitStyle.LowSweep:
                    head = HealthTuning.LowSweepHead; torso = HealthTuning.LowSweepTorso;
                    arm = HealthTuning.LowSweepArm; leg = HealthTuning.LowSweepLeg; return;
                case HitStyle.ZombieSwipe:
                    head = HealthTuning.ZombieSwipeHead; torso = HealthTuning.ZombieSwipeTorso;
                    arm = HealthTuning.ZombieSwipeArm; leg = HealthTuning.ZombieSwipeLeg;
                    skillAims = false; return;
                case HitStyle.ZombieBite:
                    head = HealthTuning.ZombieBiteHead; torso = HealthTuning.ZombieBiteTorso;
                    arm = HealthTuning.ZombieBiteArm; leg = HealthTuning.ZombieBiteLeg;
                    skillAims = false; return;
                case HitStyle.AnimalBite:
                    head = HealthTuning.AnimalBiteHead; torso = HealthTuning.AnimalBiteTorso;
                    arm = HealthTuning.AnimalBiteArm; leg = HealthTuning.AnimalBiteLeg;
                    skillAims = false; return;
                default:
                    head = HealthTuning.DownedHead; torso = HealthTuning.DownedTorso;
                    arm = HealthTuning.DownedArm; leg = HealthTuning.DownedLeg;
                    skillAims = false; return;
            }
        }
    }
}
