using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class CornerGeom
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var seen = new HashSet<string>();
        foreach (var t in GameObject.FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            var n = t.name;
            if (n.IndexOf("Corner", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (!seen.Add(n)) continue;

            var box = new Bounds();
            var any = false;
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { box = r.bounds; any = true; }
                else box.Encapsulate(r.bounds);
            }
            if (!any) continue;

            sb.AppendLine($"=== {n}  origin {t.position.ToString("F3")} rotY {t.eulerAngles.y:F1}");
            sb.AppendLine($"    bounds x {box.min.x:F4}..{box.max.x:F4} (w {box.size.x:F4})  " +
                          $"z {box.min.z:F4}..{box.max.z:F4} (d {box.size.z:F4})  y {box.min.y:F4}..{box.max.y:F4}");

            foreach (var c in t.GetComponentsInChildren<Transform>(true))
            {
                if (c.name.IndexOf("Socket", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                var d = c.position - t.position;
                sb.AppendLine($"      {c.name,-28} local ({d.x:F4}, {d.y:F4}, {d.z:F4})");
            }

            var sockets = 0;
            foreach (var c in t.GetComponentsInChildren<Transform>(true))
                if (c.name.IndexOf("Socket", System.StringComparison.OrdinalIgnoreCase) >= 0) sockets++;
            if (sockets == 0) sb.AppendLine("      (NO sockets)");
        }
        return sb.ToString();
    }
}
