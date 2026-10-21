// ProbeJawRender.cs
// Is the open mouth actually the JAW BONE, or is it the head MESH?
//
// Everything upstream has been measured and ruled out: the race T-pose is identical across all twelve
// variants, the facial DNA sliders are identical (0.5020 on both races), and the one bone pose the female
// race applies at starting weight 1.0 stores an IDENTITY rotation on `Mandible` (only a 0.984 scale). What is
// left is the live bone: the female's puts `Mandible` 10.285 degrees away from the value the male uses.
//
// So this renders the same head three ways and lets the pixels decide:
//   male, as built                     -> the control; a closed mouth is what "correct" looks like
//   female, as built                   -> if this is open, reproduce the report
//   female, jaw forced to the male's   -> if the mouth CLOSES, the bone is the whole cause
//
// Forcing the rotation is undoable in one line (the avatar is a throwaway), which is why it is the right
// experiment: it changes exactly one number and nothing else.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeJawRender.cs --entry ProbeJawRender.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeJawRender
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before jaw render");

        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== jaw render test ===\n");

        var maleJawRotation = BuildAndCapture(generator, "HumanMale", "jaw-male-asbuilt.png", false, log);
        BuildAndCapture(generator, "HumanFemale", "jaw-female-asbuilt.png", false, log);
        BuildAndCapture(generator, "HumanFemale", "jaw-female-tpose-jaw.png", true, log);

        log.AppendLine();
        log.AppendLine("male Mandible.localRotation = " + maleJawRotation);

        SceneDirtiness.ClearForTests("after jaw render");
        return log.ToString();
    }

    /// <summary>
    ///     Builds a bare avatar and renders its HEAD close up. Returns the jaw's local rotation as built,
    ///     so the forced value can be compared with the one that produced the closed mouth.
    /// </summary>
    private static string BuildAndCapture(UMAGeneratorBuiltin generator, string race, string fileName,
        bool forceTposeJaw, StringBuilder log)
    {
        var root = new GameObject("~JawRender");
        string jawAsBuilt = "(not found)";

        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, race + fileName, race,
                new List<UMAWardrobeRecipe>(), generator, null, false);
            if (avatar == null)
            {
                log.AppendLine(race + ": build failed");
                return jawAsBuilt;
            }

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            Transform jaw = null;
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name == "Head") head = transforms[i];
                if (transforms[i].name == "Mandible") jaw = transforms[i];
            }

            if (head == null)
            {
                log.AppendLine(race + ": no Head bone");
                return jawAsBuilt;
            }

            if (jaw != null)
            {
                jawAsBuilt = jaw.localRotation.eulerAngles.ToString("F3");

                // THE ONE VARIABLE. 300.37 is the value every male T-pose and every female T-pose stores for
                // Mandible, and it is what the male avatar actually ends up with.
                if (forceTposeJaw)
                {
                    jaw.localRotation = Quaternion.Euler(0f, 300.37f, 180f);
                    log.AppendLine("  forced Mandible to the T-pose value (0, 300.37, 180)");
                }
            }

            var focus = head.position + new Vector3(0f, 0.06f, 0.04f);
            Capture(focus, 0.15f, fileName, log);
            log.AppendLine(race + (forceTposeJaw ? " [jaw forced]" : "") + ": jaw=" + jawAsBuilt
                           + " -> " + fileName);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        return jawAsBuilt;
    }

    /// <summary>
    ///     Which garment opens the mouth? The bare avatars render with a CLOSED mouth for both races, so the
    ///     cause is in the outfit, and the hat is the only item weighted to face bones (20 groups: brows,
    ///     lids, nose, cheeks, ears). This renders the head with the whole outfit, with the hat alone, and
    ///     with everything EXCEPT the hat - one variable at a time.
    /// </summary>
    public static string RunOutfitTest()
    {
        SceneDirtiness.ClearForTests("before outfit jaw test");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== which garment opens the jaw ===\n");

        var hat = Load("Helmet", "Camo_Hat_F");
        var shirt = Load("Chest", "White_Shirt_F");
        var pants = Load("Legs", "Camo_Pants_F");
        var boots = Load("Feet", "Camo_Boots_F");
        var pack = Load("Cape", "Backpack_F");

        BuildSet(generator, "bare", new UMAWardrobeRecipe[0], "jaw-outfit-bare.png", log);
        BuildSet(generator, "all five", new[] { shirt, pants, boots, hat, pack },
            "jaw-outfit-all.png", log);
        BuildSet(generator, "hat only", new[] { hat }, "jaw-outfit-hat-only.png", log);
        BuildSet(generator, "all but the hat", new[] { shirt, pants, boots, pack },
            "jaw-outfit-no-hat.png", log);

        SceneDirtiness.ClearForTests("after outfit jaw test");
        return log.ToString();
    }

    private static UMAWardrobeRecipe Load(string slot, string item)
    {
        var folder = "Assets/01_Game/03_Characters/Clothing/" + slot + "/" + item;
        var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe", new[] { folder });
        return guids.Length == 0
            ? null
            : AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(AssetDatabase.GUIDToAssetPath(guids[0]));
    }

    private static void BuildSet(UMAGeneratorBuiltin generator, string label,
        UMAWardrobeRecipe[] recipes, string fileName, StringBuilder log)
    {
        var root = new GameObject("~JawOutfit");

        try
        {
            var worn = new List<UMAWardrobeRecipe>();
            for (var i = 0; i < recipes.Length; i++)
                if (recipes[i] != null) worn.Add(recipes[i]);

            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, fileName, "HumanFemale", worn,
                generator, null, false);
            if (avatar == null)
            {
                log.AppendLine(label + ": build failed");
                return;
            }

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            Transform jaw = null;
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name == "Head") head = transforms[i];
                if (transforms[i].name == "Mandible") jaw = transforms[i];
            }

            if (head == null)
            {
                log.AppendLine(label + ": no Head bone");
                return;
            }

            log.AppendLine(label.PadRight(18) + " worn=" + worn.Count
                           + " jaw=" + (jaw != null ? jaw.localRotation.eulerAngles.ToString("F3") : "(none)"));
            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.15f, fileName, log);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    ///     The decisive test, on the head the outfit render actually uses.
    ///
    ///     A THROWAWAY BUILD GOES FIRST. The first avatar created in a probe call renders with a different
    ///     (broad-jawed) head than one created after another avatar, which is why isolated builds disagreed
    ///     with the outfit render about whether the mouth was open at all. Discarding a build first puts the
    ///     female in the same position it occupies in `ShowBothOutfits` (second), so the comparison is against
    ///     the right mesh.
    ///
    ///     Then the jaw is moved to the MALE value - the value every race T-pose stores - and nothing else
    ///     changes. If the mouth closes, the jaw rotation is the whole cause and the fix is one number.
    /// </summary>
    public static string RunJawFix()
    {
        SceneDirtiness.ClearForTests("before jaw fix test");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== jaw fix test ===\n");

        // Discard one build so the female lands second, as it does in the outfit render.
        DiscardBuild(generator, "HumanMale");
        log.AppendLine("(discarded a throwaway build so the female is the second avatar, as in the outfit render)");

        CaptureWearing(generator, "HumanFemale", "jaw-fix-female-asbuilt.png", null, log);
        CaptureWearing(generator, "HumanFemale", "jaw-fix-female-malejaw.png",
            Quaternion.Euler(0f, 300.37f, 180f), log);

        SceneDirtiness.ClearForTests("after jaw fix test");
        return log.ToString();
    }

    private static void DiscardBuild(UMAGeneratorBuiltin generator, string race)
    {
        var root = new GameObject("~JawDiscard");
        try
        {
            UmaDressedAvatar.BuildOutfit(root.transform, "discard", race,
                new List<UMAWardrobeRecipe>(), generator, null, false);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void CaptureWearing(UMAGeneratorBuiltin generator, string race, string fileName,
        Quaternion? jawOverride, StringBuilder log)
    {
        var hat = Load("Helmet", "Camo_Hat_F");
        var shirt = Load("Chest", "White_Shirt_F");
        var pants = Load("Legs", "Camo_Pants_F");
        var boots = Load("Feet", "Camo_Boots_F");
        var pack = Load("Cape", "Backpack_F");

        var worn = new List<UMAWardrobeRecipe>();
        if (shirt != null) worn.Add(shirt);
        if (pants != null) worn.Add(pants);
        if (boots != null) worn.Add(boots);
        if (hat != null) worn.Add(hat);
        if (pack != null) worn.Add(pack);

        var root = new GameObject("~JawFix");
        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, fileName, race, worn, generator,
                null, false);
            if (avatar == null)
            {
                log.AppendLine(fileName + ": build failed");
                return;
            }

            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            Transform jaw = null;
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name == "Head") head = transforms[i];
                if (transforms[i].name == "Mandible") jaw = transforms[i];
            }

            if (head == null)
            {
                log.AppendLine(fileName + ": no Head bone");
                return;
            }

            var asBuilt = jaw != null ? jaw.localRotation.eulerAngles.ToString("F3") : "(none)";

            if (jawOverride.HasValue && jaw != null)
            {
                jaw.localRotation = jawOverride.Value;
                log.AppendLine("  jaw forced to " + jawOverride.Value.eulerAngles.ToString("F3"));
            }

            var after = jaw != null ? jaw.localRotation.eulerAngles.ToString("F3") : "(none)";
            log.AppendLine(fileName + ": asBuilt=" + asBuilt + " captured=" + after);
            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, fileName, log);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    ///     Can the jaw be corrected at build time?
    ///
    ///     A post-build bone change does nothing - measured, the forced-jaw render was byte-identical to the
    ///     as-built one - because UMA BAKES the skinned mesh at generation. So the correction has to be in
    ///     place before the bake, or the mesh has to be regenerated afterwards. This tests the second route
    ///     on an avatar that is already built: set the jaw to the value every race T-pose stores and call the
    ///     generator again.
    ///
    ///     If the mouth closes, the fix is a build-time jaw correction rather than an edit to UMA's shipped
    ///     race content.
    /// </summary>
    public static string RunRegenerateJaw()
    {
        SceneDirtiness.ClearForTests("before jaw regenerate test");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== jaw corrected before regeneration ===\n");

        var hat = Load("Helmet", "Camo_Hat_F");
        var shirt = Load("Chest", "White_Shirt_F");
        var worn = new List<UMAWardrobeRecipe>();
        if (shirt != null) worn.Add(shirt);
        if (hat != null) worn.Add(hat);

        var root = new GameObject("~JawRegen");
        try
        {
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, "regen", "HumanFemale", worn,
                generator, null, false);
            if (avatar == null)
                return log.AppendLine("build failed").ToString();

            var dca = avatar.GetComponent<DynamicCharacterAvatar>();
            var transforms = avatar.GetComponentsInChildren<Transform>(true);
            Transform head = null;
            Transform jaw = null;
            for (var i = 0; i < transforms.Length; i++)
            {
                if (transforms[i].name == "Head") head = transforms[i];
                if (transforms[i].name == "Mandible") jaw = transforms[i];
            }

            if (head == null || jaw == null || dca == null || dca.umaData == null)
                return log.AppendLine("missing head/jaw/data").ToString();

            log.AppendLine("as built      jaw=" + jaw.localRotation.eulerAngles.ToString("F3"));
            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "jaw-regen-before.png", log);

            // Correct the jaw FIRST, then rebuild the mesh so the bake picks the correction up.
            jaw.localRotation = Quaternion.Euler(0f, 300.37f, 180f);
            generator.GenerateSingleUMA(dca.umaData, false);

            // Generation rebuilds the hierarchy's data, so the bone is re-read rather than trusted.
            var after = avatar.GetComponentsInChildren<Transform>(true);
            Transform jawAfter = null;
            for (var i = 0; i < after.Length; i++)
                if (after[i].name == "Mandible") jawAfter = after[i];

            log.AppendLine("after regenerate jaw="
                           + (jawAfter != null ? jawAfter.localRotation.eulerAngles.ToString("F3") : "(gone)"));
            Capture(head.position + new Vector3(0f, 0.06f, 0.04f), 0.16f, "jaw-regen-after.png", log);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }

        SceneDirtiness.ClearForTests("after jaw regenerate test");
        return log.ToString();
    }

    private static void Capture(Vector3 centre, float orthoSize, string fileName, StringBuilder log)
    {
        var cameraObject = new GameObject("~JawCam");
        var target = new RenderTexture(600, 600, 24, RenderTextureFormat.ARGB32);
        var previousActive = RenderTexture.active;
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = orthoSize;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.13f, 0.14f, 1f);
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 20f;

            // MATCH ShowBothOutfits EXACTLY - same 6 m offset, same clip planes, same ortho size - so a
            // difference between two captures can only come from the avatar and never from the harness.
            var rotation = Quaternion.Euler(2f, 180f, 0f);
            camera.transform.rotation = rotation;
            camera.transform.position = centre - rotation * Vector3.forward * 6f;

            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;

            var texture = new Texture2D(600, 600, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0f, 0f, 600, 600), 0, 0);
            texture.Apply();

            var projectRoot = System.IO.Path.GetDirectoryName(Application.dataPath);
            var absolute = System.IO.Path.Combine(projectRoot ?? ".",
                ("artifacts/uma-export/" + fileName).Replace('/', System.IO.Path.DirectorySeparatorChar));
            System.IO.File.WriteAllBytes(absolute, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
        }
        finally
        {
            RenderTexture.active = previousActive;
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }
    }
}
