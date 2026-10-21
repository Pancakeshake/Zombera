// ProbeRecipeHides.cs
// Report exactly what each hoodie/shirt recipe hides, and with which material it renders.
//
// WHY. The CONTROL experiment showed the chest patches are not caused by the Blender export: UMA's own hoodie
// mesh, pushed through the item pipeline, has the same patches at byte-for-byte the same worn bounds as the
// stock hoodie (0.633 x 2.037 x 0.872 vs 0.634 x 2.037 x 0.872). So the difference between a clean render and a
// patched one is in the RECIPE, not the mesh. Two candidates, and they are separable:
//
//   * HIDES - UMA hides the body region a garment covers, so an intersecting body is simply not drawn. A recipe
//     with no hides leaves the bare torso inside the garment and it shows through wherever it pokes out.
//   * MATERIAL - ours is a generated 4x4 white albedo, the stock one is a 1024x1024 texture. A different
//     shader/render state could blend the garment away in places.
//
// This prints the hide lists and the renderer's material so the two can be told apart before anything is changed.
//
// Read-only.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeRecipeHides.cs --entry ProbeRecipeHides.Run --project-path A:\Zombera

using System.Linq;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;

public static class ProbeRecipeHides
{
    private static readonly string[] Recipes =
    {
        "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_Control/UMA_MaleHoodie_Control/MaleHoodie_Control_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset"
    };

    public static string Run()
    {
        var report = new StringBuilder();

        foreach (var path in Recipes)
        {
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
            report.AppendLine("=== " + recipeName(path) + " ===");
            if (recipe == null)
            {
                report.AppendLine("  MISSING");
                continue;
            }

            report.AppendLine("  wardrobeSlot=" + recipe.wardrobeSlot
                              + " compatibleRaces=" + (recipe.compatibleRaces != null
                                  ? string.Join(",", recipe.compatibleRaces)
                                  : "<null>")
                              + " suppressWardrobeSlots=" + (recipe.suppressWardrobeSlots != null
                                  ? string.Join(",", recipe.suppressWardrobeSlots)
                                  : "<null>"));

            if (recipe.Hides == null || recipe.Hides.Count == 0)
            {
                report.AppendLine("  Hides = EMPTY (nothing is hidden)");
            }
            else
            {
                report.AppendLine("  Hides = " + recipe.Hides.Count + " slot(s): "
                                  + string.Join(", ", recipe.Hides));
            }

            report.AppendLine();
        }

        return report.ToString();
    }

    private static string recipeName(string path)
    {
        var cut = path.LastIndexOf('/');
        return cut >= 0 ? path.Substring(cut + 1) : path;
    }
}
