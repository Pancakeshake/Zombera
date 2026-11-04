// R2B probe entries: measure the real placeholder prefab's seat in metres, then trial a live seat offset and
// saddle splay. A run_script call runs between frames, so every number describes the last rendered frame.
// Cross-call state is the live mount only: nothing here writes a prefab asset, a scene or a save.
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        // ------------------------------------------------------------------ trial table (edit here)
        // SeatOffsetY is added to the measured hips height (positive lifts the rider, negative sinks them);
        // SplayDegrees is the SaddlePoseRig thigh splay. One row per no-arg SeatTrialA/B/C entry.
        private static readonly SeatTrial[] SeatTrialTable =
        {
            new SeatTrial("A", -0.05f, 15f),
            new SeatTrial("B", 0f, 25f),
            new SeatTrial("C", 0.05f, 20f)
        };

        // Mirrors SaddlePoseRig._saddleSplayDegrees (20) and RideableHorse._riderSeatOffset (zero); the prefab
        // builder never authors either, so SeatTrialReset restores these without reading the asset.
        private const float DefaultSplayDegrees = 20f;
        private const float DefaultSeatOffsetY = 0f;

        private const string SplayField = "_saddleSplayDegrees";
        private const string SeatOffsetField = "_riderSeatOffset";

        private readonly struct SeatTrial
        {
            public readonly string Label;
            public readonly float SeatOffsetY;
            public readonly float SplayDegrees;

            public SeatTrial(string label, float seatOffsetY, float splayDegrees)
            {
                Label = label;
                SeatOffsetY = seatOffsetY;
                SplayDegrees = splayDegrees;
            }
        }

        /// <summary>
        ///     One line each, world space, metres, three decimals: hips to Saddle (vertical and horizontal),
        ///     the mean of both upper-leg bones to Saddle vertically, each foot to its stirrup, each hand to its
        ///     rein, then the live splay/seat offset read by reflection. A missing bone or tack node prints
        ///     "&lt;missing&gt;" and never throws.
        /// </summary>
        public static string SeatReport()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var rider = horse.Rider;
            if (rider == null) return "[FAIL] no rider on the seated horse";

            var animator = rider.GetComponentInChildren<Animator>();
            var rig = rider.GetComponent<SaddlePoseRig>();
            var sb = new StringBuilder(1024);
            sb.AppendLine("[seated] horse='" + horse.name + "' rider='" + rider.name + "' SaddlePoseRig=" +
                          RigState(rig) + " animatorClip='" + AnimatorClipName(animator) + "'");
            sb.AppendLine("[sample] between frames: values are as of the last rendered frame (frame " +
                          Time.frameCount + ")");
            sb.AppendLine("[tune] " + SplayField + "=" + ReflectFloat(rig, SplayField) + " " + SeatOffsetField + "=" +
                          ReflectVector3(horse, SeatOffsetField) + " riderLocalPosition=" +
                          rider.transform.localPosition.ToString("F3"));
            sb.AppendLine(HipsLine(animator, horse));
            sb.AppendLine(UpperLegLine(animator, horse));
            sb.AppendLine(DistanceLine("l-foot->Stirrup_L", animator, HumanBodyBones.LeftFoot, horse.StirrupLeft));
            sb.AppendLine(DistanceLine("r-foot->Stirrup_R", animator, HumanBodyBones.RightFoot, horse.StirrupRight));
            sb.AppendLine(DistanceLine("l-hand->Rein_L", animator, HumanBodyBones.LeftHand, horse.ReinLeft));
            sb.AppendLine(DistanceLine("r-hand->Rein_R", animator, HumanBodyBones.RightHand, horse.ReinRight));
            sb.AppendLine(ArmLine("l-arm", "Rein_L", animator, horse, HumanBodyBones.LeftUpperArm,
                HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, horse.ReinLeft));
            sb.AppendLine(ArmLine("r-arm", "Rein_R", animator, horse, HumanBodyBones.RightUpperArm,
                HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, horse.ReinRight));
            sb.AppendLine(ShouldersLine(animator, horse));
            sb.AppendLine(HorsePointLine("l-knee", animator, horse, HumanBodyBones.LeftLowerLeg));
            sb.AppendLine(HorsePointLine("r-knee", animator, horse, HumanBodyBones.RightLowerLeg));
            sb.AppendLine(HorsePointLine("l-hip", animator, horse, HumanBodyBones.LeftUpperLeg));
            sb.AppendLine(HorsePointLine("r-hip", animator, horse, HumanBodyBones.RightUpperLeg));
            return sb.ToString().TrimEnd();
        }

        public static string SeatTrialA() => SeatTrialAt(0);
        public static string SeatTrialB() => SeatTrialAt(1);
        public static string SeatTrialC() => SeatTrialAt(2);

        /// <summary>Restores the prefab defaults (splay 20°, seat offset y 0) on the live mount.</summary>
        public static string SeatTrialReset() => ApplySeat("reset", DefaultSplayDegrees, DefaultSeatOffsetY);

        private static string SeatTrialAt(int index)
        {
            if (index < 0 || index >= SeatTrialTable.Length) return "[FAIL] no seat trial row " + index;

            var row = SeatTrialTable[index];
            return ApplySeat(row.Label, row.SplayDegrees, row.SeatOffsetY);
        }

        /// <summary>
        ///     Writes the live SaddlePoseRig field and the live horse's seat offset, then moves the rider by the
        ///     change in offset (rider.localPosition += newOffset - oldOffset), the same arithmetic
        ///     SeatLocalPosition uses. The splay is read in LateUpdate so it lands next frame by itself.
        ///     The service's applied-hips-height cache is deliberately untouched: it still equals the hips height,
        ///     so TickMount leaves the rider alone, and if the hips height does change SeatLocalPosition lands on
        ///     the same place.
        /// </summary>
        private static string ApplySeat(string label, float splayDegrees, float seatOffsetY)
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var rider = horse.Rider;
            if (rider == null) return "[FAIL] no rider on the seated horse";

            var rig = RiderPoseRig(horse);
            if (rig == null) return "[FAIL] no SaddlePoseRig on the seated rider; mount first";

            if (!TryWrite(rig, SplayField, splayDegrees))
            {
                return "[FAIL] SaddlePoseRig has no float field " + SplayField;
            }

            var oldOffset = horse.RiderSeatOffset;
            var newOffset = oldOffset;
            newOffset.y = seatOffsetY;
            if (!TryWrite(horse, SeatOffsetField, newOffset))
            {
                return "[FAIL] RideableHorse has no Vector3 field " + SeatOffsetField;
            }

            var oldY = rider.transform.localPosition.y;
            rider.transform.localPosition += newOffset - oldOffset;
            var newY = rider.transform.localPosition.y;

            return "trial " + label + " set " + SplayField + "=" + splayDegrees.ToString("F3") + " " +
                   SeatOffsetField + "=" + newOffset.ToString("F3") + "; riderLocalPosition.y " +
                   oldY.ToString("F3") + " -> " + newY.ToString("F3");
        }

        private static SaddlePoseRig RiderPoseRig(RideableHorse horse)
        {
            var rider = horse != null ? horse.Rider : null;
            return rider != null ? rider.GetComponent<SaddlePoseRig>() : null;
        }

        private static string HipsLine(Animator animator, RideableHorse horse)
        {
            var hips = Bone(animator, HumanBodyBones.Hips);
            var saddle = horse.Saddle;
            if (hips == null || saddle == null) return "[hips->Saddle] <missing>";

            var delta = hips.position - saddle.position;
            return "[hips->Saddle] vertical(dy)=" + Signed(delta.y) + " m horizontal(xz)=" +
                   Horizontal(delta) + " m";
        }

        private static string UpperLegLine(Animator animator, RideableHorse horse)
        {
            var left = Bone(animator, HumanBodyBones.LeftUpperLeg);
            var right = Bone(animator, HumanBodyBones.RightUpperLeg);
            var saddle = horse.Saddle;
            if (left == null || right == null || saddle == null) return "[upper-legs->Saddle] <missing>";

            var leftDelta = left.position.y - saddle.position.y;
            var rightDelta = right.position.y - saddle.position.y;
            return "[upper-legs->Saddle] meanVertical(dy)=" + Signed((leftDelta + rightDelta) * 0.5f) +
                   " m left=" + Signed(leftDelta) + " right=" + Signed(rightDelta);
        }

        private static string DistanceLine(string label, Animator animator, HumanBodyBones bone, Transform tack)
        {
            var target = Bone(animator, bone);
            if (target == null || tack == null) return "[" + label + "] <missing>";

            return "[" + label + "] " + Vector3.Distance(target.position, tack.position).ToString("F3") + " m";
        }

        private static Transform Bone(Animator animator, HumanBodyBones bone)
        {
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return null;

            return animator.GetBoneTransform(bone);
        }

        private static string AnimatorClipName(Animator animator)
        {
            if (animator == null) return "<missing>";

            var clips = animator.GetCurrentAnimatorClipInfo(0);
            return clips != null && clips.Length > 0 && clips[0].clip != null ? clips[0].clip.name : "<none>";
        }

        private static string RigState(SaddlePoseRig rig)
        {
            if (rig == null) return "<missing>";

            return rig.enabled ? "enabled" : "disabled";
        }

        private static string ReflectFloat(object target, string fieldName)
        {
            var field = FindField(target, fieldName);
            if (field == null || field.FieldType != typeof(float)) return "<missing>";

            return ((float)field.GetValue(target)).ToString("F3");
        }

        private static string ReflectVector3(object target, string fieldName)
        {
            var field = FindField(target, fieldName);
            if (field == null || field.FieldType != typeof(Vector3)) return "<missing>";

            return ((Vector3)field.GetValue(target)).ToString("F3");
        }

        private static bool TryWrite(object target, string fieldName, object value)
        {
            var field = FindField(target, fieldName);
            if (field == null || field.FieldType != value.GetType()) return false;

            field.SetValue(target, value);
            return true;
        }

        private static FieldInfo FindField(object target, string fieldName)
        {
            if (target == null) return null;

            return target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic |
                                                       BindingFlags.Public);
        }

        private static string Signed(float value) => (value >= 0f ? "+" : "") + value.ToString("F3");

        private static string Horizontal(Vector3 delta) => new Vector2(delta.x, delta.z).magnitude.ToString("F3");

        // ------------------------------------------------------------------ prefab seat shots (4 m)
        public static string ShotPrefabSide() => SeatShot("prefab", false);
        public static string ShotPrefabBehind() => SeatShot("prefab", true);
        public static string ShotDefaultSide() => SeatShot("default", false);
        public static string ShotDefaultBehind() => SeatShot("default", true);
        public static string ShotTrialASide() => SeatShot("trial-a", false);
        public static string ShotTrialABehind() => SeatShot("trial-a", true);
        public static string ShotTrialBSide() => SeatShot("trial-b", false);
        public static string ShotTrialBBehind() => SeatShot("trial-b", true);
        public static string ShotTrialCSide() => SeatShot("trial-c", false);
        public static string ShotTrialCBehind() => SeatShot("trial-c", true);

        /// <summary>Writes r2b-&lt;stem&gt;-side.png / -behind.png via the R2 shot camera (4 m, destroyed in-call).</summary>
        private static string SeatShot(string stem, bool behind)
        {
            return Shot("r2b-" + stem + (behind ? "-behind" : "-side"), behind);
        }
    }
}
