// FrameLineupInSceneView.cs
// Point the Scene View at the ~GarmentLineup group and select it, so a screenshot shows the garments
// rather than wherever the user last left the camera.
//
// Run:
//   unity command run_script --file AgentScripts/FrameLineupInSceneView.cs --entry FrameLineupInSceneView.Run --project-path A:\Zombera

using UnityEditor;
using UnityEngine;

public static class FrameLineupInSceneView
{
    private const string RootName = "~GarmentLineup";

    /// <summary>Yaw in degrees. 180 looks at the avatars from the +Z side; 0 from the -Z side.</summary>
    private const float Yaw = 180f;

    public static string Run()
    {
        return Frame(null, 1.9f);
    }

    /// <summary>Zoom on the three space-corrected variants (the UMA-native-rig exports).</summary>
    public static string RunZoomUma()
    {
        return Frame("Uma", 1.55f);
    }

    /// <summary>Zoom on Shirt_Shell alone - the garment under test, at a readable size.</summary>
    public static string RunZoomShellOnly()
    {
        return Frame("Shirt_Shell_Recipe$", 1.2f);
    }

    /// <summary>
    ///     Shirt_Shell from the BACK. The worn preview showed no back panel at all, and a front view
    ///     cannot tell "missing" from "hidden behind the body" - so the garment has to be inspected
    ///     from the side that is in question, in the scene, where it can be orbited.
    /// </summary>
    public static string RunZoomShellOnlyBack()
    {
        return Frame("Shirt_Shell_Recipe$", 1.2f, 0f);
    }

    /// <summary>Shirt_Shell in profile - where a buried back panel shows as a missing half.</summary>
    public static string RunZoomShellOnlySide()
    {
        return Frame("Shirt_Shell_Recipe$", 1.2f, 90f);
    }

    /// <summary>Zoom on the trousers - the Legs-slot garment, which hides MaleLegs.</summary>
    public static string RunZoomPantsOnly()
    {
        return Frame("Pants_Shell_Recipe$", 1.2f);
    }

    /// <summary>Zoom on the backpack HARNESS alone, in its own Shoulders slot.</summary>
    public static string RunZoomStrapsOnly()
    {
        return Frame("Straps_Recipe$", 1.2f);
    }

    /// <summary>Zoom on the pack BODY alone, in its own Cape slot.</summary>
    public static string RunZoomBackpackOnly()
    {
        return Frame("Backpack_Recipe$", 1.2f);
    }

    public static string RunZoomBackpackBack()
    {
        return Frame("Backpack_Recipe$", 1.2f, 0f);
    }

    public static string RunZoomStrapsBack()
    {
        return Frame("Straps_Recipe$", 1.2f, 0f);
    }

    /// <summary>Trousers from behind, where a leg slot hide is easiest to get wrong.</summary>
    public static string RunZoomPantsBack()
    {
        return Frame("Pants_Shell_Recipe$", 1.2f, 0f);
    }

    /// <summary>Zoom on Shirt_Shell plus the working stock hoodie, for an A/B at readable size.</summary>
    public static string RunZoomShellVsStock()
    {
        return Frame("Hoodie|Shirt_Shell_Recipe", 1.55f);
    }

    private static string Frame(string namePattern, float tightness, float yaw = Yaw)
    {
        var root = GameObject.Find(RootName);
        if (root == null)
            return "refused: '" + RootName + "' not in the open scene. Run ShowShirtsInScene first.";

        var view = SceneView.lastActiveSceneView;
        if (view == null)
            return "refused: no active Scene View (open one, then re-run).";

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return "refused: '" + RootName + "' has no renderers to frame.";

        // Optional filter, so a subset can be inspected at a readable size instead of the whole row.
        // Match the AVATAR's own name (the child of the lineup root), not transform.root - every renderer
        // under the group shares the same root, so matching that selected everything.
        var selected = new System.Collections.Generic.List<Renderer>();
        for (var i = 0; i < renderers.Length; i++)
        {
            if (namePattern == null ||
                System.Text.RegularExpressions.Regex.IsMatch(
                    AvatarNameOf(renderers[i].transform, root.transform), namePattern))
                selected.Add(renderers[i]);
        }

        if (selected.Count == 0)
            return "refused: nothing matched '" + namePattern + "'";

        var bounds = selected[0].bounds;
        for (var i = 1; i < selected.Count; i++)
            bounds.Encapsulate(selected[i].bounds);

        // ORTHOGRAPHIC, because SceneView.size only frames the view in orthographic mode; in perspective
        // the camera keeps its previous distance and the lineup came out a few hundred pixels wide.
        // LookAt(..., ortho: true) did not actually flip the flag, so the fields are set directly.
        // SceneView.size is the HALF-height of an orthographic view, so a 2.1 m character wants ~1.2,
        // not 2.3 - the larger multiplier framed the whole row plus its neighbours.
        var size = Mathf.Max(bounds.extents.y, bounds.extents.x / tightness) * 1.1f;
        view.orthographic = true;
        view.pivot = bounds.center;
        view.rotation = Quaternion.Euler(4f, yaw, 0f);
        view.size = size;
        view.Repaint();

        Selection.activeGameObject = root;

        return "framed '" + (namePattern ?? "all") + "': renderers=" + selected.Count
               + " centre=" + bounds.center.ToString("F2")
               + " size=" + bounds.size.ToString("F2")
               + " | sceneView ortho=" + view.orthographic + " size=" + view.size.ToString("F2");
    }

    /// <summary>The avatar's own name: walk up until the parent is the lineup root.</summary>
    private static string AvatarNameOf(Transform transform, Transform root)
    {
        var current = transform;
        while (current.parent != null && current.parent != root)
            current = current.parent;
        return current.name;
    }
}
