using System.Text;
using UnityEditor;

/// <summary>Read-only: the ItemDefinition GUID order PlayerSpawner's OnValidate uses, written one per line.</summary>
public static class I6Order
{
    public static string Run()
    {
        var guids = AssetDatabase.FindAssets("t:ItemDefinition");
        var text = new StringBuilder();
        foreach (var guid in guids) text.Append(guid).Append('\n');
        System.IO.File.WriteAllText(
            "A:/Zombera/.claude/worktrees/inventory-storage-487385/artifacts/inventory/slot/i6-findassets-order.txt", text.ToString());
        return "count=" + guids.Length;
    }
}
