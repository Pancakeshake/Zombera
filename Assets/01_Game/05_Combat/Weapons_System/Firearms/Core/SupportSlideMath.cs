// Pure, Unity-free logic for the support hand when a world-true long gun out-reaches the left arm.
//
// The rule (user decision): slide the support target BACK ALONG THE WEAPON'S OWN AXIS toward the grip
// until it is reachable, but never past the rear of the forend (the magazine well). If the hand still
// cannot reach at that limit, fade the support weight to zero - one-handed. Nothing here reads DNA:
// the fade is driven by the measured reach shortfall, so a 0.40 body and a 0.50 body take the same path.
//
// Why a quadratic and not "subtract the shortfall": moving the target along the axis changes its
// distance to the shoulder by less than 1:1 (the axis is not collinear with the shoulder->target ray),
// so the exact slide is the smaller root of
//     |P - s*axis|^2 = reach^2,   P = support - shoulder
//     s = P.a - sqrt((P.a)^2 - (|P|^2 - reach^2))
// which is exact for any shoulder/weapon pose and needs no iteration. If the discriminant is negative the
// reach sphere never meets the axis and the target goes straight to the limit.
//
// Hysteresis is on the *raw* shortfall (8 mm either side of the reach boundary), not on the slide, so a
// sprinting/animating shoulder that moves the boundary by a few mm per frame cannot toggle the state.
// The slide itself is rate-limited, and the weight is blended by the caller at supportBlendSeconds, so
// both changes are continuous: no pop.
using System;

namespace Zombera.Combat.Firearms
{
    /// <summary>How far back the support hand may slide, measured in mm from the grip along +X.</summary>
    public static class SupportSlideLimits
    {
        /// <summary>
        ///     Rear of the usable forend per weapon, from the shipped prefab mesh (see
        ///     artifacts/weapons/research/p3ao-support-slide.md for the measurement and confidence). A
        ///     code table, deliberately: the grip catalog is a generated, read-only resource whose entries
        ///     are hand-local poses; a new field would need a solver re-run and a migration of every entry,
        ///     while this number is a property of the MESH and changes only when the model does.
        /// </summary>
        public static float MinSupportDistanceMm(string weapon)
        {
            switch (weapon)
            {
                case "M14": return 95f;
                case "Shotgun": return 100f;
                case "LMG": return 108f;
                case "50_Cal": return 250f;
                case "Rocket_Propelled_Rifl": return 70f;
                case "CrossBow": return 155f;
                default: return 0f;
            }
        }
    }

    public struct SupportReachInput
    {
        public Float3 Shoulder;
        public Float3 SupportPoint;
        public Float3 Axis;
        public float ArmLengthM;
        public float PalmLengthM;
        public float AuthoredDistanceMm;
        public float LimitMm;
        public float CurrentSlideMm;
        public float DeltaSeconds;
        public float TargetWeight;
        public bool Engaged;
    }

    public struct SupportReachResult
    {
        public Float3 Target;
        public float SlideMm;
        public float SlideTargetMm;
        public float Weight;
        public float ShortfallMm;
        public float RequiredSlideMm;
        public bool Engaged;
        public bool AtLimit;
    }

    public static class SupportSlideMath
    {
        /// <summary>Raw shortfall band (mm) that must be crossed before the slide engages or releases.</summary>
        public const float HysteresisMm = 8f;

        /// <summary>Residual shortfall (mm) over which the remaining support weight fades to zero.</summary>
        public const float FadeMm = 60f;

        /// <summary>Slide speed toward the rear (mm/s); a 240 mm slide takes about 0.27 s.</summary>
        public const float SlideMmPerSecond = 900f;

        /// <summary>Slide speed back to the authored point when the arm reaches again (mm/s).</summary>
        public const float RestoreMmPerSecond = 600f;

