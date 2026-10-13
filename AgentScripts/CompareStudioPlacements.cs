using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
///     Compares the props inside EVERY root object in the open scene, one block per root.
/// </summary>
/// <remarks>
///     This exists because three copies of the same building were sitting at the origin at once, so props
///     that looked like "on top of each other" and "facing the wrong way" could belong to ANY of them. A
///     per-root block says which copy a prop is in, and the overlap list says which copy is at fault —
///     reading the scene as a whole cannot, because the copies occupy the same space.
/// </remarks>
public static class CompareStudioPlacements
{
    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var scene = SceneManager.GetActiveScene();
        sb.AppendLine($"SCENE '{scene.name}'  roots={scene.rootCount}");
        sb.AppendLine();

        foreach (var root in scene.GetRootGameObjects())
        {
            sb.AppendLine($"=== {root.name}  (pos={root.transform.position}) ===");
            AppendProps(sb, root.transform);
            sb.AppendLine();
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>The first descendant whose name contains a token, e.g. the Drawer on a vanity.</summary>
    private static Transform FindPart(Transform root, string token)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t != root && t.name.IndexOf(token, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return t;

        return null;
    }

    private static void AppendProps(StringBuilder sb, Transform root)
    {
        var layouts = root.Find("RoomLayouts");
        if (layouts == null)
        {
            sb.AppendLine("  no RoomLayouts under this root (nothing placed by the tool)");
            return;
        }

        var props = new List<(string Name, Bounds Box, float Yaw)>(16);

        foreach (Transform roomType in layouts)
        foreach (Transform room in roomType)
        {
            sb.AppendLine($"  {roomType.name}/{room.name}");

            foreach (Transform child in room)
            {
                var renderers = child.GetComponentsInChildren<Renderer>(true);
                if (renderers.Length == 0)
                    continue;

                var bounds = renderers[0].bounds;
                for (var i = 1; i < renderers.Length; i++)
                    bounds.Encapsulate(renderers[i].bounds);

                var yaw = child.rotation.eulerAngles.y;
                props.Add((child.name, bounds, yaw));

                sb.AppendLine($"    {child.name,-22} yaw={yaw,4:F0}  pivot={child.position}  " +
                              $"x=[{bounds.min.x,6:F2}..{bounds.max.x,6:F2}]  " +
                              $"z=[{bounds.min.z,6:F2}..{bounds.max.z,6:F2}]  " +
                              $"y=[{bounds.min.y,5:F2}..{bounds.max.y,5:F2}]");

                // THE FRONT IS ONLY VISIBLE ON AN ASYMMETRIC PART. A vanity's bounds are nearly symmetric
                // front-to-back (depth -0.251..0.231), so its yaw cannot be judged from its box — but its
                // DRAWER sits on the front face, and a toilet's SEAT sits on the bowl. The offset of that
                // part from the pivot is therefore the prop's facing direction, measured rather than assumed.
                var part = FindPart(child, "Drawer") ?? FindPart(child, "Seat");
                if (part != null)
                {
                    var offset = part.position - child.position;
                    sb.AppendLine($"      {part.name,-20} sits {offset.magnitude:F3} m from the pivot at " +
                                  $"({offset.x,6:F3},{offset.y,6:F3},{offset.z,6:F3})");
                }
            }
        }

        if (props.Count == 0)
        {
            sb.AppendLine("  no props placed");
            return;
        }

        var clashes = 0;
        for (var i = 0; i < props.Count; i++)
        for (var j = i + 1; j < props.Count; j++)
        {
            var a = props[i].Box;
            var b = props[j].Box;
            var w = Mathf.Min(a.max.x, b.max.x) - Mathf.Max(a.min.x, b.min.x);
            var d = Mathf.Min(a.max.z, b.max.z) - Mathf.Max(a.min.z, b.min.z);
            var h = Mathf.Min(a.max.y, b.max.y) - Mathf.Max(a.min.y, b.min.y);
            if (w <= 0f || d <= 0f || h <= 0f)
                continue;

            clashes++;
            sb.AppendLine($"    !! {props[i].Name} and {props[j].Name} share {w:F3} x {d:F3} x {h:F3} m");
        }

        sb.AppendLine(clashes == 0 ? "  overlaps: none" : $"  overlaps: {clashes}");
    }
}
