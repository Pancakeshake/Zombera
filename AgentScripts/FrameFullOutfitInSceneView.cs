// FrameFullOutfitInSceneView.cs
// Point the Scene View at the ~FullOutfit avatar so a screenshot shows the composed outfit.
//
// Run:
//   unity command run_script --file AgentScripts/FrameFullOutfitInSceneView.cs --entry FrameFullOutfitInSceneView.Run --project-path A:\Zombera

using UnityEditor;
using UnityEngine;

public static class FrameFullOutfitInSceneView
{
    private const string RootName = "~FullOutfit";

    public static string Run()
    {
        return Frame(180f, 0.62f);
    }

    public static string RunBack()
    {
        return Frame(0f, 0.62f);
    }

    private static string Frame(float yaw, float widthFraction)
    {
        var root = GameObject.Find(RootName);
        if (root == null)
            return "refused: '" + RootName + "' not in the open scene. Run ShowFullOutfit first.";

        var view = SceneView.lastActiveSceneView;
        if (view == null)
            return "refused: no active Scene View (open one, then re-run).";

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return "refused: '" + RootName + "' has no renderers.";

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        // Tight framing on the outfit rather than the whole figure: the torso and legs are what changed, and
        // a full-body ortho view makes the waist detail unreadable.
        var size = Mathf.Max(bounds.extents.y, bounds.extents.x / widthFraction) * 1.05f;
        view.orthographic = true;
        view.pivot = bounds.center;
        view.rotation = Quaternion.Euler(4f, yaw, 0f);
        view.size = size;
        view.Repaint();

        Selection.activeGameObject = root;

        return "framed '" + RootName + "': renderers=" + renderers.Length
               + " centre=" + bounds.center.ToString("F2")
               + " size=" + bounds.size.ToString("F2");
    }
}
