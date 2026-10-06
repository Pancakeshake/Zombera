#region

using System.Collections;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Inventory;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Samples the weapon's attachment to the hand across a locomotion transition.
    /// </summary>
    /// <remarks>
    ///     WHY THIS RECORDS A TIMELINE RATHER THAN ONE NUMBER. "It is fine at idle and wrong when running" is a
    ///     statement about a TRANSIENT, and a single before/after sample cannot show which frame it breaks on or
    ///     what changed at that moment. A rigid child of a bone cannot drift from it, so if the weapon really
    ///     separates then the attachment itself is being modified - and the only way to name the cause is to
    ///     catch the frame it happens, together with the state around it.
    ///
    ///     Records, per sample: the parent (a re-socket shows up immediately), the local transform relative to
    ///     the hand, the hand's own lossyScale, the animator's Speed parameter, and whether the weapon is
    ///     considered sheathed. The first row that differs from the previous one IS the transition.
    /// </remarks>
    public static class WeaponRunAttachmentProbe
    {
        public const int SampleFrames = 900;

        public static IEnumerator Run(StringBuilder report)
        {
            var player = FindPlayer();
            if (player == null) { report.AppendLine("no player"); yield break; }

            var ws = player.GetComponent<WeaponSystem>();
            var av = player.GetComponentInChildren<Animator>();
            var hand = av != null ? av.GetBoneTransform(HumanBodyBones.RightHand) : null;
            if (ws == null || hand == null) { report.AppendLine("missing system or hand"); yield break; }

            report.AppendLine("Move around now: idle, then run, then stop. Sampling " + SampleFrames + " frames.");
            report.AppendLine();
            report.AppendLine("frame | parent        | localPos (rel hand)              | handScale | Speed | sheathed | clip");
            report.AppendLine(new string('-', 118));

            Transform lastParent = null;
            var lastLocal = Vector3.zero;
            var lastScale = 0f;
            var changes = 0;
            var firstChangeFrame = -1;

            for (var i = 0; i < SampleFrames; i++)
            {
                yield return null;

                var vis = ResolveVisual(ws);
                if (vis == null) continue;

                var t = vis.transform;
                var local = hand.InverseTransformPoint(t.position);
                var handScale = hand.lossyScale.x;
                var speed = HasFloat(av, "Speed") ? av.GetFloat("Speed") : -1f;
                var clip = CurrentClip(av);

                // Report only frames where something actually changed, plus every 60th for a heartbeat, so the
                // log stays readable and the transition is not buried in identical rows.
                var parentChanged = lastParent != null && t.parent != lastParent;
                var localMoved = lastParent != null && Vector3.Distance(local, lastLocal) > 0.002f;
                var scaleChanged = lastParent != null && Mathf.Abs(handScale - lastScale) > 0.0001f;
                var heartbeat = i % 60 == 0;

                if (parentChanged || localMoved || scaleChanged || heartbeat)
                {
                    report.AppendLine(
                        i.ToString().PadLeft(5) + " | "
                        + t.parent.name.PadRight(13) + " | "
                        + local.ToString("F5").PadRight(32) + " | "
                        + handScale.ToString("F5").PadRight(9) + " | "
                        + speed.ToString("F2").PadRight(5) + " | "
                        + ws.IsSheathed.ToString().PadRight(8) + " | "
                        + clip + (parentChanged ? "   <== PARENT CHANGED" : "")
                              + (scaleChanged ? "   <== HAND SCALE CHANGED" : ""));

                    if (parentChanged || scaleChanged)
                    {
                        changes++;
                        if (firstChangeFrame < 0) firstChangeFrame = i;
                    }
                }

                lastParent = t.parent;
                lastLocal = local;
                lastScale = handScale;
            }

            report.AppendLine();
            report.AppendLine("changes detected = " + changes
                + (firstChangeFrame >= 0 ? "   first at frame " + firstChangeFrame : ""));
            report.AppendLine();
            report.AppendLine("Read it like this: a PARENT CHANGE means the weapon was re-socketed mid-run; a HAND SCALE");
            report.AppendLine("CHANGE means the skeleton itself rescaled, which moves a child placed off the bone origin.");
        }

        private static GameObject ResolveVisual(WeaponSystem ws)
        {
            var f = typeof(WeaponSystem).GetField("_visualInstances",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var dict = f?.GetValue(ws) as System.Collections.IDictionary;
            if (dict == null) return null;

            foreach (System.Collections.DictionaryEntry e in dict)
                if ((WeaponSlot)e.Key == WeaponSlot.Hand_R) return e.Value as GameObject;

            return null;
        }

        private static bool HasFloat(Animator av, string name)
        {
            if (av == null) return false;
            foreach (var p in av.parameters)
                if (p.type == AnimatorControllerParameterType.Float && p.name == name) return true;
            return false;
        }

        private static string CurrentClip(Animator av)
        {
            if (av == null) return "-";
            var infos = av.GetCurrentAnimatorClipInfo(0);
            return infos.Length > 0 && infos[0].clip != null ? infos[0].clip.name : "-";
        }

        private static Unit FindPlayer()
        {
            foreach (var u in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == UnitRole.Player) return u;
            return null;
        }
    }
}
