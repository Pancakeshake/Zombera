using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Aims the Scene View at the BATHROOM OF THE STAGED BUILDING, so a capture shows what was just placed.
/// </summary>
/// <remarks>
///     <para>
///     THE STAGED BUILDING ONLY. <c>FrameBathroomInSceneView</c> encapsulates every bathroom in the open
///     scene, which is right for a scene holding one building and wrong for Prop Studio, where hand-made
///     references sit at the origin beside a staged copy tens of metres away: the framing then spans the
///     distance between them and shows neither.
///     </para>
///     <para>
///     The camera stands inside the room at eye height looking along its long axis. It changes nothing in the
///     scene — not even a roof or ceiling active flag — because a diagnostic that rearranges what the user is
///     about to inspect is worse than no diagnostic.
///     </para>
/// </remarks>
public static class FrameStagedBathroom
{
    public static string Run()
    {
        if (!PropStudioScene.IsOpen)
            return "REFUSED: the active scene is not Prop Studio; nothing was touched";

        GameObject staged = null;
        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (root != null && root.name.EndsWith("_Stage", System.StringComparison.Ordinal))
            {
                staged = root;
                break;
            }
        }

        if (staged == null)
            return "no staged building ('*_Stage') in Prop Studio";

        var view = SceneView.lastActiveSceneView;
        if (view == null)
            return "no active Scene View to aim";

        if (!TryRoomBounds(staged, out var room))
            return $"'{staged.name}' has no Bathroom volume";

        var alongZ = room.size.z >= room.size.x;
        var eye = room.center;
        eye.y = room.min.y + 1.55f;
        if (alongZ)
            eye.z = room.min.z + 0.45f;
        else
            eye.x = room.min.x + 0.45f;

        var lookAt = room.center;
        lookAt.y = room.min.y + 0.95f;

        var rotation = Quaternion.LookRotation(lookAt - eye, Vector3.up);
        view.pivot = lookAt;
        view.rotation = rotation;
        view.orthographic = false;
        view.size = 1.5f;
        view.camera.fieldOfView = 70f;
        view.camera.transform.position = eye;
        view.camera.transform.rotation = rotation;
        view.Repaint();

        return $"framed '{staged.name}' bathroom  eye={eye}  lookAt={lookAt}  " +
               $"room x[{room.min.x:F2}..{room.max.x:F2}] z[{room.min.z:F2}..{room.max.z:F2}]";
    }

    /// <summary>The world bounds of one building's bathroom volume, and nothing else in the scene.</summary>
    private static bool TryRoomBounds(GameObject building, out Bounds bounds)
    {
        bounds = default;
        var found = false;

        foreach (var volume in building.GetComponentsInChildren<RoomVolume>(true))
        {
            if (volume == null ||
                !string.Equals(volume.roomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                continue;

            var frame = volume.transform.parent;
            var a = frame != null ? frame.TransformPoint(volume.boundsMin) : volume.boundsMin;
            var b = frame != null ? frame.TransformPoint(volume.boundsMax) : volume.boundsMax;
            var room = new Bounds();
            room.SetMinMax(Vector3.Min(a, b), Vector3.Max(a, b));

            if (!found)
            {
                bounds = room;
                found = true;
            }
            else
            {
                bounds.Encapsulate(room);
            }
        }

        return found;
    }
}
