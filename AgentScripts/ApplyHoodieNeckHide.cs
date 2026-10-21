// ApplyHoodieNeckHide.cs
// Copy the mesh-hide that UMA's stock MaleHoodie recipe carries onto the round-tripped and control hoodie items.
//
// WHY. A full-depth recipe diff against UMA's stock hoodie found exactly one substantive difference: the stock
// recipe carries `MeshHideAssets = 1` and `HideTags = 1`, while every recipe this pipeline produces carries
// neither. `Hides` - the field that looked like the obvious candidate - is EMPTY on BOTH, which is what made the
// first two explanations wrong.
//
// The measured evidence that this matters: the stock recipe's merged avatar has 9172 vertices and ours has 9930,
// and 9930 - 3594 (garment) = 6336 = exactly the bare body, whereas 9172 - 3594 = 5578. So the stock recipe
// removes ~758 body vertices, and a MeshHide asset is what does that. That is why the body shows through our
// garments in the chest patches and not in UMA's: UMA is not drawing that piece of body at all.
//
// The asset is the same garment, so the same hide is the correct one - this is a passthrough, not a guess.
//
// Run:
//   unity command run_script --file AgentScripts/ApplyHoodieNeckHide.cs --entry ApplyHoodieNeckHide.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;

public static class ApplyHoodieNeckHide
{
    private const string StockRecipe = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset";

    private static readonly string[] Targets =
    {
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_Control/UMA_MaleHoodie_Control/MaleHoodie_Control_Recipe.asset",
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_Recipe.asset"
    };

    public static string Run()
    {
        var report = new StringBuilder();

        var stock = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(StockRecipe);
        if (stock == null)
        {
            return report.AppendLine("refused: missing " + StockRecipe).ToString();
        }

        var hides = stock.MeshHideAssets;
        var tags = stock.HideTags;
        report.AppendLine("stock carries MeshHideAssets=" + (hides != null ? hides.Count : -1)
                          + " HideTags=" + (tags != null ? tags.Count : -1));
        if (hides != null)
        {
            foreach (var hide in hides)
            {
                report.AppendLine("  hide asset: " + (hide != null ? hide.name : "<null>")
                                  + " [" + (hide != null ? hide.GetType().Name : "?") + "]");
            }
        }

        if (tags != null)
        {
            report.AppendLine("  hide tags: " + string.Join(", ", tags));
        }

        foreach (var path in Targets)
        {
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
            if (recipe == null)
            {
                report.AppendLine("MISSING " + path);
                continue;
            }

            recipe.MeshHideAssets = hides != null ? new List<MeshHideAsset>(hides) : new List<MeshHideAsset>();
            recipe.HideTags = tags != null ? new List<string>(tags) : new List<string>();
            EditorUtility.SetDirty(recipe);
            report.AppendLine("applied to " + path);
        }

        AssetDatabase.SaveAssets();
        foreach (var path in Targets)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        report.AppendLine("saved");
        return report.ToString();
    }
}
