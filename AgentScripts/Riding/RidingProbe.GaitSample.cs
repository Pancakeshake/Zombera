// Scope: read-only sample of the seated horse's gait state: one call, one frame. Writes nothing.
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private static readonly string[] GaitTestBones = { "Front_UpperLeg.L", "Rear_UpperThigh.R", "Front_Shin.L" };
        private const string GaitControlBone = "Tail.001";

        /// <summary>
        ///     One line each: frame and gait, the horse Animator, the HorseGaitPlayer graph and mixer, the local
        ///     rotation of each test bone and the control, and the rider's head, which no rig touches.
        /// </summary>
        public static string GaitSample()
        {
            var horse = SeatedHorse();
            if (horse == null) return "[FAIL] no seated horse; mount first";

            var sb = new StringBuilder(512);
            sb.AppendLine("[gait] frame=" + Time.frameCount + " time=" + Time.time.ToString("F3") + " speed=" +
                          horse.Speed.ToString("F2"));
            AppendHorseAnimator(sb, horse);
            AppendGraph(sb, horse);
            AppendBones(sb, horse);
            AppendRiderHead(sb, horse);
            return sb.ToString().TrimEnd();
        }

        private static void AppendHorseAnimator(StringBuilder sb, RideableHorse horse)
        {
            var animator = horse.GetComponentInChildren<Animator>();
            if (animator == null)
            {
                sb.AppendLine("[animator] <missing>");
                return;
            }

            var avatar = animator.avatar;
            sb.AppendLine("[animator] path='" + PathUnder(horse.transform, animator.transform) + "' on='" + animator.name +
                          "' enabled=" + animator.isActiveAndEnabled + " avatar=" +
                          (avatar != null ? avatar.name : "<none>") + " isHuman=" + (avatar != null && avatar.isHuman) +
                          " controller=" + (animator.runtimeAnimatorController != null) + " playableGraphValid=" +
                          animator.playableGraph.IsValid() + " cull=" + animator.cullingMode);
        }

        /// <summary>Path of <paramref name="target" /> below <paramref name="root" />, for reporting the horse's own Animator.</summary>
        private static string PathUnder(Transform root, Transform target)
        {
            if (target == null) return "<missing>";

            var path = target.name;
            for (var current = target.parent; current != null && current != root; current = current.parent)
                path = current.name + "/" + path;
            return path;
        }

        private static void AppendGraph(StringBuilder sb, RideableHorse horse)
        {
            var player = horse.GetComponent<HorseGaitPlayer>();
            if (player == null)
            {
                sb.AppendLine("[player] <missing>");
                return;
            }

            var graph = ReadField<PlayableGraph>(player, "_graph");
            sb.AppendLine("[player] enabled=" + player.isActiveAndEnabled + " skipped=" + ReadField<bool>(player, "_skipped") +
                          " graphValid=" + graph.IsValid() + " playing=" + (graph.IsValid() && graph.IsPlaying()));
            if (!graph.IsValid()) return;

            var weights = ReadField<float[]>(player, "_weights");
            var clips = ReadField<AnimationClipPlayable[]>(player, "_clips");
            sb.Append("[mixer]");
            for (var i = 0; weights != null && clips != null && i < weights.Length && i < clips.Length; i++)
            {
                sb.Append(" ").Append(i).Append(":w=").Append(weights[i].ToString("F2")).Append(",t=")
                    .Append(clips[i].GetTime().ToString("F2"));
            }

            sb.AppendLine();
        }

        private static void AppendBones(StringBuilder sb, RideableHorse horse)
        {
            var transforms = horse.GetComponentsInChildren<Transform>(true);
            foreach (var name in GaitTestBones) sb.AppendLine(BoneLine("bone", name, transforms));
            sb.AppendLine(BoneLine("control", GaitControlBone, transforms));
        }

        private static string BoneLine(string label, string name, Transform[] transforms)
        {
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name != name) continue;

                var q = transforms[i].localRotation;
                return "[" + label + "] " + name + " q=(" + q.x.ToString("F4") + "," + q.y.ToString("F4") + "," +
                       q.z.ToString("F4") + "," + q.w.ToString("F4") + ")";
            }

            return "[" + label + "] " + name + " <missing>";
        }

        private static void AppendRiderHead(StringBuilder sb, RideableHorse horse)
        {
            var rider = horse.Rider;
            var head = rider != null ? Bone(rider.GetComponentInChildren<Animator>(), HumanBodyBones.Head) : null;
            if (head == null)
            {
                sb.AppendLine("[riderHead] <missing>");
                return;
            }

            var q = head.localRotation;
            sb.AppendLine("[riderHead] q=(" + q.x.ToString("F4") + "," + q.y.ToString("F4") + "," + q.z.ToString("F4") +
                          "," + q.w.ToString("F4") + ")");
        }

        private static T ReadField<T>(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            return field != null && field.GetValue(target) is T value ? value : default;
        }
    }
}
