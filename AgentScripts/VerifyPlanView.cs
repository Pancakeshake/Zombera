using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Reports where the plan view's camera actually ends up, and how much of the room it covers. "Frames
///     the room" is otherwise only checkable by eye, and an orthographic size is the half-height of the
///     view — easy to get wrong by a factor of two.
/// </summary>
public static class VerifyPlanView
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(1024);

        // A headless or unfocused editor has no lastActiveSceneView, and every framing call would silently
        // do nothing. Opening one first is what makes this check meaningful rather than vacuously passing.
        var sceneViewWindow = EditorWindow.GetWindow<SceneView>();
        sceneViewWindow.Show();
        sceneViewWindow.Focus();
        sb.AppendLine($"scene view window open: {sceneViewWindow != null}, " +
                      $"lastActive: {SceneView.lastActiveSceneView != null}");

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, true, out _);
        if (session?.Root == null || palette == null)
            return "stage or palette failed";

        RoomScan.RoomCandidate room = null;
        foreach (var r in session.Rooms)
            if (r.RoomName == "Bathroom") { room = r; break; }
        if (room == null)
            return "no bathroom";

        var panel = new RoomPropPlacementPanel();
        panel.Load();
        panel.AdoptForDiagnostics(session, room, palette);
        panel.ApplyRoofVisibilityForDiagnostics();

        // Called twice on purpose: if the first call's result is discarded and the second sticks, the
        // framing is being applied and then overwritten by something else in the same frame — which is a
        // diagnosis, not a fix, and needs saying rather than hiding behind a retry.
        panel.FrameRoomForDiagnostics();
        var afterFirst = SceneView.lastActiveSceneView?.camera.transform.position ?? Vector3.zero;
        panel.FrameRoomForDiagnostics();
        var afterSecond = SceneView.lastActiveSceneView?.camera.transform.position ?? Vector3.zero;
        sb.AppendLine($"camera after 1st FrameRoom: {afterFirst}");
        sb.AppendLine($"camera after 2nd FrameRoom: {afterSecond}");

        var sv = SceneView.lastActiveSceneView;
        var corner = room.ToWorld(session.Root.transform, Vector3.zero);

        sb.AppendLine($"room world corner  = ({corner.x:F2}, {corner.y:F2}, {corner.z:F2})");
        sb.AppendLine($"room x = [{corner.x:F2} .. {corner.x + room.Interior.width:F2}]  " +
                      $"z = [{corner.z:F2} .. {corner.z + room.Interior.height:F2}]");
        sb.AppendLine($"scene view size     = {sv.position.width}x{sv.position.height} " +
                      $"(aspect {sv.position.width / sv.position.height:F3})");
        sb.AppendLine($"camera position     = {sv.camera.transform.position}");
        sb.AppendLine($"camera rotation     = {sv.camera.transform.rotation.eulerAngles}");
        sb.AppendLine($"orthographic        = {sv.orthographic}, size = {sv.size:F3}");

        if (!sv.orthographic)
        {
            sb.AppendLine("NOT ORTHOGRAPHIC — the plan view is not a true plan.");
            return sb.ToString();
        }

        var size = sv.size;
        var aspect = sv.position.width / sv.position.height;
        var halfW = size * aspect;
        var halfH = size;
        var cam = sv.camera.transform.position;

        var left = cam.x - halfW;
        var right = cam.x + halfW;
        var bottom = cam.z - halfH;
        var top = cam.z + halfH;

        sb.AppendLine($"visible world x = [{left:F2} .. {right:F2}]  z = [{bottom:F2} .. {top:F2}]");

        var roomMinX = corner.x;
        var roomMaxX = corner.x + room.Interior.width;
        var roomMinZ = corner.z;
        var roomMaxZ = corner.z + room.Interior.height;

        sb.AppendLine($"covers room fully: {(left <= roomMinX && right >= roomMaxX && bottom <= roomMinZ && top >= roomMaxZ ? "YES" : "NO")}");
        sb.AppendLine($"margin (m) left/right/bottom/top = " +
                      $"{roomMinX - left:F2} / {right - roomMaxX:F2} / " +
                      $"{roomMinZ - bottom:F2} / {top - roomMaxZ:F2}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
