// Read-only: walks the saved 3x3 prefab and prints every Arch_*/IntWall_* piece with its full
// ancestor chain and both local and world position. Answers "is the 1.5 offset a parent transform,
// or the piece's own localPosition?" without touching the generator.
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class ProbeArchParent
{
    public static string Run()
    {
        const string path =
            "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/3x3/Residential_1_Bedroom_3x3.prefab";

        var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (root == null) return "FAILED to load " + path;

        var sb = new StringBuilder();
        sb.Append("root=").Append(root.name)
          .Append(" rootLocal=").Append(root.transform.localPosition.ToString("F3")).Append('\n');

        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Arch") && !t.name.StartsWith("IntWall")) continue;

            var chain = new List<string>();
            for (var q = t; q != null && q != root.transform; q = q.parent) chain.Insert(0, q.name);

            sb.Append(t.name)
              .Append("  parent=").Append(t.parent != null ? t.parent.name : "null")
              .Append("  local=").Append(t.localPosition.ToString("F3"))
              .Append("  world=").Append(t.position.ToString("F3"))
              .Append("  depth=").Append(chain.Count)
              .Append("  path=").Append(string.Join("/", chain))
              .Append('\n');
        }

        // The container that actually hosts them, so its own transform is visible.
        var wallsRoot = root.transform.Find("Walls");
        if (wallsRoot != null)
        {
            sb.Append("\nWalls root: local=").Append(wallsRoot.localPosition.ToString("F3"))
              .Append(" world=").Append(wallsRoot.position.ToString("F3")).Append('\n');
            for (var i = 0; i < wallsRoot.childCount; i++)
            {
                var c = wallsRoot.GetChild(i);
                sb.Append("  child[").Append(i).Append("] ").Append(c.name)
                  .Append(" local=").Append(c.localPosition.ToString("F3"))
                  .Append(" children=").Append(c.childCount).Append('\n');
            }
        }

        return sb.ToString();
    }
}
