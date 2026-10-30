// Composes the skill-driven aim-error cone (shot centre) with a weapon's pellet pattern (choke).
using System;
using Zombera.Core;

namespace Zombera.Combat.Firearms
{
    public readonly struct ShotCentreSample
    {
        public readonly ConeDirection Direction;
        public readonly bool IsFlinch;

        public ShotCentreSample(ConeDirection direction, bool isFlinch)
        {
            Direction = direction;
            IsFlinch = isFlinch;
        }
    }

    public static class ShotPattern
    {
        /// <summary>Aim-error centre for one shot; shrinks with skill, movement, stance, fatigue, aim and perception.</summary>
        public static ConeDirection SampleCentre(IRandomSource random, float aimConeHalfAngleDegrees)
        {
            return ShotSpreadSampler.Sample(random, aimConeHalfAngleDegrees);
        }

        /// <summary>
        /// One shot centre with the strict hit-chance cap. With probability 1 - cap the shot is a
        /// flinch: its centre lands just outside the target silhouette, so it can never hit that target.
        /// The roll always consumes one draw, keeping the stream deterministic for a fixed seed.
        /// </summary>
        public static ShotCentreSample SampleShotCentre(
            IRandomSource random,
            float maxHitChance01,
            float aimConeHalfAngleDegrees,
            float distance,
            float targetRadius,
            float targetHeight,
            float flinchClearanceDegrees = 0f)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            var cap = maxHitChance01;
            if (cap < 0f)
            {
                cap = 0f;
            }
            else if (cap > 1f)
            {
                cap = 1f;
            }

            var roll = random.NextFloat01();
            if (roll >= cap)
            {
                return new ShotCentreSample(
                    FlinchSampler.Sample(random, distance, targetRadius, targetHeight, flinchClearanceDegrees),
                    true);
            }

            return new ShotCentreSample(SampleCentre(random, aimConeHalfAngleDegrees), false);
        }

        /// <summary>
        /// One pellet around the shot centre. The pattern cone is the weapon's choke, already scaled
        /// by skill; a non-positive pattern returns the centre with no extra draw.
        /// </summary>
        public static Float3 SamplePellet(IRandomSource random, ConeDirection centre, float pelletPatternHalfAngleDegrees)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (!(pelletPatternHalfAngleDegrees > 0f))
            {
                return new Float3(centre.X, centre.Y, centre.Z);
            }

            var offset = ShotSpreadSampler.Sample(random, pelletPatternHalfAngleDegrees);
            return ShotGeometry.RotateOntoAxis(offset, new Float3(centre.X, centre.Y, centre.Z));
        }
    }
}
