// ProbeFemaleDnaPlugins.cs
// Enumerate the plugins on each race's DNA converter controller and print the BONE POSE entries with their
// weights, because that is the only remaining thing that can rotate the jaw after the T-pose is applied.
//
// WHAT HAS ALREADY BEEN RULED OUT, by measurement rather than argument:
//   * the race T-pose           - all 6 HumanFemale and all 6 HumanMale variants carry the identical
//                                 `Mandible` rotation (eulerY 300.37), including the ones each race uses;
//   * the DNA shape sliders     - `jawsSize`, `jawsPosition`, `lipsSize`, `mouthSize`, `chin*` all read
//                                 0.5020 on BOTH races, so they cannot explain a one-sided difference;
//   * the jaw being posed at rest - the male's live `Mandible` equals its T-pose to the degree, while the
//                                 female's is 10.285 degrees away from it.
//
// That leaves a `BonePoseDNAConverterPlugin`: it applies a `UMABonePose` (e.g. `JawOpen`) at a
// `startingPoseWeight`, and a starting weight that is non-zero applies it with NO DNA INPUT AT ALL - which is
// exactly why equal DNA values can still produce a different jaw.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeFemaleDnaPlugins.cs --entry ProbeFemaleDnaPlugins.Run --project-path A:\Zombera

using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;

public static class ProbeFemaleDnaPlugins
{
    public static string Run()
    {
        var log = new StringBuilder("=== DNA converter plugins ===\n");
        Walk(log, "HumanFemale", "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset");
        Walk(log, "HumanMale", "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset");
        return log.ToString();
    }

    /// <summary>
    ///     Every SKELETON modifier that touches the jaw or the lips, on both races.
    ///
    ///     This is the last mechanism left. `SkeletonDNAConverterPlugin` holds `SkeletonModifier`s, and each
    ///     one drives ONE property of ONE bone - `Position`, `Rotation` or `Scale` - through
    ///     `valuesX/Y/Z`, each of which is a `spVal` carrying a base `value` plus a `modifyingDNA` list. A
    ///     `Rotation` modifier on `Mandible` with a non-zero base value rotates the jaw with no bone pose
    ///     involved, which is exactly the shape of the 10.3 degree difference already measured.
    ///
    ///     It has to be listed rather than assumed: the two races are compared so a modifier that exists on
    ///     only one of them is obvious.
    /// </summary>
    public static string RunSkeleton()
    {
        var log = new StringBuilder("=== skeleton modifiers on the jaw/lips ===\n");
        Skeleton(log, "HumanFemale", "Assets/UMA/Content/Core/HumanFemale/RaceData/Human Female.asset");
        Skeleton(log, "HumanMale", "Assets/UMA/Content/Core/HumanMale/RaceData/Human Male.asset");
        return log.ToString();
    }

    private static void Skeleton(StringBuilder log, string label, string racePath)
    {
        var race = AssetDatabase.LoadAssetAtPath<RaceData>(racePath);
        log.AppendLine();
        log.AppendLine(label);

        if (race == null || race.dnaConverterList == null)
        {
            log.AppendLine("  no race data");
            return;
        }

        for (var c = 0; c < race.dnaConverterList.Length; c++)
        {
            var controller = race.dnaConverterList[c] as DynamicDNAConverterController;
            if (controller == null)
                continue;

            var plugins = controller.GetPlugins();
            for (var p = 0; p < plugins.Count; p++)
            {
                var skeletonPlugin = plugins[p] as SkeletonDNAConverterPlugin;
                if (skeletonPlugin == null)
                    continue;

                var modifiers = skeletonPlugin.skeletonModifiers;
                log.AppendLine("  plugin '" + skeletonPlugin.name + "' modifiers="
                               + (modifiers != null ? modifiers.Count : 0));
                if (modifiers == null)
                    continue;

                var shown = 0;
                for (var m = 0; m < modifiers.Count; m++)
                {
                    var modifier = modifiers[m];
                    if (modifier == null || string.IsNullOrEmpty(modifier.hashName))
                        continue;
                    if (!TouchesJaw(modifier.hashName))
                        continue;

                    shown++;
                    log.AppendLine("    " + modifier.hashName.PadRight(18)
                                   + " " + modifier.property
                                   + "  X=" + Describe(modifier.valuesX)
                                   + "  Y=" + Describe(modifier.valuesY)
                                   + "  Z=" + Describe(modifier.valuesZ));
                }

                if (shown == 0)
                    log.AppendLine("    (no modifier targets a jaw or lip bone)");
            }
        }
    }

    private static bool TouchesJaw(string boneName)
    {
        var lowered = boneName.ToLowerInvariant();
        return lowered.Contains("mandible") || lowered.Contains("jaw") || lowered.Contains("lip")
               || lowered.Contains("mouth") || lowered.Contains("tongue");
    }

    private static string Describe(SkeletonModifier.spVal value)
    {
        if (value == null || value.val == null)
            return "(none)";
        var dnaCount = value.val.modifyingDNA != null ? value.val.modifyingDNA.Count : 0;
        return value.val.value.ToString("F4") + "/dna" + dnaCount;
    }

    private static void Walk(StringBuilder log, string label, string racePath)
    {
        var race = AssetDatabase.LoadAssetAtPath<RaceData>(racePath);
        log.AppendLine();
        log.AppendLine(label + "  converters=" + (race != null && race.dnaConverterList != null
            ? race.dnaConverterList.Length
            : 0));

        if (race == null || race.dnaConverterList == null)
            return;

        for (var c = 0; c < race.dnaConverterList.Length; c++)
        {
            var converter = race.dnaConverterList[c];
            if (converter == null)
                continue;

            log.AppendLine("  [" + c + "] " + converter.GetType().Name + " '" + converter.name + "'");

            var asController = converter as DynamicDNAConverterController;
            if (asController == null)
                continue;

            var plugins = asController.GetPlugins();
            log.AppendLine("      plugins=" + (plugins != null ? plugins.Count : 0));
            if (plugins == null)
                continue;

            for (var p = 0; p < plugins.Count; p++)
            {
                var plugin = plugins[p];
                if (plugin == null)
                    continue;

                log.AppendLine("      · " + plugin.GetType().Name + " '" + plugin.name + "'");

                // THE ONE THAT MATTERS: a bone pose applied at a fixed starting weight moves a bone with no
                // DNA input, so it is invisible to any DNA-value comparison.
                var bonePose = plugin as BonePoseDNAConverterPlugin;
                if (bonePose == null)
                    continue;

                var converters = bonePose.poseDNAConverters;
                if (converters == null)
                    continue;

                for (var i = 0; i < converters.Count; i++)
                {
                    var entry = converters[i];
                    if (entry == null)
                        continue;

                    var pose = entry.poseToApply;
                    log.AppendLine("          pose='" + (pose != null ? pose.name : "(null)") + "'"
                                   + " startingWeight=" + entry.startingPoseWeight.ToString("F4"));
                }
            }
        }
    }
}
