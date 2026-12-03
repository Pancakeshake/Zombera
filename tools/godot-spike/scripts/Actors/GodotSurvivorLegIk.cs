// Two-bone leg solve in skeleton space, retaining the incoming swing plane and bone twist.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotSurvivorLegIk
    {
        // The caller binds a direct thigh/shin/foot chain once. All inputs are in skeleton space.
        internal static bool Apply(Skeleton3D skeleton, int thigh, int shin, int foot,
            Vector3 targetAnkle, Vector3 kneeForward, Quaternion? ankleRotation = null)
        {
            var hip = skeleton.GetBoneGlobalPose(thigh);
            var knee = skeleton.GetBoneGlobalPose(shin);
            var ankle = skeleton.GetBoneGlobalPose(foot);
            var upper = knee.Origin - hip.Origin;
            var lower = ankle.Origin - knee.Origin;
            if (!targetAnkle.IsFinite() || !kneeForward.IsFinite()) return false;

            var oldShin = knee.Basis.GetRotationQuaternion();
            var footRotation = ankleRotation ?? ankle.Basis.GetRotationQuaternion();
            if (targetAnkle.IsEqualApprox(ankle.Origin))
            {
                if (ankleRotation.HasValue) SetLocalRotation(skeleton, foot, oldShin, footRotation);
                return true;
            }
            if (!Solve(upper, lower, targetAnkle - hip.Origin, kneeForward, out var newUpper, out var newLower))
                return false;

            var swing = ShortestArc(upper.Normalized(), newUpper.Normalized());
            var oldThigh = hip.Basis.GetRotationQuaternion();
            var newThigh = (swing * oldThigh).Normalized();
            var parentRotation = oldThigh * skeleton.GetBonePoseRotation(thigh).Inverse();
            var shinSwing = ShortestArc(swing * lower.Normalized(), newLower.Normalized());
            var newShin = (shinSwing * swing * oldShin).Normalized();
            SetLocalRotation(skeleton, thigh, parentRotation, newThigh);
            SetLocalRotation(skeleton, shin, newThigh, newShin);
            SetLocalRotation(skeleton, foot, newShin, footRotation);
            return true;
        }

        private static bool Solve(Vector3 upper, Vector3 lower, Vector3 target, Vector3 forward,
            out Vector3 newUpper, out Vector3 newLower)
        {
            newUpper = newLower = Vector3.Zero;
            var a = upper.Length();
            var b = lower.Length();
            var oldAxis = (upper + lower).Normalized();
            if (a < 1e-6f || b < 1e-6f || oldAxis.IsZeroApprox()) return false;
            var targetDistance = target.Length();
            var axis = targetDistance > 1e-6f ? target / targetDistance : oldAxis;
            var margin = MathF.Min(a, b) * 0.001f;
            var reach = Math.Clamp(targetDistance, MathF.Abs(a - b) + margin, a + b - margin);
            var along = (a * a - b * b + reach * reach) / (2f * reach);
            var across = MathF.Sqrt(MathF.Max(0f, a * a - along * along));
            var pole = ShortestArc(oldAxis, axis) * KneePole(upper, oldAxis, forward, a);
            newUpper = axis * along + pole * across;
            newLower = axis * reach - newUpper;
            return true;
        }

        private static Vector3 KneePole(Vector3 upper, Vector3 axis, Vector3 forward, float thighLength)
        {
            var pole = upper.Slide(axis);
            var hint = forward.Slide(axis).Normalized();
            if (hint.IsZeroApprox()) hint = pole.IsZeroApprox() ? Perpendicular(axis) : pole.Normalized();
            // Near extension, a small reverse bend in a sampled clip can alternate the bend side.
            pole -= hint * MathF.Min(0f, pole.Dot(hint));
            pole += hint * MathF.Max(0f, thighLength * 0.035f - pole.Length());
            return pole.Normalized();
        }

        private static Quaternion ShortestArc(Vector3 from, Vector3 to)
        {
            var scalar = 1f + Math.Clamp(from.Dot(to), -1f, 1f);
            if (scalar < 1e-6f) return new Quaternion(Perpendicular(from), MathF.PI);
            var v = from.Cross(to);
            return new Quaternion(v.X, v.Y, v.Z, scalar).Normalized();
        }

        private static Vector3 Perpendicular(Vector3 axis) =>
            axis.Cross(MathF.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();

        private static void SetLocalRotation(Skeleton3D skeleton, int bone, Quaternion parent, Quaternion rotation) =>
            skeleton.SetBonePoseRotation(bone, (parent.Inverse() * rotation).Normalized());
    }
}
