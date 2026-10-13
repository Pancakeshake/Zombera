using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

/// <summary>
///     Reports what is actually in Prop Studio, and can return it to the state the tool's own flow leaves:
///     one staged building, nothing else.
/// </summary>
/// <remarks>
///     WHY THIS EXISTS. Diagnostic scripts staged buildings and instanced a REFERENCE_ layout into the
///     studio and never cleaned up, so extra objects accumulated in a scene that is supposed to hold one
///     staged building. `PropStudioScene` is the owner of that contract; this only reports and repairs it,
///     and it refuses to act unless Prop Studio is the ACTIVE scene, so it can never touch a generated world.
/// </remarks>
public static class RepairPropStudio
{
    public static string Report()
    {
        var sb = new StringBuilder(1024);
        var scene = SceneManager.GetActiveScene();

        sb.AppendLine($"active scene  '{scene.name}'  path='{scene.path}'  dirty={scene.isDirty}  " +
                      $"roots={scene.rootCount}");
        sb.AppendLine($"is prop studio: {PropStudioScene.IsOpen}   expected: {PropStudioScene.ScenePath}");

        foreach (var root in scene.GetRootGameObjects())
        {
            sb.AppendLine($"  ROOT  {root.name,-40} active={root.activeSelf} " +
                          $"children={root.transform.childCount} pos={root.transform.position}");

            // WHERE each root actually occupies space, and whether two roots share any — a diagnostic that
            // stages a building at the origin lands it on whatever else is already there, and overlapping
            // objects at the origin read as "props on top of each other" while the placer is innocent.
            var bounds = WorldBounds(root);
            if (bounds.HasValue)
                sb.AppendLine($"         bounds centre={bounds.Value.center} size={bounds.Value.size}");
        }

        var roots = scene.GetRootGameObjects();
        for (var i = 0; i < roots.Length; i++)
        for (var j = i + 1; j < roots.Length; j++)
        {
            var a = WorldBounds(roots[i]);
            var b = WorldBounds(roots[j]);
            if (!a.HasValue || !b.HasValue || !a.Value.Intersects(b.Value))
                continue;

            sb.AppendLine($"  !! '{roots[i].name}' and '{roots[j].name}' OVERLAP in the scene");
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    private static Bounds? WorldBounds(GameObject root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return null;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds;
    }

    /// <summary>
    ///     Removes everything this session's diagnostics put in the studio: any REFERENCE_ layout and the
    ///     staged building with its placements. Leaves the scene DIRTY-flagged but never saves it.
    /// </summary>
    public static string Clean()
    {
        if (!PropStudioScene.IsOpen)
            return "REFUSED: the active scene is not Prop Studio, so nothing was touched";

        var sb = new StringBuilder(512);
        var removed = 0;

        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (!root.name.StartsWith("REFERENCE_"))
                continue;

            sb.AppendLine($"  removed root '{root.name}'");
            Object.DestroyImmediate(root);
            removed++;
        }

        // Discard() is the tool's own teardown: it removes every staged building and its placements,
        // including any left by an earlier session.
        RoomPropPlacementTool.Discard();
        sb.AppendLine("  discarded staged building(s) and placements via RoomPropPlacementTool.Discard()");
        sb.AppendLine($"removed {removed} stray root(s); the scene was NOT saved");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
