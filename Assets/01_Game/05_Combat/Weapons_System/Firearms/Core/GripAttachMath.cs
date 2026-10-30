// Pure, Unity-free math behind the in-game grip: transform-chain composition, relative finger pose
// application (bind * delta, never accumulating), weight blending and the analytic-IK wrist rule.
// Mirrors grip\unity-render\GripSheetRender.cs (InstantiateWeapon / ApplyGrasp / SolveLeftArm) so the
// runtime and the accepted grip sheets use the same convention.
using System;

namespace Zombera.Combat.Firearms
{
    public readonly struct Quat4
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float W;

        public Quat4(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        public static Quat4 Identity => new Quat4(0f, 0f, 0f, 1f);

        public Quat4 Normalized()
        {
            var lengthSquared = (X * X) + (Y * Y) + (Z * Z) + (W * W);
            if (!(lengthSquared > 1e-12f))
            {
                return Identity;
            }

            var inverse = 1f / (float)Math.Sqrt(lengthSquared);
            return new Quat4(X * inverse, Y * inverse, Z * inverse, W * inverse);
        }

        public static Quat4 operator *(Quat4 a, Quat4 b)
        {
            return new Quat4(
                (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
                (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
                (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W),
                (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z));
        }

        public static float Dot(Quat4 a, Quat4 b)
        {
            return (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W);
        }
    }

    public static class GripAttachMath
    {
        /// <summary>
        ///     Relative pose exactly as the renderer applies it: <c>base * delta</c>. Applying it to the cached
        ///     base (never to the previous frame's result) is what makes 100 frames identical to one.
        /// </summary>
        public static Quat4 ApplyRelativeRotation(in Quat4 baseRotation, in Quat4 delta, float weight)
        {
            var scaled = Slerp(Quat4.Identity, delta.Normalized(), Clamp01(weight));
            return (baseRotation.Normalized() * scaled).Normalized();
        }

        public static Quat4 Slerp(in Quat4 from, in Quat4 to, float t)
        {
            t = Clamp01(t);
            var cosine = Quat4.Dot(from, to);
            var target = to;
            if (cosine < 0f)
            {
                cosine = -cosine;
                target = new Quat4(-to.X, -to.Y, -to.Z, -to.W);
            }

            if (cosine > 0.9995f)
            {
                return new Quat4(
                    from.X + ((target.X - from.X) * t),
                    from.Y + ((target.Y - from.Y) * t),
                    from.Z + ((target.Z - from.Z) * t),
                    from.W + ((target.W - from.W) * t)).Normalized();
            }

            var angle = (float)Math.Acos(Clamp(cosine, -1f, 1f));
            var sine = (float)Math.Sin(angle);
            var a = (float)Math.Sin((1f - t) * angle) / sine;
            var b = (float)Math.Sin(t * angle) / sine;
            return new Quat4(
                (from.X * a) + (target.X * b),
                (from.Y * a) + (target.Y * b),
                (from.Z * a) + (target.Z * b),
                (from.W * a) + (target.W * b)).Normalized();
        }

        /// <summary>Linear weight ramp that reaches the target in exactly <paramref name="durationSeconds" />.</summary>
        public static float BlendWeight(float current, float target, float deltaSeconds, float durationSeconds)
        {
            if (durationSeconds <= 0f)
            {
                return Clamp01(target);
            }

            var step = deltaSeconds / durationSeconds;
            if (step < 0f)
            {
                step = 0f;
            }

            var value = current + Math.Sign(target - current) * step;
            if (current < target && value > target)
            {
                value = target;
            }
            else if (current > target && value < target)
            {
                value = target;
            }

            return Clamp01(value);
        }

        public static Float3 ComposePoint(in Float3 parentPosition, in Quat4 parentRotation, in Float3 localPosition)
        {
            return parentPosition + Rotate(localPosition, parentRotation);
        }

        public static Quat4 ComposeRotation(in Quat4 parentRotation, in Quat4 localRotation)
        {
            return (parentRotation.Normalized() * localRotation.Normalized()).Normalized();
        }

        public static Float3 Rotate(in Float3 value, in Quat4 rotation)
        {
            var q = rotation.Normalized();
            var u = new Float3(q.X, q.Y, q.Z);
            var s = q.W;
            var term1 = u * (2f * Float3.Dot(u, value));
            var term2 = value * ((s * s) - Float3.Dot(u, u));
            var term3 = Float3.Cross(u, value) * (2f * s);
            return term1 + term2 + term3;
        }

        // ── Frame math: hand-local catalog pose -> world pose ─────────────────────────────────────
        //
        // Unity composes a child as  P = parentPos + parentRot * (parentLossyScale ⊙ localPos).
        // solved-grips.json is hand-local and was ACCEPTED on the same UMA hand the game builds:
        // GripSheetRender.SetParent(rig.RightHand) + localPosition = entry.handLocalPos, localScale = 1.
        // Both rigs therefore share one hand lossyScale (measured 0.5306 in game), so the catalog is already
        // the pose to write. Dividing by that scale (p2l) inflated the local pose by 1/0.5306 = 1.885x and
        // pushed every long gun's root ~350 mm out of the hand.

        /// <summary>World position of a local offset under a scaled parent - Unity's own composition rule.</summary>
        public static Float3 ComposePoint(in Float3 parentPosition, in Quat4 parentRotation, in Float3 parentScale,
            in Float3 localPosition)
        {
            var scaled = new Float3(
                localPosition.X * parentScale.X,
                localPosition.Y * parentScale.Y,
                localPosition.Z * parentScale.Z);
            return parentPosition + Rotate(scaled, parentRotation);
        }

        /// <summary>
        ///     The hand-local pose the runtime must write: the catalog value verbatim. P1 and the game share the
        ///     UMA hand, so their lossy scales cancel and any conversion changes the accepted world offset.
        /// </summary>
        public static Float3 RuntimeHandLocalPosition(in Float3 catalogHandLocalPosition)
        {
            return catalogHandLocalPosition;
        }

        /// <summary>Race name the catalog is keyed by, with the baked-survivor fallback the runtime logs once.</summary>
        public static string RaceFallback(string race)
        {
            return string.IsNullOrEmpty(race) ? "HumanMale" : race;
        }

        /// <summary>Renderer rule: wrist goal = support point - hand rotation * mirrored palm offset.</summary>
        public static Float3 SupportWristTarget(in Float3 supportPoint, in Quat4 handRotation, in Float3 palmOffsetRight)
        {
            var mirrored = new Float3(palmOffsetRight.X, -palmOffsetRight.Y, -palmOffsetRight.Z);
            return supportPoint - Rotate(mirrored, handRotation);
        }

        /// <summary>Fallback aim point when the target has no non-trigger collider: feet + chest height.</summary>
        public static Float3 AimChestPoint(in Float3 feet, float chestHeight)
        {
            return new Float3(feet.X, feet.Y + chestHeight, feet.Z);
        }

        private static float Clamp01(float value)
        {
            if (value < 0f)
            {
                return 0f;
            }

            return value > 1f ? 1f : value;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
            {
                return min;
            }

            return value > max ? max : value;
        }
    }
}
