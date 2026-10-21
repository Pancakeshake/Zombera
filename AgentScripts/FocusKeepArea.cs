using UnityEditor;
using UnityEngine;

/// <summary>Frames the Scene View on the kept city so a capture shows the sidewalk material.</summary>
public static class FocusKeepArea
{
    public static string Run()
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null) { return "no active Scene View"; }

        // Explicit position + rotation rather than LookAt(point, rot, size): LookAt derives the camera
        // distance from `size` and the first attempt ended up framed inside a surface, which is a
        // screenshot of nothing. Street level, angled down, close enough that sidewalk paving is legible.
        view.pivot = new Vector3(10266f, 45f, 8435f);
        view.rotation = Quaternion.Euler(32f, 35f, 0f);
        view.size = 180f;
        view.Repaint();
        return "pivot=(10266,45,8435) size=180";
    }
}
