using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
///     Lists every root object in the open scene with its children and their world bounds. Used to read a
///     hand-placed reference next to the placer's output, so the two can be compared numerically instead of
///     by eye.
/// </summary>
public static class DiagSceneContents
{
    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var scene = SceneManager.GetActiveScene();
        sb.AppendLine($"scene '{scene.name}' path='{scene.path}' roots={scene.rootCount}");
        sb.AppendLine();

        foreach (var root in scene.GetRootGameObjects())
        {
            sb.AppendLine($"ROOT {root.name}  pos={F(root.transform.position)} " +
                          $"rot={F(root.transform.rotation.eulerAngles)}");

            // The furniture is the point of this dump, so go straight to it rather than walking the
            // building's whole hierarchy.
            DumpRoomLayouts(root.transform, sb);
            sb.AppendLine();
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Prints every placed prop under RoomLayouts, by room, with its world bounds.</summary>
    private static void DumpRoomLayouts(Transform root, StringBuilder sb)
    {
        var layouts = root.Find("RoomLayouts");
        if (layouts == null)
        {
            sb.AppendLine("  (no RoomLayouts)");
            return;
        }

        sb.AppendLine($"  RoomLayouts children: {layouts.childCount}");
        foreach (Transform typeFolder in layouts)
        {
            sb.AppendLine($"    TYPE {typeFolder.name} ({typeFolder.childCount} room folder(s))");
            foreach (Transform roomFolder in typeFolder)
            {
                sb.AppendLine($"      ROOM {roomFolder.name}  localPos={F(roomFolder.localPosition)} " +
                              $"worldPos={F(roomFolder.position)} children={roomFolder.childCount}");

                foreach (Transform prop in roomFolder)
                {
                    var rs = prop.GetComponentsInChildren<Renderer>(true);
                    if (rs.Length == 0)
                    {
                        sb.AppendLine($"        {prop.name,-20} (no renderers)");
                        continue;
                    }

                    var b = rs[0].bounds;
                    for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

                    // Room-local, which is the frame the placer reasons in.
                    var local = prop.position - roomFolder.position;
                    sb.AppendLine($"        {prop.name,-20} " +
                                  $"roomLocalPivot=({local.x:F3},{local.y:F3},{local.z:F3}) " +
                                  $"yaw={prop.rotation.eulerAngles.y,6:F1}  " +
                                  $"x=[{b.min.x:F3}..{b.max.x:F3}] " +
                                  $"y=[{b.min.y:F3}..{b.max.y:F3}] " +
                                  $"z=[{b.min.z:F3}..{b.max.z:F3}]");
                }
            }
        }
    }

    private static void Dump(Transform t, StringBuilder sb, int depth, int maxDepth)
    {
        var rs = t.GetComponentsInChildren<Renderer>(false);
        var line = new StringBuilder();
        line.Append(new string(' ', depth * 2)).Append("- ").Append(t.name);

        if (rs.Length > 0)
        {
            var b = rs[0].bounds;
            for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            line.Append($"   x=[{b.min.x:F2}..{b.max.x:F2}] y=[{b.min.y:F2}..{b.max.y:F2}] " +
                        $"z=[{b.min.z:F2}..{b.max.z:F2}]");
        }

        sb.AppendLine(line.ToString());

        if (depth >= maxDepth)
            return;

        foreach (Transform c in t)
            Dump(c, sb, depth + 1, maxDepth);
    }

    private static string F(Vector3 v) => $"({v.x:F2},{v.y:F2},{v.z:F2})";
}
