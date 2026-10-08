#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

#endregion

namespace Zombera.Editor.Diagnostics
{
    /// <summary>
    ///     Walks the whole "equipped weapon becomes a playing attack animation" chain and names the first broken link.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS, IN ONE SENTENCE: six separate bugs in a single session all had the same shape - the
    ///     system looked correct and did nothing. Every one was found by measuring, none by playing:
    ///
    ///       - a FieldInitializer entry the prefab's serialized array silently overrode, so the sword attack option
    ///         was never a candidate and punches were chosen instead;
    ///       - a null weaponSystem reference that made IsMeleeWeaponEquipped return false on its first line;
    ///       - a trigger parameter set by code that NO transition consumed;
    ///       - an attack state with no outgoing transitions, reachable and inescapable;
    ///       - an animation clip with wrapMode = Loop and isLooping = false, because those are different things;
    ///       - a doc comment describing a Draw() call that had no caller on the player's attack path.
    ///
    ///     Each was individually invisible. A chain check makes them visible together, and names which link broke,
    ///     which is the difference between "combat does not work" and "option 7 is missing from the prefab".
    ///
    ///     Read-only. Safe to run at any time, in or out of play mode.
    /// </remarks>
    public static class CombatWiringProbe
    {
        private const string PlayerPrefabPath = "Assets/Player.prefab";

        private const string PlayerControllerPath =
            "Assets/02_Shared/Animations/Players/Player_Default.controller";

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "diagnostics", "combat-wiring.txt");

        public static string Run()
        {
            var report = new StringBuilder();
            report.AppendLine("COMBAT WIRING AUDIT");
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("  This walks the chain from equipped weapon to playing animation and reports every link.");
            report.AppendLine();

            var failures = new List<string>();

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            if (prefab == null) { report.AppendLine("  Player.prefab NOT FOUND"); return Finish(report, failures); }

            var pac = prefab.GetComponentInChildren<PlayerAnimationController>(true);
            if (pac == null) { report.AppendLine("  PlayerAnimationController NOT FOUND"); return Finish(report, failures); }

            var so = new SerializedObject(pac);
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
            if (controller == null) { report.AppendLine("  controller NOT FOUND"); return Finish(report, failures); }

            var sm = controller.layers[0].stateMachine;

            // ---- 1. the weapon system the gate reads ------------------------------------------------------
            report.AppendLine("=== 1. weapon reference ===");
            var wsProp = so.FindProperty("weaponSystem");
            var wsAssigned = wsProp != null && wsProp.objectReferenceValue != null;
            report.AppendLine("  prefab weaponSystem      : "
                + (wsProp == null ? "FIELD MISSING" : wsAssigned ? wsProp.objectReferenceValue.name : "NULL")
                + (wsAssigned ? "" : "   (code falls back to GetComponent, so this is a warning not a failure)"));

            var wsOnPrefab = prefab.GetComponentInChildren<WeaponSystem>(true);
            report.AppendLine("  WeaponSystem on prefab   : " + (wsOnPrefab == null ? "*** ABSENT ***" : wsOnPrefab.gameObject.name));
            if (wsOnPrefab == null) failures.Add("no WeaponSystem component on the player prefab");

            // ---- 2. every attack option must resolve to something playable --------------------------------
            report.AppendLine();
            report.AppendLine("=== 2. attack options -> state -> clip ===");
            report.AppendLine("  Each option needs: a state that exists, a clip on that state, and a way back out.");

            var options = so.FindProperty("weightedAttackOptions");
            if (options == null) { failures.Add("weightedAttackOptions field missing"); }
            else
            {
                report.AppendLine("  options = " + options.arraySize);
                report.AppendLine();
                report.AppendLine("    #  style          trigger                      state                    clip              exits");

                for (var i = 0; i < options.arraySize; i++)
                {
                    var el = options.GetArrayElementAtIndex(i);
                    var styleProp = el.FindPropertyRelative("attackStyle");
                    var trigProp = el.FindPropertyRelative("triggerParameter");
                    var stateProp = el.FindPropertyRelative("fallbackStateName");

                    var style = styleProp.enumDisplayNames[styleProp.enumValueIndex];
                    var trigger = trigProp.stringValue;
                    var stateName = stateProp.stringValue;

                    var state = FindState(sm, stateName);
                    var clipName = state?.motion is AnimationClip c ? c.name : (state == null ? "-" : "no clip");
                    var exits = state?.transitions.Length ?? 0;

                    var stateOk = state != null;
                    var clipOk = state?.motion is AnimationClip;
                    var exitOk = exits > 0;
                    var trigOk = HasTrigger(controller, trigger) && TriggerConsumed(sm, trigger);

                    if (!stateOk) failures.Add("option " + i + " (" + style + "): state '" + stateName + "' does not exist");
                    else if (!clipOk) failures.Add("option " + i + " (" + style + "): state '" + stateName + "' has no clip");
                    if (stateOk && !exitOk) failures.Add("option " + i + " (" + style + "): state '" + stateName + "' is a DEAD END");
                    if (!trigOk) failures.Add("option " + i + " (" + style + "): trigger '" + trigger + "' is missing or unconsumed");

                    report.AppendLine("    " + i.ToString().PadRight(3)
                        + style.PadRight(15)
                        + trigger.PadRight(29)
                        + stateName.PadRight(25)
                        + clipName.PadRight(18)
                        + exits
                        + (stateOk && clipOk && exitOk && trigOk ? "" : "   <-- " + Describe(stateOk, clipOk, exitOk, trigOk)));
                }
            }

            // ---- 3. the melee gate must be able to find a melee option ------------------------------------
            report.AppendLine();
            report.AppendLine("=== 3. melee gate ===");
            var hasSwordOption = false;
            if (options != null)
                for (var i = 0; i < options.arraySize; i++)
                {
                    var st = options.GetArrayElementAtIndex(i).FindPropertyRelative("attackStyle");
                    if (st.enumValueIndex == (int)CombatAttackStyle.SwordSlash) hasSwordOption = true;
                }

            report.AppendLine("  SwordSlash option present : " + hasSwordOption
                + (hasSwordOption ? "" : "   *** TryFindAttackOption can never succeed, so a katana falls back to punches ***"));
            if (!hasSwordOption)
                failures.Add("SwordSlash is not in the prefab's weightedAttackOptions - a melee weapon will use the unarmed pool");

            // ---- 4. the sword chain ------------------------------------------------------------------------
            report.AppendLine();
            report.AppendLine("=== 4. melee combo chain ===");
            var chainProp = so.FindProperty("swordComboStateNames");
            if (chainProp == null) failures.Add("swordComboStateNames field missing");
            else
            {
                report.AppendLine("  chain length = " + chainProp.arraySize);
                for (var i = 0; i < chainProp.arraySize; i++)
                {
                    var name = chainProp.GetArrayElementAtIndex(i).stringValue;
                    var st = FindState(sm, name);
                    var ok = st != null && st.motion is AnimationClip && st.transitions.Length > 0;
                    report.AppendLine("    [" + i + "] '" + name + "'".PadRight(34)
                        + (st == null ? "*** STATE MISSING ***"
                            : (st.motion is AnimationClip cc ? cc.name : "no clip").PadRight(18)
                              + " exits=" + st.transitions.Length + (ok ? "" : "   *** BROKEN LINK ***")));
                    if (!ok) failures.Add("combo chain link " + i + " ('" + name + "') is missing, has no clip, or is a dead end");
                }
            }

            // ---- 5. encounter timing, which is what the animation has to sync to --------------------------
            report.AppendLine();
            report.AppendLine("=== 5. encounter timing (the animation must fit inside these) ===");
            var mgr = UnityEngine.Object.FindFirstObjectByType<CombatEncounterManager>();
            if (mgr == null)
            {
                report.AppendLine("  CombatEncounterManager not in the open scene - timing not readable here");
                report.AppendLine("  (run in play mode on a scene with combat to see the real numbers)");
            }
            else
            {
                var mt = typeof(CombatEncounterManager);
                const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance;
                var windup = mt.GetField("attackWindupSeconds", F)?.GetValue(mgr);
                var scheduler = mt.GetField("tickScheduler", F)?.GetValue(mgr);
                var interval = scheduler?.GetType().GetProperty("TickIntervalSeconds")?.GetValue(scheduler);
                var hitRange = mt.GetField("requiredMeleeHitRange", F)?.GetValue(mgr);
                var needFacing = mt.GetField("requireFacingToLandHit", F)?.GetValue(mgr);

                report.AppendLine("  attackWindupSeconds      = " + windup);
                report.AppendLine("  tickIntervalSeconds      = " + interval);
                report.AppendLine("  requiredMeleeHitRange    = " + hitRange);
                report.AppendLine("  requireFacingToLandHit   = " + needFacing);
                report.AppendLine();
                report.AppendLine("  Damage lands attackWindupSeconds after the attack tick, so the swing animation");
                report.AppendLine("  should reach its strike pose at that moment. A clip much shorter than the windup");
                report.AppendLine("  will finish before the hit; much longer and the hit lands mid-windup.");
            }

            return Finish(report, failures);
        }

