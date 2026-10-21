// InventoryClothing.cs
// List every UMAWardrobeRecipe in the project, by folder and wardrobe slot.
//
// WHY BEFORE WIRING ANYTHING UP. "All the example clothes" could be a handful of UMA contrib garments or
// a hundred stock recipes, and the difference decides whether a one-avatar-per-item lineup is a screenshot
// or a multi-minute UMA generation. Counting first is cheaper than building it and finding out.
//
// Run:
//   unity command run_script --file AgentScripts/InventoryClothing.cs --entry InventoryClothing.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;

public static class InventoryClothing
{
    public static string Run()
    {
        var guids = AssetDatabase.FindAssets("t:UMAWardrobeRecipe");
        var byFolder = new Dictionary<string, int>();
        var bySlot = new Dictionary<string, int>();
        var mine = new List<string>();
        var stock = 0;

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
            if (recipe == null)
                continue;

            var folder = System.IO.Path.GetDirectoryName(path) ?? "";
            var top = folder.StartsWith("Assets/01_Game") ? "01_Game (ours)" : TopOf(folder);
            byFolder.TryGetValue(top, out var c);
            byFolder[top] = c + 1;

            var slot = string.IsNullOrEmpty(recipe.wardrobeSlot) ? "<none>" : recipe.wardrobeSlot;
            bySlot.TryGetValue(slot, out var s);
            bySlot[slot] = s + 1;

            if (folder.StartsWith("Assets/01_Game"))
                mine.Add(slot + "  " + recipe.name);
            else
                stock++;
        }

        var report = new StringBuilder();
        report.AppendLine("total wardrobe recipes=" + guids.Length + "  ours=" + mine.Count + "  other=" + stock);
        report.AppendLine();
        report.AppendLine("-- by top folder --");
        foreach (var pair in byFolder)
            report.AppendLine("   " + pair.Key + " = " + pair.Value);
        report.AppendLine("-- by wardrobe slot --");
        foreach (var pair in bySlot)
            report.AppendLine("   " + pair.Key + " = " + pair.Value);
        report.AppendLine("-- ours --");
        mine.Sort();
        for (var i = 0; i < mine.Count; i++)
            report.AppendLine("   " + mine[i]);

        return report.ToString();
    }

    private static string TopOf(string folder)
    {
        var parts = folder.Split('/');
        return parts.Length > 2 ? parts[2] : folder;
    }
}
