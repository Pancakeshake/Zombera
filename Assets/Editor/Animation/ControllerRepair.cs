#region

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

#endregion

namespace Zombera.Editor.Animation
{
    /// <summary>
    ///     Restores motions in the player and zombie controllers after their clips have been nulled.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS A TOOL AND NOT A SCRIPT I RUN TWICE.
    ///
    ///     AnimatorController motions are references to clip assets, and ANY operation that deletes or recreates
    ///     a referenced asset nulls them. This has now happened three times: deleting a folder the controller
    ///     pointed at, and twice from a regenerating tool that used DeleteAsset before CreateAsset. Each time the
    ///     controller kept its 44 state names, its transitions and its parameters, and lost only the motions -
    ///     which is why the damage is easy to miss and why "the animations stopped working" kept recurring.
    ///
    ///     The first two repairs were written as throwaway scripts, so the knowledge did not survive the session.
    ///     This one is a tool: callable from the menu, safe to re-run, and it reports what it could not resolve
    ///     instead of leaving a null in place.
    ///
    ///     It only fills states whose motion is MISSING. Anything still holding a clip is left untouched, so a
    ///     deliberate assignment is never overwritten.
    /// </remarks>
    public static class ControllerRepair
    {
        private const string PlayerControllerPath =
            "Assets/02_Shared/Animations/Players/Player_Default.controller";

        private const string ZombieControllerPath =
            "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";

        private const string ConvertedFolder = "Assets/02_Shared/Animations/UAL_Converted";

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "controller-repair.txt");