        public static SupportReachResult Solve(in SupportReachInput input)
        {
            var toSupport = input.SupportPoint - input.Shoulder;
            var distance = toSupport.Length;
            var reach = input.ArmLengthM + input.PalmLengthM;
            if (!(reach > 0.0001f) || !(distance > 0.0001f))
            {
                return Rest(input, input.TargetWeight);
            }

            var shortfallMm = (distance - reach) * 1000f;
            var engaged = input.Engaged ? shortfallMm > -HysteresisMm : shortfallMm > HysteresisMm;
            if (!engaged)
            {
                return Rest(input, input.TargetWeight);
            }

            var axis = Normalize(input.Axis);
            var projected = Float3.Dot(toSupport, axis);
            var requiredMm = RequiredSlideMm(distance, reach, projected);
            var maxSlideMm = Math.Max(0f, input.AuthoredDistanceMm - input.LimitMm);
            var slideTargetMm = Math.Min(requiredMm, maxSlideMm);
            var residualMm = ResidualShortfallMm(distance, reach, projected, slideTargetMm);
            var weight = residualMm > 0f ? 1f - (residualMm / FadeMm) : 1f;
            if (weight < 0f) weight = 0f;
            if (weight > 1f) weight = 1f;

            var rate = slideTargetMm > input.CurrentSlideMm ? SlideMmPerSecond : RestoreMmPerSecond;
            var slideMm = MoveTowards(input.CurrentSlideMm, slideTargetMm, rate * Math.Max(0f, input.DeltaSeconds));
            var point = input.SupportPoint - axis * (slideMm * 0.001f);
            return new SupportReachResult
            {
                Target = point,
                SlideMm = slideMm,
                SlideTargetMm = slideTargetMm,
                Weight = weight * Clamp01(input.TargetWeight),
                ShortfallMm = residualMm,
                RequiredSlideMm = requiredMm,
                Engaged = true,
                AtLimit = requiredMm >= maxSlideMm
            };
        }

        /// <summary>Exact slide (mm) along -axis that puts the support point on the reach sphere.</summary>
        public static float RequiredSlideMm(float distanceM, float reachM, float projectedM)
        {
            var inside = (projectedM * projectedM) - ((distanceM * distanceM) - (reachM * reachM));
            if (inside <= 0f) return float.MaxValue;
            var slide = projectedM - (float)Math.Sqrt(inside);
            return slide > 0f ? slide * 1000f : 0f;
        }

        /// <summary>Shortfall (mm) left after sliding <paramref name="slideMm" /> along the axis.</summary>
        public static float ResidualShortfallMm(float distanceM, float reachM, float projectedM, float slideMm)
        {
            var along = projectedM - (slideMm * 0.001f);
            var perpendicular = Math.Max(0f, (distanceM * distanceM) - (projectedM * projectedM));
            var residual = (float)Math.Sqrt(Math.Max(0f, (along * along) + perpendicular)) - reachM;
            return residual > 0f ? residual * 1000f : 0f;
        }

        private static SupportReachResult Rest(in SupportReachInput input, float weight)
        {
            var slideMm = MoveTowards(input.CurrentSlideMm, 0f, RestoreMmPerSecond * Math.Max(0f, input.DeltaSeconds));
            return new SupportReachResult
            {
                Target = input.SupportPoint - Normalize(input.Axis) * (slideMm * 0.001f),
                SlideMm = slideMm,
                Weight = Clamp01(weight),
                ShortfallMm = 0f,
                RequiredSlideMm = 0f,
                Engaged = false,
                AtLimit = false
            };
        }

        private static float MoveTowards(float current, float target, float step)
        {
            if (current < target)
            {
                return current + step > target ? target : current + step;
            }

            return current - step < target ? target : current - step;
        }

        private static Float3 Normalize(in Float3 value)
        {
            var length = value.Length;
            if (!(length > 1e-6f)) return new Float3(1f, 0f, 0f);
            return new Float3(value.X / length, value.Y / length, value.Z / length);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            return value > 1f ? 1f : value;
        }
    }
}