        private static string Finish(StringBuilder report, List<string> failures)
        {
            report.AppendLine();
            report.AppendLine("==================================================================");
            if (failures.Count == 0)
            {
                report.AppendLine("  ALL LINKS OK - the chain from equipped weapon to playing animation is intact.");
            }
            else
            {
                report.AppendLine("  " + failures.Count + " BROKEN LINK(S):");
                foreach (var f in failures) report.AppendLine("     - " + f);
            }
            report.AppendLine("==================================================================");

            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
            return report.ToString();
        }

        private static string Describe(bool state, bool clip, bool exits, bool trigger)
        {
            var parts = new List<string>();
            if (!state) parts.Add("no state");
            if (!clip) parts.Add("no clip");
            if (!exits) parts.Add("dead end");
            if (!trigger) parts.Add("trigger unused");
            return string.Join(", ", parts);
        }

        private static bool HasTrigger(AnimatorController c, string name)
        {
            foreach (var p in c.parameters)
                if (p.type == AnimatorControllerParameterType.Trigger && p.name == name) return true;
            return false;
        }

        private static bool TriggerConsumed(AnimatorStateMachine sm, string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var t in sm.anyStateTransitions)
                foreach (var c in t.conditions)
                    if (c.parameter == name) return true;
            foreach (var cs in sm.states)
            {
                if (cs.state == null) continue;
                foreach (var t in cs.state.transitions)
                    foreach (var c in t.conditions)
                        if (c.parameter == name) return true;
            }
            foreach (var sub in sm.stateMachines)
                if (TriggerConsumed(sub.stateMachine, name)) return true;
            return false;
        }

        private static AnimatorState FindState(AnimatorStateMachine sm, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (var cs in sm.states)
                if (cs.state != null && string.Equals(cs.state.name, name, StringComparison.OrdinalIgnoreCase))
                    return cs.state;
            foreach (var sub in sm.stateMachines)
            {
                var found = FindState(sub.stateMachine, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
