// Renders a dressed bedroom and checks the new fill phase's output: props inside the room, nothing standing in a
// doorway, and no two floor-standing pieces sharing floor space.
//
// The fill phase places a row of pieces along each wall, which is the one thing here that can go wrong quietly —
// a row that overlaps itself still counts to the budget and still looks right in a list of names.
//
// Read-only. Writes artifacts/bedroom-render.txt and artifacts/bedroom-{view}.png.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BedroomRender
{
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
        "Residential_1_Bedroom_4x3.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bedroom-render.txt";

    /// <summary>Mating sockets interpenetrate; two pieces touching by less than this are not a clash.</summary>
    private const float Joint = 0.012f;

    private const int Seed = 0;

    public static string Run()
    {
        var sb = new StringBuilder(8192);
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

        var result = RoomPropPlacementTool.Place(session, bedroom, palette, true, Seed);
        sb.AppendLine($"seed {Seed}: {result.Reason}");

        var folder = RoomPropPlacementTool.FindRoomFolder(session, bedroom);
        if (folder == null) return sb.Append("!! no room folder").ToString();

        var request = RoomPropPlacementTool.BuildRequestForDiagnostics(bedroom, palette, true, Seed);
        var roomLocal = new Vector3(bedroom.Interior.xMin, bedroom.FloorY, bedroom.Interior.yMin);

        // ── THE CHECKS ────────────────────────────────────────────────────────────────────────────────────
        var boxes = new List<(string Name, Bounds Box, bool OnFloor)>(24);
        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);
            var world = new Bounds();
            var any = false;
            foreach (var r in child.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { world = r.bounds; any = true; }
                else world.Encapsulate(r.bounds);
            }

            if (!any)
                continue;

            // Converted into the ROOM-LOCAL frame the request's rect is in. Comparing world boxes against a
            // room-local rect is how six phantom doorway failures were produced on the kitchen.
            var min = session.Root.transform.InverseTransformPoint(world.min) - roomLocal;
            var max = session.Root.transform.InverseTransformPoint(world.max) - roomLocal;
            var local = new Bounds();
            local.SetMinMax(Vector3.Min(min, max), Vector3.Max(min, max));

            boxes.Add((child.name, local, world.min.y <= bedroom.FloorY + 0.05f));
        }

        var outside = 0;
        foreach (var (name, box, _) in boxes)
            if (box.min.x < -0.02f || box.min.z < -0.02f ||
                box.max.x > request.Interior.width + 0.02f || box.max.z > request.Interior.height + 0.02f)
            {
                outside++;
                if (outside <= 4)
                    sb.AppendLine($"  !! '{name}' is outside the room: x {box.min.x:F2}..{box.max.x:F2} " +
                                  $"z {box.min.z:F2}..{box.max.z:F2} in {request.Interior.width:F2} x " +
                                  $"{request.Interior.height:F2}");
            }

        var clashes = 0;
        for (var a = 0; a < boxes.Count; a++)
        for (var b = a + 1; b < boxes.Count; b++)
        {
            if (!boxes[a].OnFloor || !boxes[b].OnFloor)
                continue;

            var dx = Mathf.Min(boxes[a].Box.max.x, boxes[b].Box.max.x) -
                     Mathf.Max(boxes[a].Box.min.x, boxes[b].Box.min.x);
            var dz = Mathf.Min(boxes[a].Box.max.z, boxes[b].Box.max.z) -
                     Mathf.Max(boxes[a].Box.min.z, boxes[b].Box.min.z);
            if (dx <= Joint || dz <= Joint)
                continue;

            clashes++;
            if (clashes <= 6)
                sb.AppendLine($"  !! floor clash: '{boxes[a].Name}' and '{boxes[b].Name}' share " +
                              $"{dx * 1000f:F0} x {dz * 1000f:F0} mm");
        }

        // Doorways: nothing floor-standing may straddle one.
        var inDoor = 0;
        foreach (var (name, box, onFloor) in boxes)
        {
            if (!onFloor)
                continue;

            foreach (var door in request.Doorways)
            {
                if (door.Position.x < box.min.x - Joint || door.Position.x > box.max.x + Joint ||
                    door.Position.y < box.min.z - Joint || door.Position.y > box.max.z + Joint)
                    continue;

                inDoor++;
                if (inDoor <= 4)
                    sb.AppendLine($"  !! '{name}' stands on the doorway at " +
                                  $"({door.Position.x:F2}, {door.Position.y:F2})");
            }
        }

        sb.AppendLine($"props={boxes.Count} outside={outside} floorClashes={clashes} inDoorway={inDoor}");

        Render(session, bedroom, folder, sb);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    private static void Render(RoomPropPlacementTool.Session session, RoomScan.RoomCandidate bedroom,
        Transform folder, StringBuilder sb)
    {
        var bounds = new Bounds();
        var first = true;
        for (var i = 0; i < folder.childCount; i++)
        foreach (var r in folder.GetChild(i).GetComponentsInChildren<Renderer>(true))
        {
            if (first) { bounds = r.bounds; first = false; }
            else bounds.Encapsulate(r.bounds);
        }

        if (first)
            return;

        // The room's own shell hides the contents from outside, so the ceiling is hidden for the render only.
        var root = session.Root.transform;
        var hidden = new List<(GameObject Go, bool Active)>(4);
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

            if (!any || box.size.y > 0.6f || box.size.x < 6f || box.size.z < 6f)
                continue;

            hidden.Add((child, child.activeSelf));
            child.SetActive(false);
        }

        var key = new GameObject("BedroomLight");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.15f;
        keyLight.transform.rotation = Quaternion.Euler(62f, 28f, 0f);

        var fill = new GameObject("BedroomFill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.5f;
        fillLight.transform.rotation = Quaternion.Euler(34f, 210f, 0f);

        const int size = 1024;
        var views = new (string Name, Vector3 Eye, Vector3 Target, bool Ortho)[]
        {
            ("plan", new Vector3(bounds.center.x, bounds.max.y + 6f, bounds.center.z),
                new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), true),
            ("3q", new Vector3(bounds.max.x + 3.2f, bounds.min.y + 2.1f, bounds.min.z - 3.2f),
                new Vector3(bounds.center.x, bounds.min.y + 0.6f, bounds.center.z), false),
        };

        foreach (var view in views)
        {
            var cameraObject = new GameObject("BedroomCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 300f;
            camera.orthographic = view.Ortho;
            if (view.Ortho)
                camera.orthographicSize = Mathf.Max(bounds.extents.x, bounds.extents.z) * 1.2f;
            else
                camera.fieldOfView = 62f;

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
            sb.AppendLine($"  render[{view.Name}] -> {path}");

            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(cameraObject);
        }

        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);

        foreach (var (go, active) in hidden)
            if (go != null)
                go.SetActive(active);
    }
}
