using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class CornerGeom2
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset");
        if (palette == null) return "palette not found";

        foreach (var e in palette.entries)
        {
            var name = e.prefabName;
            if (name == null || name.IndexOf("Corner", System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            var go = RoomPropPlacementTool.ResolveProp(palette, e.prefabName, e.guid);
            if (go == null) { sb.AppendLine($"{name}: could not resolve"); continue; }

            var box = new Bounds();
            var any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { box = r.bounds; any = true; }
                else box.Encapsulate(r.bounds);
            }

            sb.AppendLine($"=== {name}");
            sb.AppendLine($"    x {box.min.x:F4}..{box.max.x:F4} (w {box.size.x:F4})  " +
                          $"z {box.min.z:F4}..{box.max.z:F4} (d {box.size.z:F4})  y {box.min.y:F4}..{box.max.y:F4}");
            var found = 0;
            foreach (var c in go.GetComponentsInChildren<Transform>(true))
            {
                if (c.name.IndexOf("Socket", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                found++;
                var d = c.position - go.transform.position;
                sb.AppendLine($"      {c.name,-30} local ({d.x:F4}, {d.y:F4}, {d.z:F4})");
            }
            if (found == 0) sb.AppendLine("      (NO sockets)");
            Object.DestroyImmediate(go);
        }
        return sb.ToString();
    }
}
