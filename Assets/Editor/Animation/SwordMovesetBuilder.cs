#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Builds a working sword moveset in the player controller, on the converted UAL clips.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. With a melee weapon equipped the controller always selects the SwordSlash attack
    ///     option, and that option was never finished:
    ///
    ///       - it declares triggerParameter "AttackSwordSlashTrigger", and NO transition in the controller
    ///         consumed that trigger, so setting it did nothing whatsoever;
    ///       - it falls back to the state "Attack_SwordSlash", which had NO outgoing transitions, so any state
    ///         it did reach was a dead end the player could never leave.
    ///
    ///     Every other attack style - jab, cross, hook, uppercut, knee, combo, low kick - has a working trigger
    ///     AND a way back out. The sword option had neither, which is why a katana-armed player could not fight.
    ///
    ///     The seven non-sword options are left completely untouched. This only adds sword states and wires the
    ///     missing trigger.
    /// </remarks>
    public static class SwordMovesetBuilder
    {
        private const string ControllerPath =
            "Assets/02_Shared/Animations/Players/Player_Default.controller";

        private const string ClipFolder = "Assets/02_Shared/Animations/UAL_Converted";

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "sword-moveset.txt");

        /// <summary>
        ///     Slot name -> clip name. Every slot gets a state, and every state gets a route back to
        ///     locomotion, so nothing can trap the player the way the original Attack_SwordSlash did.
        /// </summary>
        private static readonly (string State, string Clip, string Trigger)[] Slots =
        {
            ("Attack_SwordSlash", "Sword_Light_A", "AttackSwordSlashTrigger"),
            ("Attack_Sword_LightB", "Sword_Light_B", null),
            ("Attack_Sword_LightC", "Sword_Light_C", null),
            ("Attack_Sword_LightD", "Sword_Light_D", null),
            ("Attack_Sword_HeavyA", "Sword_Heavy_A", null),
            ("Attack_Sword_HeavyB", "Sword_Heavy_B", null),
            ("Attack_Sword_HeavyC", "Sword_Heavy_C", null),
            ("Attack_Sword_Dash", "Sword_Dash", null),
            ("Attack_Sword_GroundPound", "Sword_GroundPound", null)
        };

        public static string Run(bool apply)
        {
            var report = new StringBuilder();
            report.AppendLine("SWORD MOVESET" + (apply ? "  [APPLY]" : "  [DRY RUN]"));
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null) { report.AppendLine("  controller not found"); Write(report); return report.ToString(); }

            var clips = IndexClips();
            report.AppendLine("  clips available = " + clips.Count);

            var sm = controller.layers[0].stateMachine;

            // ---- 1. ensure the sword trigger parameter exists and is CONSUMED ------------------------------
            var triggerNames = new HashSet<string>(controller.parameters
                .Where(p => p.type == AnimatorControllerParameterType.Trigger)
                .Select(p => p.name), StringComparer.Ordinal);

            report.AppendLine();
            report.AppendLine("=== 1. trigger parameter ===");
            if (!triggerNames.Contains("AttackSwordSlashTrigger"))
            {
                report.AppendLine("  'AttackSwordSlashTrigger' missing - it must be added");
                if (apply) controller.AddParameter("AttackSwordSlashTrigger", AnimatorControllerParameterType.Trigger);
            }
            else report.AppendLine("  'AttackSwordSlashTrigger' already exists");

            // ---- 2. build each attack state, with a route back out -----------------------------------------
            report.AppendLine();
            report.AppendLine("=== 2. attack states ===");
            report.AppendLine("  state                        clip                   len    exits");

            var created = 0;
            var rewired = 0;

            foreach (var slot in Slots)
            {
                if (!clips.TryGetValue(slot.Clip, out var clip))
                {
                    report.AppendLine("  " + slot.State.PadRight(29) + "'" + slot.Clip + "' MISSING - skipped");
                    continue;
                }

                var state = FindState(sm, slot.State);
                var isNew = state == null;

                if (isNew)
                {
                    if (!apply) { report.AppendLine("  " + slot.State.PadRight(29) + "(would create)"); continue; }
                    state = sm.AddState(slot.State);
                    created++;
                }
                else if (state.motion != clip)
                {
                    if (apply) state.motion = clip;
                    rewired++;
                }

                if (!apply) continue;

                state.motion = clip;
                state.writeDefaultValues = false;
                state.speed = 1f;

                // Every attack returns to combat idle or combat locomotion, exactly like the punch chain does.
                // This is the part the original Attack_SwordSlash was missing.
                EnsureExit(sm, state, "CombatIdle", 0.15f, true);
                EnsureExit(sm, state, "CombatLocomotion", 0.15f, true);
                EnsureExit(sm, state, "Idle", 0.15f, false);

                report.AppendLine("  " + slot.State.PadRight(29) + "'" + clip.name + "'".PadRight(23)
                    + clip.length.ToString("F2").PadRight(7)
                    + "CombatIdle / CombatLocomotion / Idle");
            }

            // ---- 3. AnyState transition so the trigger actually does something ----------------------------
            report.AppendLine();
            report.AppendLine("=== 3. trigger -> state wiring (AnyState) ===");

            var anyStateWired = false;
            foreach (var t in sm.anyStateTransitions)
            {
                if (t.destinationState == null) continue;
                foreach (var c in t.conditions)
                    if (c.parameter == "AttackSwordSlashTrigger") anyStateWired = true;
            }

            if (anyStateWired)
            {
                report.AppendLine("  already wired - an AnyState transition consumes the trigger");
            }
            else
            {
                report.AppendLine("  NOT wired - this is the bug: the trigger was set and nothing listened");
                if (apply)
                {
                    var target = FindState(sm, "Attack_SwordSlash");
                    if (target != null)
                    {
                        var t = sm.AddAnyStateTransition(target);
                        t.hasExitTime = false;
                        t.duration = 0.08f;
                        t.canTransitionToSelf = false;
                        t.AddCondition(AnimatorConditionMode.If, 0f, "AttackSwordSlashTrigger");
                        t.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsDead");
                        report.AppendLine("  ADDED AnyState -> 'Attack_SwordSlash' on AttackSwordSlashTrigger");
                    }
                    else report.AppendLine("  *** target state not found - cannot wire ***");
                }
            }

            // ---- 4. DieTrigger, which was also never consumed ---------------------------------------------
            report.AppendLine();
            report.AppendLine("=== 4. DieTrigger ===");
            var dieUsed = false;
            foreach (var t in sm.anyStateTransitions)
                foreach (var c in t.conditions)
                    if (c.parameter == "DieTrigger") dieUsed = true;

            if (dieUsed) report.AppendLine("  consumed");
            else
            {
                report.AppendLine("  never consumed - 'Dead' is reached by the IsDead bool instead.");
                report.AppendLine("  left as is: removing a parameter could break callers, and the bool path works.");
            }

            if (apply)
            {
                EditorUtility.SetDirty(controller);
                AssetDatabase.SaveAssets();
            }

            report.AppendLine();
            report.AppendLine("  states created = " + created);
            report.AppendLine("  states rewired = " + rewired);
            report.AppendLine("  mode           = " + (apply ? "APPLIED" : "dry run"));

            Write(report);
            return report.ToString();
        }

        /// <summary>Adds an exit transition unless an equivalent one already exists.</summary>
        private static void EnsureExit(
            AnimatorStateMachine sm, AnimatorState state, string destinationName,
            float duration, bool isInCombat)
        {
            var destination = FindState(sm, destinationName);
            if (destination == null) return;

            var combatMode = isInCombat ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot;

            foreach (var existing in state.transitions)
            {
                if (existing.destinationState == null || existing.destinationState.name != destinationName) continue;
                if (existing.conditions.Length == 0) continue;
                if (existing.conditions[0].parameter == "IsInCombat"
                    && existing.conditions[0].mode == combatMode) return;
            }

            var t = state.AddTransition(destination);
            t.hasExitTime = true;
            t.exitTime = 0.85f;
            t.duration = duration;
            t.hasFixedDuration = true;
            t.AddCondition(combatMode, 0f, "IsInCombat");

            // The two in-combat destinations are distinguished by speed, mirroring the punch chain exactly.
            if (!isInCombat) return;

            if (destinationName == "CombatIdle")
                t.AddCondition(AnimatorConditionMode.Less, 0.10f, "Speed");
            else
                t.AddCondition(AnimatorConditionMode.Greater, 0.10f, "Speed");
        }

        private static AnimatorState FindState(AnimatorStateMachine sm, string name)
        {
            foreach (var cs in sm.states)
                if (cs.state != null && cs.state.name == name) return cs.state;

            foreach (var sub in sm.stateMachines)
            {
                var found = FindState(sub.stateMachine, name);
                if (found != null) return found;
            }
            return null;
        }

        private static Dictionary<string, AnimationClip> IndexClips()
        {
            var index = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in AssetDatabase.FindAssets("t:AnimationClip", new[] { ClipFolder }))
            {
                var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AssetDatabase.GUIDToAssetPath(g));
                if (c != null && !index.ContainsKey(c.name)) index[c.name] = c;
            }
            return index;
        }

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
