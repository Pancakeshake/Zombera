#region

using System.Collections;
using System.Collections.Generic;
using System.Reflection;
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
    ///     Forcibly draws the weapon, then reports every change to its attachment for a fixed window.
    /// </summary>
    /// <remarks>
    ///     THIS EXISTS TO ANSWER ONE QUESTION: while the game is running normally, does the weapon stay on the hand
    ///     socket? The earlier probe required the tester to draw the weapon by hand and could not tell "never
    ///     drew" apart from "drew and then re-sheathed", which is exactly the ambiguity that has made this fault
    ///     so hard to pin down.
    ///
    ///     So this DRAWS IT ITSELF first, then records only the transitions: parent name, the local transform on
    ///     that parent, whether the sheath state flipped, and the time. A re-sheath is then unambiguous - the
    ///     parent changes back to a leg bone and IsSheathed goes true, with a timestamp.
    /// </remarks>
    public static class SheathStabilityProbe
    {
        public const int SampleFrames = 600;

        public static IEnumerator Run(StringBuilder report)
        {
            var player = FindPlayer();
            if (player == null) { report.AppendLine("no player"); yield break; }

            var ws = player.GetComponent<WeaponSystem>();
            if (ws == null) { report.AppendLine("no WeaponSystem"); yield break; }

            report.AppendLine("forcing Draw() before sampling...");
            ws.Draw();

            // One frame so the rebuild that Draw triggers has happened before we start recording.
            yield return null;

            report.AppendLine("after Draw: IsSheathed = " + ws.IsSheathed);
            report.AppendLine();
            report.AppendLine("frame | IsSheathed | parent        | localPos on parent                | time");
            report.AppendLine(new string('-', 104));

            string lastParent = null;
            var lastSheathed = ws.IsSheathed;
            var flips = 0;

            for (var i = 0; i < SampleFrames; i++)
            {
                yield return null;

                var vis = ResolveHandVisual(ws);
                var parentName = vis != null && vis.transform.parent != null
                    ? vis.transform.parent.name : "NONE";
                var local = vis != null ? vis.transform.localPosition : Vector3.zero;
                var sheathed = ws.IsSheathed;

                var parentChanged = lastParent != null && parentName != lastParent;
                var stateChanged = sheathed != lastSheathed;

                if (parentChanged || stateChanged)
                {
                    flips++;
                    report.AppendLine(
                        i.ToString().PadLeft(5) + " | "
                        + sheathed.ToString().PadRight(10) + " | "
                        + parentName.PadRight(13) + " | "
                        + local.ToString("F5").PadRight(33) + " | "
                        + Time.time.ToString("F2")
                        + (parentChanged ? "   <== PARENT CHANGED" : "")
                        + (stateChanged ? "   <== SHEATH STATE FLIPPED" : ""));
                }

                lastParent = parentName;
                lastSheathed = sheathed;
            }

            var final = ResolveHandVisual(ws);
            report.AppendLine();
            report.AppendLine("transitions observed = " + flips);
            report.AppendLine("final IsSheathed     = " + ws.IsSheathed);
            report.AppendLine("final parent         = "
                + (final != null && final.transform.parent != null ? final.transform.parent.name : "NONE"));
            report.AppendLine();
            report.AppendLine(flips == 0 && !ws.IsSheathed
                ? "RESULT: the weapon stayed drawn on the same socket for the whole window"
                : "RESULT: *** the weapon changed attachment " + flips + " time(s) ***");
        }

        private static GameObject ResolveHandVisual(WeaponSystem ws)
        {
            var f = typeof(WeaponSystem).GetField("_visualInstances",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var dict = f?.GetValue(ws) as IDictionary;
            if (dict == null) return null;

            foreach (DictionaryEntry e in dict)
                if ((WeaponSlot)e.Key == WeaponSlot.Hand_R) return e.Value as GameObject;

            return null;
        }

        private static Unit FindPlayer()
        {
            foreach (var u in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == UnitRole.Player) return u;
            return null;
        }
    }
}