        /// <summary>Player state name -> converted clip name.</summary>
        private static readonly Dictionary<string, string> PlayerStates = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Idle"] = "Idle_Loop",
            ["Sprint_Enter"] = "Sprint_Enter",
            ["Sprint"] = "Sprint_Loop",
            ["Sprint_Exit"] = "Sprint_Exit",
            ["TurnLeft"] = "Turn90_L",
            ["TurnRight"] = "Turn90_R",
            ["Crouch_Enter"] = "Crouch_Enter",
            ["Crouch_Exit"] = "Crouch_Exit",
            ["Crawl_Enter"] = "Crawl_Enter",
            ["Crawl_Exit"] = "Crawl_Exit",
            ["Sit_Enter"] = "GroundSit_Enter",
            ["Sit"] = "GroundSit_Idle_Loop",
            ["Sit_Exit"] = "GroundSit_Exit",
            ["Hit"] = "Hit_Chest",
            ["DodgeLeft"] = "Dodge_Left",
            ["DodgeRight"] = "Dodge_Right",
            ["Dead"] = "Death01",
            // The sword chain.
            ["Attack_SwordSlash"] = "Sword_Light_A",
            ["Attack_Sword_LightB"] = "Sword_Light_B",
            ["Attack_Sword_LightC"] = "Sword_Light_C",
            ["Attack_Sword_LightD"] = "Sword_Light_D",
            ["Attack_Sword_HeavyA"] = "Sword_Heavy_A",
            ["Attack_Sword_HeavyB"] = "Sword_Heavy_B",
            ["Attack_Sword_HeavyC"] = "Sword_Heavy_C",
            ["Attack_Sword_Dash"] = "Sword_Dash",
            ["Attack_Sword_GroundPound"] = "Sword_GroundPound"
        };

        /// <summary>Blend tree name -> child clip names in child order.</summary>
        private static readonly Dictionary<string, string[]> PlayerTrees = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Locomotion"] = new[]
            {
                "Walk_Loop", "Jog_Fwd_Loop", "Jog_Bwd_Loop", "Jog_Left_Loop",
                "Jog_Right_Loop", "Jog_Fwd_L_Loop", "Jog_Fwd_R_Loop", "Jog_Bwd_R_Loop"
            },
            ["CombatLocomotion"] = new[]
            {
                "Walk_Fwd_Loop", "Walk_Fwd_Loop", "Walk_Bwd_Loop", "Walk_L_Loop",
                "Walk_R_Loop", null, "Walk_Fwd_R_Loop", "Walk_Bwd_L_Loop", "Walk_Bwd_R_Loop"
            },
            ["CrouchLocomotion"] = new[]
            {
                "Crouch_Idle_Loop", "Crouch_Fwd_Loop", "Crouch_Bwd_Loop", "Crouch_Left_Loop",
                "Crouch_Right_Loop", "Crouch_Fwd_L_Loop", "Crouch_Fwd_R_Loop",
                "Crouch_Bwd_L_Loop", "Crouch_Bwd_R_Loop"
            },
            ["CrawlLocomotion"] = new[]
            {
                "Crawl_Idle_Loop", "Crawl_Fwd_Loop", "Crawl_Bwd_Loop", "Crawl_Left_Loop", "Crawl_Right_Loop"
            }
        };

        private static readonly Dictionary<string, string> ZombieStates = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Idle"] = "Zombie_Idle_Loop",
            ["Spawn"] = "Zombie_Spawn",
            ["Attack"] = "Zombie_Bite",
            ["AttackAlt"] = "Zombie_Scratch",
            // Dead3 was pointing at Combat_Idle_Zombie - a combat IDLE, not a death. Measured, it ends 16.9
            // degrees from vertical with the root RISING 0.03 m, so roughly one death in three left the zombie
            // standing upright. There are only two real death clips in either source library, so the third slot
            // reuses Death02; the variant is separated by playback speed and the DeathRoll parameter instead.
            ["Dead1"] = "Death01",
            ["Dead2"] = "Death02",
            ["Dead3"] = "Death02"
        };

        private static readonly Dictionary<string, string[]> ZombieTrees = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Locomotion"] = new[]
            {
                "Zombie_Walk_Fwd_Loop", "Zombie_Walk_Bwd_Loop", "Zombie_Walk_L_Loop", "Zombie_Walk_R_Loop",
                "Zombie_Walk_Fwd_L_Loop", "Zombie_Walk_Fwd_R_Loop",
                "Zombie_Walk_Bwd_L_Loop", "Zombie_Walk_Bwd_R_Loop"
            }
        };

        public static string Run()
        {
            var report = new StringBuilder();
            report.AppendLine("CONTROLLER MOTION REPAIR");
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine("  Fills only MISSING motions. Existing assignments are never overwritten.");
            report.AppendLine();

            var clips = IndexConverted();

            var totalStates = 0;
            var unresolved = new List<string>();

            totalStates += RepairController(report, "PLAYER", PlayerControllerPath, clips, PlayerStates, PlayerTrees, unresolved);
            report.AppendLine();

            totalStates += RepairController(report, "ZOMBIE", ZombieControllerPath, clips, ZombieStates, ZombieTrees, unresolved);

            AssetDatabase.SaveAssets();

            report.AppendLine();
            report.AppendLine("  states repaired   = " + totalStates);
            report.AppendLine("  unresolved        = " + unresolved.Count
                + (unresolved.Count > 0 ? ": " + string.Join("; ", unresolved) : ""));

            Write(report);
            return report.ToString();
        }

        private static int RepairController(
            StringBuilder report,
            string label,
            string path,
            Dictionary<string, AnimationClip> clips,
            Dictionary<string, string> states,
            Dictionary<string, string[]> trees,
            List<string> unresolved)
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (controller == null) { report.AppendLine("  " + label + ": controller not found"); return 0; }

            var sm = controller.layers[0].stateMachine;
            var repaired = 0;
            var stillEmpty = new List<string>();
            var notedUnresolved = new HashSet<string>();

            report.AppendLine("=== " + label + " ===");

            foreach (var cs in sm.states)
            {
                var state = cs.state;
                if (state == null) continue;

                if (state.motion is BlendTree tree)
                {
                    if (!trees.TryGetValue(tree.name, out var targets)) continue;

                    var children = tree.children;
                    var filled = 0;
                    for (var i = 0; i < children.Length && i < targets.Length; i++)
                    {
                        if (targets[i] == null) continue;
                        if (children[i].motion != null) continue;
                        if (!clips.TryGetValue(targets[i], out var clip)) continue;

                        var child = children[i];
                        child.motion = clip;
                        children[i] = child;
                        filled++;
                    }

                    if (filled > 0)
                    {
                        tree.children = children;
                        repaired += filled;
                        report.AppendLine("   BLENDTREE '" + tree.name + "' filled " + filled + " child motion(s)");
                    }
                    continue;
                }

                // A state holding nothing at all, or holding a clip that no longer exists.
                if (state.motion != null && !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(state.motion))) continue;

                if (!states.TryGetValue(state.name, out var target)) continue;

                if (!clips.TryGetValue(target, out var replacement))
                {
                    notedUnresolved.Add(state.name);
                    unresolved.Add(label + " '" + state.name + "' -> clip '" + target + "' not found");
                    continue;
                }

                state.motion = replacement;
                repaired++;
                report.AppendLine("   STATE '" + state.name + "' -> '" + replacement.name + "'");
            }

            // Report anything still empty so a null is never silently left behind - and count it as unresolved.
            // A state whose name is in no mapping table never reached the fill above, so listing it only in the
            // per-controller parenthetical used to leave the run summary reading unresolved = 0 while nulls remained.
            foreach (var cs in sm.states)
            {
                var state = cs.state;
                if (state == null) continue;
                if (state.motion == null)
                {
                    stillEmpty.Add(state.name);
                    if (notedUnresolved.Add(state.name)) unresolved.Add(label + " '" + state.name + "' still empty");
                    continue;
                }

                if (state.motion is BlendTree t)
                    for (var i = 0; i < t.children.Length; i++)
                        if (t.children[i].motion == null)
                        {
                            stillEmpty.Add(t.name + "[" + i + "]");
                            unresolved.Add(label + " '" + t.name + "[" + i + "]' still empty");
                        }
            }

            report.AppendLine("   repaired = " + repaired
                + "   still empty = " + stillEmpty.Count
                + (stillEmpty.Count > 0 ? " (" + string.Join(", ", stillEmpty) + ")" : ""));

            EditorUtility.SetDirty(controller);
            return repaired;
        }

        private static Dictionary<string, AnimationClip> IndexConverted()
        {
            var index = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in AssetDatabase.FindAssets("t:AnimationClip", new[] { ConvertedFolder }))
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
