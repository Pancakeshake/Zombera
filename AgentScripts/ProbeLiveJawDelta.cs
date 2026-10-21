// ProbeLiveJawDelta.cs
// Compare the JAW as actually built on a bare male and a bare female avatar, and against the race T-pose.
//
// WHY THIS EXISTS. The obvious theory - "the female race ships a T-pose with the jaw open" - was measured
// and REFUTED: `RaceData.TPose.boneInfo` gives the identical `Mandible` local rotation for HumanMale and
// HumanFemale ((-0.4972, 0, 0.8676, 0)), and the male renders with its mouth shut. So the difference is not
// in the race data; it appears when the avatar is BUILT.
//
// What can still move the jaw at build time, and each has a different fix:
//   * DNA shape sliders (`jawsPosition`, `jawsSize`, `mouthSize`) - shape, not a hinge;
//   * a `BonePoseDNAConverterPlugin` applying an expression pose (e.g. `JawOpen`) at a starting weight;
//   * the slot's bindposes, which would show as the jaw being at a different place than the body expects.
//
// So the measurement is the DELTA between the live bone and the T-pose: near zero means nothing posed it and
// the open mouth is in the MESH; a clear rotation about the hinge means something applied a pose.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeLiveJawDelta.cs --entry ProbeLiveJawDelta.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeLiveJawDelta
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private static readonly string[] FaceBones =
    {
        "Mandible", "MandibleAdjust", "Tongue01", "LipsSuperior", "LipsInferior", "UpperLips", "Head"
    };

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before jaw probe");

        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== live jaw, bare avatars ===\n");
        var live = new Dictionary<string, Dictionary<string, Transform>>();

        live["HumanMale"] = BuildBare("HumanMale", generator, log);
        live["HumanFemale"] = BuildBare("HumanFemale", generator, log);

        log.AppendLine();
        log.AppendLine("--- per-bone local rotation (live) ---");
        for (var i = 0; i < FaceBones.Length; i++)
        {
            var bone = FaceBones[i];
            log.AppendLine(bone + ":");
            for (var r = 0; r < 2; r++)
            {
                var race = r == 0 ? "HumanMale" : "HumanFemale";
                if (!live[race].TryGetValue(bone, out var transform) || transform == null)
                {
                    log.AppendLine("   " + race.PadRight(12) + "(bone not found)");
                    continue;
                }

                log.AppendLine("   " + race.PadRight(12)
                               + " euler=" + transform.localRotation.eulerAngles.ToString("F2")
                               + "  pos=" + transform.localPosition.ToString("F4"));
            }
        }

        // The number that answers the question: is the female jaw rotated somewhere the male's is not?
        log.AppendLine();
        log.AppendLine("--- mandible delta, female vs male ---");
        if (live["HumanMale"].TryGetValue("Mandible", out var maleJaw)
            && live["HumanFemale"].TryGetValue("Mandible", out var femaleJaw)
            && maleJaw != null && femaleJaw != null)
        {
            log.AppendLine("  angle between jaw local rotations = "
                           + Quaternion.Angle(maleJaw.localRotation, femaleJaw.localRotation).ToString("F3")
                           + " deg");
            log.AppendLine("  male   euler=" + maleJaw.localRotation.eulerAngles.ToString("F2"));
            log.AppendLine("  female euler=" + femaleJaw.localRotation.eulerAngles.ToString("F2"));
        }

        SceneDirtiness.ClearForTests("after jaw probe");
        return log.ToString();
    }

    /// <summary>
    ///     Dumps every DNA value on a bare avatar of each race and the DIFFERENCE between them.
    ///
    ///     The jaw is 10.3 degrees off its T-pose on the female and exactly on it for the male, so something
    ///     sets it after the T-pose is applied. UMA's DNA is the only thing in that window that can move a
    ///     bone, and `GetDNAValues` is the authoritative read of what it produced - reading the converter
    ///     assets instead would mean guessing which of `dnaMorphs`/`BonePoseDNAConverterPlugin` entries is
    ///     live for this race.
    /// </summary>
    public static string RunDna()
    {
        SceneDirtiness.ClearForTests("before dna probe");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var male = BuildBareDna("HumanMale", generator);
        var female = BuildBareDna("HumanFemale", generator);
        if (male == null || female == null)
            return "refused: a bare avatar failed to build";

        var log = new StringBuilder("=== DNA: male vs female ===\n");
        log.AppendLine("male dna count=" + male.Count + "  female dna count=" + female.Count);

        log.AppendLine();
        log.AppendLine("--- every DNA that DIFFERS between the races ---");
        var differing = 0;
        foreach (var pair in male)
        {
            female.TryGetValue(pair.Key, out var other);
            if (Mathf.Abs(pair.Value - other) < 0.0001f)
                continue;
            differing++;
            log.AppendLine("  " + pair.Key.PadRight(22) + " male=" + pair.Value.ToString("F4")
                           + "  female=" + other.ToString("F4"));
        }

        if (differing == 0)
            log.AppendLine("  (none - the two races carry identical DNA values)");

        log.AppendLine();
        log.AppendLine("--- mouth/jaw/lip DNA, both races ---");
        foreach (var pair in male)
        {
            if (!LooksFacial(pair.Key))
                continue;
            female.TryGetValue(pair.Key, out var other);
            log.AppendLine("  " + pair.Key.PadRight(22) + " male=" + pair.Value.ToString("F4")
                           + "  female=" + other.ToString("F4"));
        }

        SceneDirtiness.ClearForTests("after dna probe");
        return log.ToString();
    }

    private static bool LooksFacial(string name)
    {
        var lowered = name.ToLowerInvariant();
        return lowered.Contains("jaw") || lowered.Contains("mouth") || lowered.Contains("lip")
               || lowered.Contains("tongue") || lowered.Contains("teeth") || lowered.Contains("chin");
    }

    private static Dictionary<string, float> BuildBareDna(string race, UMAGeneratorBuiltin generator)
    {
        var root = new GameObject("~DnaProbe_" + race);
        var avatar = UmaDressedAvatar.BuildOutfit(root.transform, race + "Dna", race,
            new List<UMAWardrobeRecipe>(), generator, null, false);
        if (avatar == null)
        {
            Object.DestroyImmediate(root);
            return null;
        }

        var dna = avatar.GetComponent<DynamicCharacterAvatar>()?.GetDNAValues();
        Object.DestroyImmediate(root);
        return dna;
    }

    private static Dictionary<string, Transform> BuildBare(string race, UMAGeneratorBuiltin generator,
        StringBuilder log)
    {
        var result = new Dictionary<string, Transform>();

        var root = new GameObject("~JawProbe_" + race);
        var avatar = UmaDressedAvatar.BuildOutfit(root.transform, race + "Bare", race,
            new List<UMAWardrobeRecipe>(), generator, null, false);

        if (avatar == null)
        {
            log.AppendLine(race + ": bare avatar failed to build");
            Object.DestroyImmediate(root);
            return result;
        }

        var transforms = avatar.GetComponentsInChildren<Transform>(true);
        for (var i = 0; i < transforms.Length; i++)
        {
            var name = transforms[i].name;
            if (!result.ContainsKey(name))
                result[name] = transforms[i];
        }

        var renderers = avatar.GetComponentsInChildren<Renderer>(true);
        log.AppendLine(race + ": renderers=" + renderers.Length + " bones=" + transforms.Length
                       + " jawFound=" + result.ContainsKey("Mandible"));
        return result;
    }
}
