// ShowAllClothingInScene.cs
// One avatar per wardrobe recipe in the project, laid out on a grid, so every garment we have is visible
// at once instead of one screenshot per item.
//
// WHY A GRID. A single row of 40 would be 56 m wide and unreadable in any screenshot; eight per row keeps
// each figure large enough to judge while still fitting the whole catalogue in a few frames.
//
// FILTERING. Only recipes compatible with the chosen race are built, because SetSlot refuses an
// incompatible recipe - and "refuses" here means returns false with no visible effect, which is the failure
// that made an earlier lineup render forty bare bodies.
//
// Run:
//   unity command run_script --file AgentScripts/ShowAllClothingInScene.cs --entry ShowAllClothingInScene.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ShowAllClothingInScene
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";
    private const string RootName = "~AllClothing";
    private const string Race = "HumanMale";
    /// <summary>
    ///     Fifteen across, then as many rows back as it takes, with 2 m between figures in BOTH directions.
    ///     A single row of forty would be 80 m wide and unreadable; 15 x 2 m rows keep every figure legible
    ///     while the whole catalogue still fits in a handful of shots.
    /// </summary>
    private const int PerRow = 15;
    private const float Spacing = 2f;
    private const int MaxAvatars = 60;

    /// <summary>Folders worth wiring up: UMA's own sample + contrib garments, plus everything we built.</summary>
    private static readonly string[] SearchFolders =
    {
        "Assets/UMA/Content/Example/HumanMale",
        "Assets/UMA/Content/Contrib",
        "Assets/01_Game/03_Characters/Clothing",
    };

    public static string Run()
    {
        SceneDirtiness.ClearForTests("before all-clothing preview");

        if (SceneManager.GetActiveScene().name != SceneName)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
            return "refused: no UMAGeneratorBuiltin in " + SceneName;

        var existing = GameObject.Find(RootName);
        if (existing != null)
            Object.DestroyImmediate(existing);

        var recipes = Collect();
        if (recipes.Count == 0)
            return "refused: no compatible recipes found";

        var root = new GameObject(RootName);
        root.transform.position = new Vector3(60f, 0f, 0f);

        var log = new StringBuilder();
        log.AppendLine("compatible recipes=" + recipes.Count
                       + (recipes.Count > MaxAvatars ? " (capped at " + MaxAvatars + ")" : string.Empty));

        var built = 0;
        var refused = 0;
        var shown = Mathf.Min(recipes.Count, MaxAvatars);

        for (var i = 0; i < shown; i++)
        {
            var recipe = recipes[i];
            var row = i / PerRow;
            var column = i % PerRow;

            // Row index is part of the NAME so a framing helper can select one row with a regex rather than
            // duplicating the layout maths outside this method.
            var label = "R" + (row + 1) + "_" + column.ToString("00") + "_" + recipe.name;
            var avatar = UmaDressedAvatar.BuildOutfit(root.transform, label, Race,
                new List<UMAWardrobeRecipe> { recipe }, generator);
            if (avatar == null)
            {
                refused++;
                continue;
            }

            avatar.transform.localPosition = new Vector3(column * Spacing, 0f, -row * Spacing);
            built++;
        }

        EditorSceneManager.MarkSceneDirty(root.scene);

        var rows = Mathf.CeilToInt(built / (float)PerRow);
        log.AppendLine("built=" + built + " failed=" + refused);
        log.AppendLine("layout: " + PerRow + " per row, " + rows + " row(s), " + Spacing + " m apart");
        log.AppendLine("root '" + RootName + "' at " + root.transform.position);
        log.AppendLine("scene marked dirty but NOT saved");

        var names = new StringBuilder();
        for (var i = 0; i < recipes.Count && i < shown; i++)
        {
            names.AppendLine("   R" + (i / PerRow + 1) + " [" + (i % PerRow).ToString("00") + "]  "
                             + recipes[i].name + "  [" + recipes[i].wardrobeSlot + "]");
        }

        return log.AppendLine("-- layout --").Append(names).ToString();
    }

    private static List<UMAWardrobeRecipe> Collect()
    {
        var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe", SearchFolders);
        var seen = new HashSet<string>();
        var result = new List<UMAWardrobeRecipe>();

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            if (!seen.Add(path))
                continue;

            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
            if (recipe == null)
                continue;
            if (string.IsNullOrEmpty(recipe.wardrobeSlot) || recipe.wardrobeSlot == "None")
                continue;

            var compatible = recipe.compatibleRaces == null || recipe.compatibleRaces.Count == 0;
            for (var r = 0; !compatible && r < recipe.compatibleRaces.Count; r++)
                compatible = recipe.compatibleRaces[r] == Race;

            if (compatible)
                result.Add(recipe);
        }

        result.Sort((a, b) =>
        {
            var slot = string.Compare(a.wardrobeSlot, b.wardrobeSlot, System.StringComparison.Ordinal);
            return slot != 0 ? slot : string.Compare(a.name, b.name, System.StringComparison.Ordinal);
        });
        return result;
    }
}
