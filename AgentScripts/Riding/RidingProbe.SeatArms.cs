// Scope: R2K seat geometry beyond the feet — arm reach to each rein, the shoulder line in the horse's
// frame, and knee/hip positions in that same frame. Read-only; every entry prints "<missing>" and never throws.
using UnityEngine;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private static string ArmLine(string label, string reinName, Animator animator, RideableHorse horse,
            HumanBodyBones upperBone, HumanBodyBones lowerBone, HumanBodyBones handBone, Transform rein)
        {
            var shoulder = Bone(animator, upperBone);
            var elbow = Bone(animator, lowerBone);
            var hand = Bone(animator, handBone);
            if (shoulder == null || elbow == null || hand == null || rein == null || horse == null)
            {
                return "[" + label + "] <missing>";
            }

            var reach = Vector3.Distance(shoulder.position, elbow.position) +
                        Vector3.Distance(elbow.position, hand.position);
            var distance = Vector3.Distance(shoulder.position, rein.position);
            return "[" + label + "] shoulder->" + reinName + " " + distance.ToString("F3") + " m reach=" +
                   reach.ToString("F3") + " m deficit=" + Signed(distance - reach) + " m";
        }

        private static string ShouldersLine(Animator animator, RideableHorse horse)
        {
            var left = Bone(animator, HumanBodyBones.LeftUpperArm);
            var right = Bone(animator, HumanBodyBones.RightUpperArm);
            if (left == null || right == null || horse == null) return "[shoulders] <missing>";

            var leftInHorse = horse.transform.InverseTransformPoint(left.position);
            var rightInHorse = horse.transform.InverseTransformPoint(right.position);
            var line = rightInHorse - leftInHorse;
            line.y = 0f; // yaw is horizontal; a shoulder-height difference is not a twist.
            var yaw = line.sqrMagnitude > 1e-8f
                ? Vector3.SignedAngle(Vector3.right, line, Vector3.up)
                : float.NaN;
            return "[shoulders] leftInHorse=" + leftInHorse.ToString("F3") + " rightInHorse=" +
                   rightInHorse.ToString("F3") + " yawFromHorse=" +
                   (float.IsNaN(yaw) ? "<missing>" : Signed(yaw));
        }

        private static string HorsePointLine(string label, Animator animator, RideableHorse horse,
            HumanBodyBones bone)
        {
            var target = Bone(animator, bone);
            if (target == null || horse == null) return "[" + label + "] inHorse=<missing>";

            return "[" + label + "] inHorse=" +
                   horse.transform.InverseTransformPoint(target.position).ToString("F3");
        }
    }
}
