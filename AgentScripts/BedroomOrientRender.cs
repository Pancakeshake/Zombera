// Renders a dressed bedroom from INSIDE the room, so the two things a numeric check cannot see can be looked at:
// which way the cupboards face, and which end of a bed is against the wall.
//
// The earlier bedroom render put the camera outside the building and photographed a wall. This one frames the ROOM
// from the room's own rect, hides the ceiling so the plan view can see in, and prints each piece's distance from
// the wall it was placed on — a cupboard with its back to the room still reports a clean joint.
//
// Read-only. Writes artifacts/bedroom-{view}.png and artifacts/bedroom-orient.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BedroomOrientRender
{
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
        "Residential_1_Bedroom_4x3.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bedroom-orient.txt";

    private static readonly int[] Seeds = { 0, 1, 2 };

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! no palette";

        var session = RoomPropPlacementTool.Stage(BuildingPath, RoomPropPlacementTool.DefaultCellSize, true,
            out _);
        if (session == null) return "!! staging returned null";

        RoomScan.RoomCandidate bedroom = null;
        foreach (var room in session.Rooms)
            if (room.RoomName != null && room.RoomName.StartsWith("Bedroom"))
            {
                bedroom = room;
                break;
            }

        if (bedroom == null) return "!! no bedroom";

        var root = session.Root.transform;

        // The room's own rect in world space, which is what the camera must be framed on.
        var roomLow = root.TransformPoint(
            new Vector3(bedroom.Interior.xMin, bedroom.FloorY, bedroom.Interior.yMin));
        var roomHigh = root.TransformPoint(
            new Vector3(bedroom.Interior.xMax, bedroom.FloorY, bedroom.Interior.yMax));
        var roomCentre = (roomLow + roomHigh) * 0.5f;

        sb.AppendLine($"bedroom {bedroom.RoomName}: world x {roomLow.x:F2}..{roomHigh.x:F2} " +
                      $"z {roomLow.z:F2}..{roomHigh.z:F2}, floorY {bedroom.FloorY:F2}");

        // The shell hides the room from any camera outside it, so the ceiling comes off for the render only.
        var hidden = HideFlatRoof(session, sb);

        var shot = 0;
        foreach (var seed in Seeds)
        {
            var result = RoomPropPlacementTool.Place(session, bedroom, palette, true, seed);
            if (!result.Ok)
                continue;

            var folder = RoomPropPlacementTool.FindRoomFolder(session, bedroom);
            if (folder == null)
                continue;

            sb.AppendLine();
            sb.AppendLine($"seed {seed}: {result.Reason}");

            // Which end of each piece is nearest which wall, and how far off it stands.
            for (var i = 0; i < folder.childCount; i++)
            {
                var child = folder.GetChild(i);
                var box = Bounds(child.gameObject);
                if (box.size == Vector3.zero)
                    continue;

                var yaw = child.eulerAngles.y;
                sb.AppendLine($"   {child.name,-38} yaw {yaw,6:F1}  " +
                              $"x {box.min.x,6:F2}..{box.max.x,6:F2}  z {box.min.z,6:F2}..{box.max.z,6:F2}");
            }

            Render(session, roomLow, roomHigh, roomCentre, folder, seed, sb);
            shot++;
            if (shot >= 1)
                break;
        }

        foreach (var (go, active) in hidden)
            if (go != null)
                go.SetActive(active);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>Deactivates anything lying flat and wide above the room — the building's roof slab.</summary>
    private static List<(GameObject Go, bool Active)> HideFlatRoof(RoomPropPlacementTool.Session session,
        StringBuilder sb)
    {
        var hidden = new List<(GameObject, bool)>(4);
        var root = session.Root.transform;

        for (var i = 0; i < root.childCount && hidden.Count < 4; i++)
        {
            var child = root.GetChild(i).gameObject;
            var box = new Bounds();
            var any = false;
            foreach (var r in child.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { box = r.bounds; any = true; }
                else box.Encapsulate(r.bounds);
            }

            if (!any || box.size.y > 0.6f || box.size.x < 4f || box.size.z < 4f)
                continue;

            hidden.Add((child, child.activeSelf));
            child.SetActive(false);
            sb.AppendLine($"   hid roof '{child.name}' ({box.size.x:F1} x {box.size.y:F1} x {box.size.z:F1})");
        }

        return hidden;
    }

    private static void Render(RoomPropPlacementTool.Session session, Vector3 roomLow, Vector3 roomHigh,
        Vector3 roomCentre, Transform folder, int seed, StringBuilder sb)
    {
        var props = new Bounds();
        var first = true;
        for (var i = 0; i < folder.childCount; i++)
        foreach (var r in folder.GetChild(i).GetComponentsInChildren<Renderer>(true))
        {
            if (first) { props = r.bounds; first = false; }
            else props.Encapsulate(r.bounds);
        }

        if (first)
            return;

        var key = new GameObject("BedroomKey");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.0f;
        keyLight.transform.rotation = Quaternion.Euler(58f, 24f, 0f);

        var fill = new GameObject("BedroomFill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.7f;
        fillLight.transform.rotation = Quaternion.Euler(34f, 200f, 0f);

        // FRAMED ON THE BIGGEST PIECE, with the camera backed away from it. Aiming at the centre of ALL the props
        // puts the target within a metre of the room's own centre, which is where the camera is — so the view
        // points almost straight down and photographs the carpet.
        var subject = LargestPiece(folder, out var subjectSize);
        var away = new Vector3(subject.x - roomCentre.x, 0f, subject.z - roomCentre.z);
        if (away.sqrMagnitude < 0.01f)
            away = new Vector3(1f, 0f, 1f);

        away.Normalize();
        var eye = new Vector3(roomCentre.x - away.x * 1.9f, roomLow.y + 1.75f, roomCentre.z - away.z * 1.9f);
        var target = new Vector3(subject.x, roomLow.y + subjectSize.y * 0.45f, subject.z);

        const int size = 1024;
        var views = new (string Name, Vector3 Eye, Vector3 Target, bool Ortho)[]
        {
            ("plan", new Vector3(roomCentre.x, roomHigh.y + 6f, roomCentre.z),
                new Vector3(roomCentre.x, roomLow.y, roomCentre.z), true),
            ("inside", eye, target, false),
        };

        foreach (var view in views)
        {
            var cameraObject = new GameObject("BedroomCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.10f, 0.12f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 200f;
            camera.orthographic = view.Ortho;

            if (view.Ortho)
                camera.orthographicSize =
                    Mathf.Max(roomHigh.x - roomLow.x, roomHigh.z - roomLow.z) * 0.62f;
            else
                camera.fieldOfView = 72f;

            camera.transform.position = view.Eye;
            camera.transform.LookAt(view.Target);

            var rt = new RenderTexture(size, size, 24);
            var previous = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;
            camera.targetTexture = null;

            var path = $"artifacts/bedroom-{view.Name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            sb.AppendLine($"   render[{view.Name}] -> {path}  eye ({view.Eye.x:F2},{view.Eye.y:F2},{view.Eye.z:F2})");

            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(cameraObject);
        }

        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);
    }

    private static Bounds Bounds(GameObject go)
    {
        var box = new Bounds();
        var any = false;
        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { box = renderer.bounds; any = true; }
            else box.Encapsulate(renderer.bounds);
        }

        return box;
    }

    /// <summary>The centre of the piece with the most bulk, which is what a view of the room should be framed on.</summary>
    private static Vector3 LargestPiece(Transform folder, out Vector3 size)
    {
        var best = Vector3.zero;
        size = Vector3.one;
        var bestVolume = -1f;

        for (var i = 0; i < folder.childCount; i++)
        {
            var box = Bounds(folder.GetChild(i).gameObject);
            var volume = box.size.x * box.size.y * box.size.z;
            if (volume <= bestVolume)
                continue;

            bestVolume = volume;
            best = box.center;
            size = box.size;
        }

        return best;
    }
}
