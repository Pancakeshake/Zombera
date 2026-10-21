// ProbeHeadSlots.cs
// WHICH SLOTS does each build actually wear, and what is the jaw on each?
//
// The renders disagree in a way that cannot be a pose: a bare female and a dressed female report the SAME
// `Mandible` local rotation (eulerY 310.65), yet one renders with the lips together and the other with the
// mouth open. Two builds disagreeing about geometry while agreeing about bones means they are not wearing
// the same SLOTS - UMA composes a character out of `SlotDataAsset`s, and the head is one of them.
//
// So this prints the resolved slot list per build. `UMA_Human_Female_Face_Slot`, `Female_High_Face_Slot`,
// `UMA_Human_Female_Head_Head_Slot` and `UMA_Human_Female_Head_Mid_Slot` all exist in this project, so
// "which face" is a real choice the build makes and not an assumption.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeHeadSlots.cs --entry ProbeHeadSlots.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ProbeHeadSlots
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before head slot probe");
        if (SceneManager.GetActiveScene().name != "Clothes Fitting")
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in the open scene";

        var log = new StringBuilder("=== resolved slots per build ===\n");

        Build(log, generator, "female bare", "HumanFemale", new UMAWardrobeRecipe[0]);
        Build(log, generator, "female dressed", "HumanFemale", new[]
        {
            Load("Chest", "White_Shirt_F"),
            Load("Legs", "Camo_Pants_F"),
            Load("Feet", "Camo_Boots_F"),
            Load("Helmet", "Camo_Hat_F"),
            Load("Cape", "Backpack_F")
        });
        Build(log, generator, "male bare", "HumanMale", new UMAWardrobeRecipe[0]);

        SceneDirtiness.ClearForTests("after head slot probe");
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

    private static void Build(StringBuilder log, UMAGeneratorBuiltin generator, string label, string race,
        UMAWardrobeRecipe[] recipes)
    {
        var root = new GameObject("~SlotProbe");
        try
        {
            var worn = new List<UMAWardrobeRecipe>();
            for (var i = 0; i < recipes.Length; i++)
                if (recipes[i] != null) worn.Add(recipes[i]);

            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, label, race, worn, generator, null, false);
            if (avatar == null)
            {
                log.AppendLine(label + ": build failed");
                return;
            }

            var dca = avatar.GetComponent<DynamicCharacterAvatar>();
            var slots = dca != null && dca.umaData != null && dca.umaData.umaRecipe != null
                ? dca.umaData.umaRecipe.slotDataList
                : null;

            log.AppendLine();
            log.AppendLine(label + "  race=" + race + " worn=" + worn.Count
                           + " slots=" + (slots != null ? slots.Length : 0));

            if (slots == null)
                return;

            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i] == null || slots[i].asset == null)
                    continue;
                log.AppendLine("   [" + i.ToString().PadLeft(2) + "] " + slots[i].asset.slotName);
            }
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
