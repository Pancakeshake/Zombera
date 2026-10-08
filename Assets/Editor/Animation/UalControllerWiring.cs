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
    ///     Points animator states at the UAL clips directly, replacing the older ExtractedClips equivalents.
    /// </summary>
    /// <remarks>
    ///     WHY NO BAKE IS NEEDED. The UAL clips are stored as Humanoid MUSCLE curves - 130 curves with an empty
    ///     binding path - so the playing character's avatar supplies the bone mapping at runtime. That is why a
    ///     UAL sword clip already plays on the UMA soldier. Pointing a state at a UAL clip is therefore a
    ///     first-class swap, not a conversion.
    ///
    ///     WHAT THIS REPLACES. The player controller currently references clips named Armature_*, which are
    ///     extracts of the same source library but exported through an older pipeline. The re-exported UAL files
    ///     are the corrected originals, so the states are re-pointed at them.
    ///
    ///     STATE STRUCTURE IS PRESERVED. Blend trees keep their child COUNT and their positions; only the motion
    ///     on each child is exchanged. Rebuilding a blend tree would silently discard blend parameters and
    ///     thresholds that the state machine depends on.
    /// </remarks>
    public static class UalControllerWiring
    {
        private const string PlayerControllerPath =
            "Assets/02_Shared/Animations/Players/Player_Default.controller";

        private const string ZombieControllerPath =
            "Assets/02_Shared/Animations/Zombies/Zombie_Default.controller";

        /// <summary>
        ///     Clip sources, in PRIORITY ORDER. The yaw-stripped copies come first so they win over the
        ///     un-stripped originals when both define the same name.
        /// </summary>
        /// <remarks>
        ///     The stripped set exists because the UAL locomotion clips swing the root yaw by 5-22 degrees per
        ///     cycle, which shows as the character twisting left and right while running. Turning is owned by
        ///     UnitController.Rotate, so the swing has no job here. Priority matters: if the un-stripped files
        ///     were searched first, every state would silently keep the twist.
        /// </remarks>
        private static readonly string[] UalSources =
        {
            UalToProjectShape.OutputFolder,
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL1_fixed.fbx",
            "Assets/02_Shared/Animations/Animation Packs/_ReexportTest/UAL2_fixed.fbx"
        };

        public static string ReportPath =>
            Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "master-studio", "controller-wiring.txt");

        /// <summary>Re-points every mapped state. Idempotent: running twice changes nothing the second time.</summary>
        public static string Run(bool apply)
        {
            var report = new StringBuilder();
            report.AppendLine("UAL CONTROLLER WIRING" + (apply ? "  [APPLY]" : "  [DRY RUN]"));
            report.AppendLine("  time = " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            report.AppendLine();

            var clips = BuildUalIndex();
            report.AppendLine("  UAL clips indexed = " + clips.Count + "   sources = " + UalSources.Length);

            // Sanity-check the index against a few names the mapping depends on. A silent lookup failure is the
            // single easiest way for this tool to do nothing while reporting success.
            report.AppendLine();
            report.AppendLine("  index spot check:");
            foreach (var probe in new[]
                     {
                         "Armature_Idle_Loop", "Idle_Loop", "Armature_Walk_Fwd_Loop", "Walk_Fwd_Loop",
                         "Armature_Jog_Fwd_Loop", "Jog_Fwd_Loop", "Armature_Crouch_Enter", "Crouch_Enter",
                         "Armature_Sprint_Loop", "Sprint_Loop", "Armature_Dodge_Left", "Dodge_Left"
                     })
            {
                var ok = clips.TryGetValue(probe, out var found);
                report.AppendLine("     " + probe.PadRight(28)
                    + (ok ? "-> '" + found.name + "'  " + Path.GetFileName(AssetDatabase.GetAssetPath(found))
                          : "*** NOT FOUND ***"));
            }
            report.AppendLine();

            WirePlayer(report, clips, apply);
            WireZombie(report, clips, apply);

            if (apply) AssetDatabase.SaveAssets();
            Write(report);
            return report.ToString();
        }

        private static void WirePlayer(StringBuilder report, Dictionary<string, AnimationClip> clips, bool apply)
        {
            report.AppendLine("==================================================================");
            report.AppendLine("  PLAYER   " + Path.GetFileName(PlayerControllerPath));
            report.AppendLine("==================================================================");

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
            if (controller == null) { report.AppendLine("  controller not found"); report.AppendLine(); return; }

            // Old clip name -> UAL bare name. Keys are the names currently referenced by the controller.
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                // Idle
                ["Armature_Idle_Loop"] = "Idle_Loop",
                ["Armature_Idle_LookAround_Loop"] = "Idle_LookAround_Loop",
                // Walk - the blend tree's slow ring
                ["Armature_Walk_Loop"] = "Walk_Loop",
                ["Armature_Walk_Fwd_Loop"] = "Walk_Fwd_Loop",
                ["Armature_Walk_Bwd_Loop"] = "Walk_Bwd_Loop",
                ["Armature_Walk_L_Loop"] = "Walk_L_Loop",
                ["Armature_Walk_R_Loop"] = "Walk_R_Loop",
                ["Armature_Walk_Fwd_L"] = "Walk_Fwd_L",
                ["Armature_Walk_Fwd_R_Loop"] = "Walk_Fwd_R_Loop",
                ["Armature_Walk_Bwd_L_Loop"] = "Walk_Bwd_L_Loop",
                ["Armature_Walk_Bwd_R_Loop"] = "Walk_Bwd_R_Loop",
                ["Armature_Walk_Carry_Loop"] = "Walk_Carry_Loop",
                // Jog - the blend tree's fast ring
                ["Armature_Jog_Fwd_Loop"] = "Jog_Fwd_Loop",
                ["Armature_Jog_Bwd_Loop"] = "Jog_Bwd_Loop",
                ["Armature_Jog_Left_Loop"] = "Jog_Left_Loop",
                ["Armature_Jog_Right_Loop"] = "Jog_Right_Loop",
                ["Armature_Jog_Fwd_L_Loop"] = "Jog_Fwd_L_Loop",
                ["Armature_Jog_Fwd_R_Loop"] = "Jog_Fwd_R_Loop",
                ["Armature_Jog_Bwd_L_Loop"] = "Jog_Bwd_L_Loop",
                ["Armature_Jog_Bwd_R_Loop"] = "Jog_Bwd_R_Loop",
                // Sprint
                ["Armature_Sprint_Enter"] = "Sprint_Enter",
                ["Armature_Sprint_Loop"] = "Sprint_Loop",
                ["Armature_Sprint_Exit"] = "Sprint_Exit",
                // Crouch
                ["Armature_Crouch_Enter"] = "Crouch_Enter",
                ["Armature_Crouch_Exit"] = "Crouch_Exit",
                ["Armature_Crouch_Idle_Loop"] = "Crouch_Idle_Loop",
                ["Armature_Crouch_Fwd_Loop"] = "Crouch_Fwd_Loop",
                ["Armature_Crouch_Bwd_Loop"] = "Crouch_Bwd_Loop",
                ["Armature_Crouch_Left_Loop"] = "Crouch_Left_Loop",
                ["Armature_Crouch_Right_Loop"] = "Crouch_Right_Loop",
                ["Armature_Crouch_Fwd_L_Loop"] = "Crouch_Fwd_L_Loop",
                ["Armature_Crouch_Fwd_R_Loop"] = "Crouch_Fwd_R_Loop",
                ["Armature_Crouch_Bwd_L_Loop"] = "Crouch_Bwd_L_Loop",
                ["Armature_Crouch_Bwd_R_Loop"] = "Crouch_Bwd_R_Loop",
                // Crawl
                ["Armature_Crawl_Enter"] = "Crawl_Enter",
                ["Armature_Crawl_Exit"] = "Crawl_Exit",
                ["Armature_Crawl_Idle_Loop"] = "Crawl_Idle_Loop",
                ["Armature_Crawl_Fwd_Loop"] = "Crawl_Fwd_Loop",
                ["Armature_Crawl_Bwd_Loop"] = "Crawl_Bwd_Loop",
                ["Armature_Crawl_Left_Loop"] = "Crawl_Left_Loop",
                ["Armature_Crawl_Right_Loop"] = "Crawl_Right_Loop",
                // Turns, sit, dodge, hit, death
                ["Armature_Turn90_L"] = "Turn90_L",
                ["Armature_Turn90_R"] = "Turn90_R",
                ["Armature_GroundSit_Enter"] = "GroundSit_Enter",
                ["Armature_GroundSit_Exit"] = "GroundSit_Exit",
                ["Armature_GroundSit_Idle_Loop"] = "GroundSit_Idle_Loop",
                ["Armature_Dodge_Left"] = "Dodge_Left",
                ["Armature_Dodge_Right"] = "Dodge_Right",
                ["Armature_Hit_Chest"] = "Hit_Chest",
                ["Armature_Death01 1"] = "Death01",
                ["Armature_Death02 1"] = "Death02"
            };

            ApplyMap(report, controller, clips, map, apply);
            report.AppendLine();
        }

        private static void WireZombie(StringBuilder report, Dictionary<string, AnimationClip> clips, bool apply)
        {
            report.AppendLine("==================================================================");
            report.AppendLine("  ZOMBIE   Zombie_Default");
            report.AppendLine("==================================================================");

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ZombieControllerPath);
            if (controller == null)
            {
                report.AppendLine("  controller not found at " + ZombieControllerPath);
                report.AppendLine();
                return;
            }

            // Zombie locomotion already points at extracts of the same UAL clips; this re-points them at the
            // corrected originals and fills in the directional set the blend tree lacks.
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Armature_Zombie_Walk_Fwd_Loop"] = "Zombie_Walk_Fwd_Loop",
                ["Armature_Zombie_Walk_Bwd_Loop"] = "Zombie_Walk_Bwd_Loop",
                ["Armature_Zombie_Walk_L_Loop"] = "Zombie_Walk_L_Loop",
                ["Armature_Zombie_Walk_R_Loop"] = "Zombie_Walk_R_Loop",
                ["Armature_Zombie_Walk_Fwd_L_Loop"] = "Zombie_Walk_Fwd_L_Loop",
                ["Armature_Zombie_Walk_Fwd_R_Loop"] = "Zombie_Walk_Fwd_R_Loop",
                ["Armature_Zombie_Walk_Bwd_L_Loop"] = "Zombie_Walk_Bwd_L_Loop",
                ["Armature_Zombie_Walk_Bwd_R_Loop"] = "Zombie_Walk_Bwd_R_Loop",
                ["Armature_Zombie_Idle"] = "Zombie_Idle_Loop",
                ["Zombie_Idle"] = "Zombie_Idle_Loop",
                ["Zombie_Bite"] = "Zombie_Bite",
                ["Zombie_Scratch"] = "Zombie_Scratch",
                ["Zombie_Spawn"] = "Zombie_Spawn"
            };

            ApplyMap(report, controller, clips, map, apply);
            report.AppendLine();
        }

        /// <summary>
        ///     Walks every state, swapping motions according to the map without touching structure.
        /// </summary>
        private static void ApplyMap(
            StringBuilder report,
            AnimatorController controller,
            Dictionary<string, AnimationClip> clips,
            Dictionary<string, string> rawMap,
            bool apply)
        {
            // Both sides of the lookup go through Normalise, so an FBX pipe-name, a file-style underscore name
            // and a bare .anim name all resolve to the same entry.
            var map = NormalisedMap(rawMap);

            var swapped = 0;
            var alreadyCorrect = 0;
            var noUalClip = new List<string>();

            foreach (var layer in controller.layers)
                WalkStateMachine(report, layer.stateMachine, clips, map, apply,
                    ref swapped, ref alreadyCorrect, noUalClip);

            report.AppendLine();
            report.AppendLine("  swapped        = " + swapped);
            report.AppendLine("  already UAL    = " + alreadyCorrect);
            report.AppendLine("  no UAL clip    = " + noUalClip.Count
                + (noUalClip.Count > 0 ? ": " + string.Join(", ", noUalClip) : ""));
            report.AppendLine("  mode           = " + (apply ? "APPLIED" : "dry run, nothing written"));
        }

        /// <summary>
        ///     Replaces one child's motion while keeping every other field of that child intact.
        /// </summary>
        /// <remarks>
        ///     BlendTree has no SetChildMotion, so the array has to be read, edited and written back through the
        ///     children property. ChildMotion is a struct, so it is copied, its motion field changed, and the copy
        ///     assigned into the array before the array is returned to the tree.
        /// </remarks>
        private static void ReplaceChildMotion(BlendTree tree, int index, Motion replacement)
        {
            if (index < 0 || index >= tree.children.Length) return;

            var children = tree.children;
            var child = children[index];
            child.motion = replacement;
            children[index] = child;
            tree.children = children;
        }

        private static void WalkStateMachine(
            StringBuilder report,
            AnimatorStateMachine machine,
            Dictionary<string, AnimationClip> clips,
            Dictionary<string, string> map,
            bool apply,
            ref int swapped,
            ref int alreadyCorrect,
            List<string> noUalClip)
        {
            // Counts replacements refused by IsSwappable, so a dangling reference is reported rather than
            // silently skipped - a silent skip reads as success, which is how the damage went unnoticed.
            var skipped = 0;

            foreach (var child in machine.states)
            {
                var state = child.state;
                if (state == null) continue;

                // Capture the BEFORE description first. Describing the state after the swap made the report show
                // the same clip on both sides of every change, which reads as "nothing happened" when in fact the
                // swap had been computed.
                var before = DescribeMotion(state.motion);
                var beforePath = state.motion is AnimationClip bc ? AssetDatabase.GetAssetPath(bc) : "";

                var changed = SwapMotion(state, clips, map, ref alreadyCorrect, noUalClip, apply,
                    out var replacement);

                var afterPath = replacement != null ? AssetDatabase.GetAssetPath(replacement) : beforePath;

                if (changed) swapped++;

                report.AppendLine("  " + state.name.PadRight(24)
                    + (changed ? "CHANGED  " : "kept     ")
                    + before);

                // The clip NAME is identical on both sides of every swap - the controller holds
                // 'Armature_Idle_Loop' from ExtractedClips and the replacement is also called
                // 'Armature_Idle_Loop', as an FBX sub-asset. Only the PATH distinguishes them, so the path is
                // what the report must show for the dry run to be checkable.
                if (changed && replacement != null && beforePath != afterPath)
                {
                    report.AppendLine("      from  " + ShortPath(beforePath));
                    report.AppendLine("      to    " + ShortPath(afterPath));
                }
            }

            // Blend tree children are swapped in place, preserving positions and thresholds. Every child is
            // reported, including the ones left alone, because a silent skip is indistinguishable from success -
            // that is how the first dry run appeared to change nothing while actually computing 47 swaps.
            foreach (var child in machine.states)
            {
                var state = child.state;
                if (state?.motion is not BlendTree tree) continue;

                report.AppendLine("  " + state.name.PadRight(24) + "BLENDTREE '" + tree.name + "'  children="
                    + tree.children.Length);

                for (var i = 0; i < tree.children.Length; i++)
                {
                    var motion = tree.children[i].motion;
                    if (motion is not AnimationClip clip)
                    {
                        report.AppendLine("      [" + i + "] " + DescribeMotion(motion) + "   (not a clip)");
                        continue;
                    }

                    var fromPath = AssetDatabase.GetAssetPath(clip);

                    if (!map.TryGetValue(Normalise(clip.name), out var target))
                    {
                        report.AppendLine("      [" + i + "] '" + clip.name + "'   NO MAPPING - left as is");
                        continue;
                    }

                    if (!clips.TryGetValue(Normalise(target), out var replacement) && !clips.TryGetValue(target, out replacement))
                    {
                        report.AppendLine("      [" + i + "] '" + clip.name + "'   UAL '" + target
                            + "' NOT FOUND - left as is");
                        if (!noUalClip.Contains(target)) noUalClip.Add(target);
                        continue;
                    }

                    if (clip == replacement)
                    {
                        report.AppendLine("      [" + i + "] '" + clip.name + "'   already UAL");
                        alreadyCorrect++;
                        continue;
                    }

                    var toPath = AssetDatabase.GetAssetPath(replacement);
                    report.AppendLine("      [" + i + "] '" + clip.name + "'  ->  '" + replacement.name + "'");
                    report.AppendLine("              from " + ShortPath(fromPath));
                    report.AppendLine("              to   " + ShortPath(toPath));

                    if (!IsSwappable(replacement)) { skipped++; continue; }
                    if (apply) ReplaceChildMotion(tree, i, replacement);
                    swapped++;
                }
            }

            if (skipped > 0)
                report.AppendLine("      *** " + skipped + " replacement(s) REFUSED - clip no longer exists on disk ***");

            foreach (var sub in machine.stateMachines)
                WalkStateMachine(report, sub.stateMachine, clips, map, apply,
                    ref swapped, ref alreadyCorrect, noUalClip);
        }

        private static void SwapSubTree(
            StringBuilder report,
            BlendTree tree,
            Dictionary<string, AnimationClip> clips,
            Dictionary<string, string> map,
            bool apply,
            ref int swapped,
            ref int alreadyCorrect)
        {
            for (var i = 0; i < tree.children.Length; i++)
            {
                var motion = tree.children[i].motion;
                if (motion is AnimationClip clip)
                {
                    if (!map.TryGetValue(Normalise(clip.name), out var target)) continue;
                    if (!clips.TryGetValue(Normalise(target), out var replacement)) continue;
                    if (clip == replacement) { alreadyCorrect++; continue; }

                    if (!IsSwappable(replacement)) continue;
                    if (apply) ReplaceChildMotion(tree, i, replacement);
                    swapped++;
                }
                else if (motion is BlendTree sub)
                {
                    SwapSubTree(report, sub, clips, map, apply, ref swapped, ref alreadyCorrect);
                }
            }
        }

        /// <summary>
        ///     Refuses to write a clip that does not actually exist on disk.
        /// </summary>
        /// <remarks>
        ///     THIS GUARD EXISTS BECAUSE ITS ABSENCE DESTROYED A CONTROLLER. A folder holding 46 referenced clips
        ///     was deleted, leaving dangling references that resolve to null. The wiring pass then wrote those
        ///     nulls straight into eighteen states and thirty blend tree children, wiping the motions out of a
        ///     controller that was not under version control. The state machine survived, so it was repairable -
        ///     but nothing here should ever be able to null out a motion again.
        ///
        ///     A clip whose asset path is empty is a sub-asset that has been orphaned, or a deleted asset still
        ///     held by a managed reference. Either way it is not something to assign.
        /// </remarks>
        private static bool IsSwappable(AnimationClip clip)
        {
            if (clip == null) return false;
            return !string.IsNullOrEmpty(AssetDatabase.GetAssetPath(clip));
        }

        private static bool SwapMotion(
            AnimatorState state,
            Dictionary<string, AnimationClip> clips,
            Dictionary<string, string> map,
            ref int alreadyCorrect,
            List<string> noUalClip,
            bool apply,
            out AnimationClip replacement)
        {
            replacement = null;
            if (state.motion is not AnimationClip current) return false;
            if (!map.TryGetValue(Normalise(current.name), out var target)) return false;

            if (!clips.TryGetValue(Normalise(target), out replacement))
            {
                if (!noUalClip.Contains(target)) noUalClip.Add(target);
                replacement = null;
                return false;
            }

            if (replacement == current) { alreadyCorrect++; replacement = null; return false; }

            if (!IsSwappable(replacement)) { replacement = null; return false; }

            if (apply) state.motion = replacement;
            return true;
        }

        /// <summary>
        ///     Re-keys a mapping so its keys are in the canonical form the lookups use.
        /// </summary>
        /// <remarks>
        ///     THE MAP AND THE LOOKUP MUST AGREE ON SPELLING. The maps are written with the older
        ///     'Armature_Idle_Loop' names because that is what the controllers used to hold, while the clips now
        ///     carry 'Armature|Idle_Loop' from the FBX. Normalising only the LOOKUP side left the map keyed on the
        ///     old form, so every lookup missed and the tool reported a perfectly correct index alongside zero
        ///     changes - a no-op that looked like success. Normalising both sides is what makes them meet.
        /// </remarks>
        private static Dictionary<string, string> NormalisedMap(Dictionary<string, string> raw)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in raw)
            {
                var key = Normalise(kv.Key);
                if (!result.ContainsKey(key)) result[key] = kv.Value;
            }
            return result;
        }
        private static string ShortPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "(none)";
            const string prefix = "Assets/02_Shared/Animations/";
            var short_ = path.StartsWith(prefix, StringComparison.Ordinal) ? path.Substring(prefix.Length) : path;
            return short_;
        }

        private static string DescribeMotion(Motion motion)
        {
            if (motion == null) return "NONE";
            if (motion is AnimationClip c) return "CLIP '" + c.name + "'";
            if (motion is BlendTree t) return "BLENDTREE '" + t.name + "' (" + t.children.Length + ")";
            return motion.GetType().Name + " '" + motion.name + "'";
        }

        /// <summary>
        ///     Indexes the re-exported UAL clips, under BOTH the prefixed and unprefixed names.
        /// </summary>
        /// <remarks>
        ///     THE NAMING IS INCONSISTENT AND BOTH FORMS ARE NEEDED. An FBX stores its sub-assets named
        ///     'Armature_Idle_Loop', while the AnimationClip itself reports its name as 'Armature|Idle_Loop'.
        ///     A lookup that only handles one form silently matches nothing - or worse, matches a different clip
        ///     entirely: an earlier probe searching for 'Idle_Loop' found 'Swim_Idle_Loop' first and concluded
        ///     the controller was already on UAL. Registering both spellings of every clip removes that class
        ///     of mistake. First source wins, so UAL1's locomotion set takes precedence over UAL2's.
        /// </remarks>
        private static Dictionary<string, AnimationClip> BuildUalIndex()
        {
            var index = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);

            foreach (var path in UalSources)
            {
                // A source may be a folder of standalone .anim assets or an FBX holding them as sub-assets.
                if (AssetDatabase.IsValidFolder(path))
                {
                    foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { path }))
                    {
                        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                            AssetDatabase.GUIDToAssetPath(guid));
                        if (clip == null) continue;

                        foreach (var key in AliasesFor(clip.name))
                            if (!index.ContainsKey(key)) index[key] = clip;
                    }
                    continue;
                }

                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (o is not AnimationClip clip) continue;
                    if (clip.name.StartsWith("__preview__", StringComparison.Ordinal)) continue;

                    foreach (var key in AliasesFor(clip.name))
                        if (!index.ContainsKey(key)) index[key] = clip;
                }
            }

            return index;
        }

        /// <summary>
        ///     Reduces a clip name to a form that matches regardless of how it was spelled.
        /// </summary>
        /// <remarks>
        ///     THREE SPELLINGS OF THE SAME CLIP APPEAR IN THIS PROJECT, and a map keyed on the wrong one silently
        ///     matches nothing:
        ///       'Armature|Idle_Loop'   - an FBX sub-asset's own name
        ///       'Armature_Idle_Loop'   - the same sub-asset's file name, and the older ExtractedClips naming
        ///       'Idle_Loop'            - a standalone .anim, including the yaw-stripped copies
        ///     Normalising both the map keys and the looked-up name to the bare form makes the mapping immune to
        ///     that. Without it the swap reported zero changes while the index looked perfectly correct.
        /// </remarks>
        private static string Normalise(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;

            // Drop everything up to and including the pipe, if there is one.
            var bar = name.IndexOf('|');
            if (bar >= 0) name = name.Substring(bar + 1);

            // Drop a single leading Armature_ prefix.
            const string prefix = "Armature_";
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                name = name.Substring(prefix.Length);

            return name;
        }
        private static IEnumerable<string> AliasesFor(string rawName)
        {
            // The clip's own name, e.g. 'Armature|Idle_Loop' or 'Armature_Idle_Loop'.
            yield return rawName;

            // Whatever follows a pipe, e.g. 'Idle_Loop'.
            var bar = rawName.IndexOf('|');
            if (bar >= 0)
            {
                var afterBar = rawName.Substring(bar + 1);
                yield return afterBar;
                yield return "Armature_" + afterBar;
            }

            // THE BARE FORM NEEDS THE PREFIXED ALIAS TOO.
            //
            // The yaw-stripped copies are standalone .anim assets named simply 'Idle_Loop', while the controller
            // holds clips named 'Armature_Idle_Loop'. Without this branch the stripped copy would only register
            // under its bare name, the lookup for 'Armature_Idle_Loop' would fall through to the un-stripped FBX,
            // and every state would silently keep the twist this work exists to remove.
            if (rawName.StartsWith("Armature_", StringComparison.OrdinalIgnoreCase))
            {
                yield return rawName.Substring("Armature_".Length);
            }
            else if (bar < 0)
            {
                yield return "Armature_" + rawName;
            }
        }

        private static void Write(StringBuilder report)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath) ?? "artifacts");
            File.WriteAllText(ReportPath, report.ToString());
        }
    }
}
