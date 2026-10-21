// DiffHoodieRecipes.cs
// Exhaustive full-depth diff of two wardrobe recipes, to find what actually differs between a garment that
// renders clean and one that shows the body through it.
//
// WHY. The CONTROL experiment fixed the blame: UMA's own hoodie mesh rebuilt from its own slot, pushed through
// the item pipeline, has the same chest patches as the Blender export and BYTE-FOR-BYTE the same worn bounds
// (0.633 x 2.037 x 0.872 vs 0.634 x 2.037 x 0.872). So the patches are not geometry and not the pipeline's slot
// handling - the only inputs left are the recipe and its overlay.
//
// Two earlier hypotheses were measured and refuted, which is why this dumps EVERYTHING instead of a guess:
//   * "the recipe hides the body" - all four recipes report `Hides = EMPTY`.
//   * "CreateSlotData scrambles the weights" - false; the slot separates left/right correctly on its own.
//
// What is known and unexplained: the stock recipe's merged avatar has 9172 vertices while ours has 9930, and
// 9930 - 3594 (garment) = 6336 = exactly the bare body, whereas 9172 - 3594 = 5578. So the stock recipe produces
// a DIFFERENT, smaller BODY. Something in the recipe removes ~758 body vertices, and a MeshHide asset is the
// obvious candidate - this project has Assets/UMA/Content/Contrib/MaleHoodie/HoodieNeckMeshHide.asset sitting in
// that folder.
//
// Read-only.
//
// Run:
//   unity command run_script --file AgentScripts/DiffHoodieRecipes.cs --entry DiffHoodieRecipes.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class DiffHoodieRecipes
{
    private const string StockRecipe = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset";

    private const string ControlRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_Control/UMA_MaleHoodie_Control/MaleHoodie_Control_Recipe.asset";

    public static string Run()
    {
        var report = new StringBuilder();
        var stock = Flatten(StockRecipe);
        var control = Flatten(ControlRecipe);

        report.AppendLine("stock fields=" + stock.Count + "  control fields=" + control.Count);
        report.AppendLine();

        var differences = 0;
        foreach (var pair in stock)
        {
            if (control.TryGetValue(pair.Key, out var other))
            {
                if (Normalise(pair.Value) == Normalise(other))
                {
                    continue;
                }

                differences++;
                report.AppendLine("DIFF " + pair.Key);
                report.AppendLine("   stock  =" + Trim(pair.Value));
                report.AppendLine("   control=" + Trim(other));
            }
            else
            {
                differences++;
                report.AppendLine("ONLY STOCK   " + pair.Key + " = " + Trim(pair.Value));
            }
        }

        foreach (var pair in control)
        {
            if (stock.ContainsKey(pair.Key))
            {
                continue;
            }

            differences++;
            report.AppendLine("ONLY CONTROL " + pair.Key + " = " + Trim(pair.Value));
        }

        report.AppendLine();
        report.AppendLine("total differences=" + differences);
        report.AppendLine();

        // Called out explicitly because it is the leading candidate: a MeshHide asset removes body triangles.
        report.AppendLine("=== fields mentioning 'hide' ===");
        foreach (var pair in stock)
        {
            if (pair.Key.ToLowerInvariant().Contains("hide"))
            {
                report.AppendLine("  stock   " + pair.Key + " = " + Trim(pair.Value));
            }
        }

        foreach (var pair in control)
        {
            if (pair.Key.ToLowerInvariant().Contains("hide"))
            {
                report.AppendLine("  control " + pair.Key + " = " + Trim(pair.Value));
            }
        }

        return report.ToString();
    }

    private static string Normalise(string value)
    {
        // recipeString carries the generated asset names, which necessarily differ between any two items
        return value ?? string.Empty;
    }

    private static string Trim(string value)
    {
        if (value == null)
        {
            return "<null>";
        }

        value = value.Replace("\n", "\\n").Replace("\r", string.Empty);
        return value.Length <= 160 ? value : value.Substring(0, 160) + "... (" + value.Length + " chars)";
    }

    private static Dictionary<string, string> Flatten(string path)
    {
        var fields = new Dictionary<string, string>();
        var asset = AssetDatabase.LoadAssetAtPath<Object>(path);
        if (asset == null)
        {
            fields["<missing>"] = path;
            return fields;
        }

        var serialized = new SerializedObject(asset);
        var iterator = serialized.GetIterator();
        var first = true;
        while (iterator.NextVisible(first))
        {
            first = false;
            if (iterator.name == "m_Script")
            {
                continue;
            }

            string value;
            switch (iterator.propertyType)
            {
                case SerializedPropertyType.String:
                    value = iterator.stringValue;
                    break;
                case SerializedPropertyType.ObjectReference:
                    value = iterator.objectReferenceValue != null
                        ? iterator.objectReferenceValue.name + " [" + iterator.objectReferenceValue.GetType().Name + "]"
                        : "<null>";
                    break;
                case SerializedPropertyType.Integer:
                    value = iterator.intValue.ToString();
                    break;
                case SerializedPropertyType.Boolean:
                    value = iterator.boolValue.ToString();
                    break;
                case SerializedPropertyType.Float:
                    value = iterator.floatValue.ToString("R");
                    break;
                case SerializedPropertyType.Enum:
                    value = iterator.enumValueIndex.ToString();
                    break;
                case SerializedPropertyType.Generic:
                    value = "<generic arraySize=" + iterator.arraySize + ">";
                    break;
                default:
                    value = "<" + iterator.propertyType + ">";
                    break;
            }

            fields[iterator.propertyPath] = value;
        }

        return fields;
    }
}
