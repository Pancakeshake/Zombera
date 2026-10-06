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
    ///     Samples how far the equipped weapon sits from the hand bone over a run of frames.
    /// </summary>
    /// <remarks>
    ///     WHY A MULTI-FRAME SAMPLE. "The sword does not stay in the hand while running" is a statement about
    ///     behaviour over time, so a single snapshot cannot confirm or refute it - the transform can look correct
    ///     whenever it is sampled and still separate during locomotion. This records the spread instead: if the
    ///     weapon is rigidly attached the distance is constant, and if it drifts the min/max envelope shows it.
    ///
    ///     Runs as a coroutine so the editor keeps ticking and the animation actually advances; blocking to wait
    ///     for frames would stall the frames being measured.
    /// </remarks>
    public static class WeaponHandAttachmentProbe
    {
        /// <summary>Frames to sample. Long enough to cover several strides at any plausible frame rate.</summary>
        public const int SampleFrames = 240;

        public static IEnumerator Run(StringBuilder report)
        {
            var player = FindPlayer();
            if (player == null)
            {
                report.AppendLine("no player unit");
                yield break;
            }

            var ws = player.GetComponent<WeaponSystem>();
            var av = player.GetComponentInChildren<Animator>();
            var hand = av != null ? av.GetBoneTransform(HumanBodyBones.RightHand) : null;
            var blade = FindBladeVisual(ws);

            report.AppendLine("player    = " + player.name);
            report.AppendLine("animator  = " + (av != null ? av.gameObject.name : "NULL"));
            report.AppendLine("RightHand = " + (hand != null ? hand.name : "NULL"));
            report.AppendLine("weapon    = " + (blade != null ? blade.name : "NULL"));

            if (hand == null || blade == null)
            {
                report.AppendLine();
                report.AppendLine("cannot measure: missing hand or weapon visual");
                yield break;
            }

            report.AppendLine("weapon parent = " + blade.transform.parent.name);
            report.AppendLine("IsSheathed    = " + ws.IsSheathed);
            report.AppendLine();

            var min = float.MaxValue;
            var max = 0f;
            var sum = 0f;
            var parentChanges = 0;
            var lastParent = blade.transform.parent;
            var samples = 0;

            // Also track the weapon's position in the HAND's local space. A rigid attachment keeps that
            // constant; a drift shows up as the local offset wandering even when the world distance does not.
            var relMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var relMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (var i = 0; i < SampleFrames; i++)
            {
                yield return null;

                if (blade == null) { report.AppendLine("weapon destroyed mid-sample"); break; }
                if (hand == null) break;

                var d = Vector3.Distance(blade.transform.position, hand.position);
                min = Mathf.Min(min, d);
                max = Mathf.Max(max, d);
                sum += d;
                samples++;

                var rel = hand.InverseTransformPoint(blade.transform.position);
                relMin = Vector3.Min(relMin, rel);
                relMax = Vector3.Max(relMax, rel);

                if (blade.transform.parent != lastParent)
                {
                    parentChanges++;
                    lastParent = blade.transform.parent;
                }
            }

            report.AppendLine("=== over " + samples + " frames ===");
            report.AppendLine("   world distance weapon<->hand:");
            report.AppendLine("      min = " + min.ToString("F5") + " m");
            report.AppendLine("      max = " + max.ToString("F5") + " m");
            report.AppendLine("      mean= " + (samples > 0 ? sum / samples : 0f).ToString("F5") + " m");
            report.AppendLine("      VARIATION = " + (max - min).ToString("F5") + " m");
            report.AppendLine();
            report.AppendLine("   weapon position in HAND local space (should be constant if rigid):");
            report.AppendLine("      min = " + relMin.ToString("F5"));
            report.AppendLine("      max = " + relMax.ToString("F5"));
            report.AppendLine("      spread = " + (relMax - relMin).ToString("F5"));
            report.AppendLine();
            report.AppendLine("   parent changes during the sample = " + parentChanges);

            report.AppendLine();
            var variation = max - min;
            report.AppendLine(variation < 0.01f
                ? "RESULT: weapon is RIGIDLY attached to the hand (variation under 1 cm)"
                : "RESULT: *** weapon DRIFTS relative to the hand by " + variation.ToString("F4") + " m ***");
        }

        private static Unit FindPlayer()
        {
            foreach (var u in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None))
                if (u != null && u.Role == UnitRole.Player) return u;

            return null;
        }

        private static GameObject FindBladeVisual(WeaponSystem ws)
        {
            if (ws == null) return null;

            var field = typeof(WeaponSystem).GetField("_visualInstances",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (field == null) return null;

            var dict = field.GetValue(ws) as System.Collections.IDictionary;
            if (dict == null) return null;

            foreach (System.Collections.DictionaryEntry e in dict)
            {
                if ((WeaponSlot)e.Key != WeaponSlot.Hand_R) continue;
                return e.Value as GameObject;
            }

            return null;
        }
    }
}
