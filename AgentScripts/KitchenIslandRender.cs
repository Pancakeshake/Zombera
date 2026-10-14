// Renders the 4x6 kitchen — the only shipped prefab deep enough for an island — so the bar, its stools and the
// side they sit on can be looked at rather than reasoned about.
//
// The side is the whole question: an island turned to open onto the working aisle must have its seating on the
// OTHER long side, and both of those are facts about geometry that no joint measurement looks at.
//
// Read-only. Writes artifacts/kitchen-island-{view}.png and artifacts/kitchen-island-render.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class KitchenIslandRender
{
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6_2.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string OutFile = "artifacts/kitchen-island-render.txt";

    /// <summary>Seeds known to draw an island on this prefab; the first that builds one is rendered.</summary>
    private static readonly int[] Seeds = { 0, 9, 10, 11, 13, 15 };

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! palette not found";

        var authored = palette.randomiseLayout;
        palette.randomiseLayout = true;

        var session = RoomPropPlacementTool.Stage(BuildingPath, RoomPropPlacementTool.DefaultCellSize, true,
            out _);
        if (session == null)
        {
            palette.randomiseLayout = authored;
            return "!! staging returned null";
        }

        RoomScan.RoomCandidate kitchen = null;
        foreach (var r in session.Rooms)
            if (r.RoomName != null && r.RoomName.StartsWith("Kitchen"))
            {
                kitchen = r;
                break;
            }

        if (kitchen == null)
        {
            palette.randomiseLayout = authored;
            return "!! no kitchen room";
        }

        sb.AppendLine("== ISLAND RENDER ==");

        // THE SHELL HAS TO BE OUT OF THE WAY. The 4x6 is an enclosed module, so a camera inside it sees four walls;
        // the roof is hidden for the render only, and restored afterwards, so the top-down view can see in.
        var hidden = HideCeiling(session);
        sb.AppendLine($"hid {hidden.Count} ceiling object(s) for the views");

        var shot = 0;
        foreach (var seed in Seeds)
        {
            var result = RoomPropPlacementTool.Place(session, kitchen, palette, true, seed);
            if (!result.Ok)
                continue;

            var folder = RoomPropPlacementTool.FindRoomFolder(session, kitchen);
            if (folder == null)
                continue;

            var report = File.Exists("artifacts/kitchen-shaped.txt")
                ? File.ReadAllText("artifacts/kitchen-shaped.txt")
                : string.Empty;

            if (report.IndexOf("island:", System.StringComparison.Ordinal) < 0)
                continue;

            sb.AppendLine($"seed {seed}: {result.Reason}");

            foreach (var line in report.Split('\n'))
                if (line.IndexOf("island", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("stool", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    sb.AppendLine($"   | {line.Trim()}");

            Render(session, kitchen, folder, seed, sb);
            shot++;
            if (shot >= 1)
                break;
        }

        if (shot == 0)
            sb.AppendLine("!! no seed in the list drew an island");

        foreach (var (go, active) in hidden)
            if (go != null)
                go.SetActive(active);

        palette.randomiseLayout = authored;
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>Deactivates anything spanning most of the kitchen's ceiling, and reports what it hid.</summary>
    private static List<(GameObject Go, bool Active)> HideCeiling(RoomPropPlacementTool.Session session)
    {
        var hidden = new List<(GameObject, bool)>(4);
        var root = session.Root.transform;

        // Anything whose renderers reach above the kitchen's own ceiling line and cover most of the room in plan.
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

            // A roof: flat, wide, and high above the floor.
            if (!any || box.size.y > 0.6f || box.size.x < 6f || box.size.z < 6f)
                continue;

            hidden.Add((child, child.activeSelf));
            child.SetActive(false);
        }

        return hidden;
    }

    private static void Render(RoomPropPlacementTool.Session session, RoomScan.RoomCandidate kitchen,
        Transform folder, int seed, StringBuilder sb)
    {
        var bounds = new Bounds();
        var first = true;
        for (var i = 0; i < folder.childCount; i++)
        {
            foreach (var r in folder.GetChild(i).GetComponentsInChildren<Renderer>(true))
            {
                if (first) { bounds = r.bounds; first = false; }
                else bounds.Encapsulate(r.bounds);
            }
        }

        if (first)
            return;

        var root = session.Root.transform;
        var floorY = kitchen.FloorY;

        // THE VANTAGE THAT ANSWERS THE SIDE QUESTION: standing in the room on the far side of the kitchen from the
        // run, at eye height, looking at the island and the run together. The island's doors should face the run and
        // the stools should be on the lens's side of the bar.
        var roomLow = kitchen.ToWorld(root, Vector3.zero);
        var roomHigh = kitchen.ToWorld(root,
            new Vector3(kitchen.Interior.width, 0f, kitchen.Interior.height));

        // The run is against one wall; the camera goes to the opposite one, in the corner furthest from the island.
        var eye = new Vector3(
            Mathf.Abs(roomLow.x - bounds.center.x) > Mathf.Abs(roomHigh.x - bounds.center.x)
                ? roomLow.x + 0.6f
                : roomHigh.x - 0.6f,
            floorY + 1.55f,
            Mathf.Abs(roomLow.z - bounds.center.z) > Mathf.Abs(roomHigh.z - bounds.center.z)
                ? roomLow.z + 0.6f
                : roomHigh.z - 0.6f);

        var target = new Vector3(bounds.center.x, floorY + 0.75f, bounds.center.z);

        var views = new (string Name, Vector3 Eye, Vector3 Target, bool Ortho)[]
        {
            ("3q", eye, target, false),
            ("plan", new Vector3(bounds.center.x, bounds.max.y + 7f, bounds.center.z),
                new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), true)
        };

        var key = new GameObject("IslandLight");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.15f;
        keyLight.transform.rotation = Quaternion.Euler(62f, 28f, 0f);

        var fill = new GameObject("IslandFill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.5f;
        fillLight.transform.rotation = Quaternion.Euler(34f, 210f, 0f);

        const int size = 1024;

        foreach (var view in views)
        {
            var cameraObject = new GameObject("IslandCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 300f;
            camera.orthographic = view.Ortho;
            if (view.Ortho)
                camera.orthographicSize = Mathf.Max(bounds.extents.x, bounds.extents.z) * 1.25f;
            else
                camera.fieldOfView = 64f;

            camera.transform.position = view.Eye;
            camera.transform.LookAt(view.Target);

            sb.AppendLine($"   render[{view.Name}] seed {seed}: eye ({view.Eye.x:F2}, {view.Eye.y:F2}, " +
                          $"{view.Eye.z:F2}) target ({view.Target.x:F2}, {view.Target.y:F2}, {view.Target.z:F2})");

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

            Directory.CreateDirectory("artifacts");
            var path = $"artifacts/kitchen-island-{view.Name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            sb.AppendLine($"   render[{view.Name}] -> {path}");

            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(cameraObject);
        }

        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);
    }
}
