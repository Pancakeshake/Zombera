// Renders the SHAPED kitchen and asserts the invariant numbers cannot express: that the two arms of an
// L do not stand inside each other.
//
// WHY A RENDER IS STILL NEEDED. Every joint in a socket-chained run measures 0.002 mm, the worktop comes out
// at the design height and both arms report "within the arm" — and a run can still present its BACKS to the
// room, because that is a fact about which way a prefab faces and no gap measurement looks at it. The vantage
// that answers it is a person standing in the room at counter height, so the fronts face the lens.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class KitchenShapeRender
{
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
        "Residential_1_Bedroom_4x3.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private const string OutFile = "artifacts/kitchen-shape-render.txt";

    /// <summary>Seed 0 draws the L on walls 2/1 — the shape worth looking at.</summary>
    private const int Seed = 0;

    public static string Run()
    {
        var sb = new StringBuilder(8192);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! palette not found";

        var session = RoomPropPlacementTool.Stage(BuildingPath, RoomPropPlacementTool.DefaultCellSize, true,
            out _);
        if (session == null) return "!! staging returned null";

        RoomScan.RoomCandidate kitchen = null;
        foreach (var r in session.Rooms)
            if (r.RoomName != null && r.RoomName.StartsWith("Kitchen")) kitchen = r;

        if (kitchen == null) return "!! no kitchen room";

        // RESTORE WHAT WAS FOUND, not a hard-coded false: the loaded ScriptableObject is CACHED for the rest of
        // the editor session, so a probe that leaves the flag off makes every later run read the wrong value while
        // the asset on disk still says otherwise.
        var authored = palette.randomiseLayout;
        palette.randomiseLayout = true;
        var result = RoomPropPlacementTool.Place(session, kitchen, palette, true, Seed);
        palette.randomiseLayout = authored;

        sb.AppendLine($"== SHAPED KITCHEN RENDER (seed {Seed}) ==");
        sb.AppendLine($"placed={result.Placed}  {result.Reason}");
        sb.AppendLine();

        // The container the placer replaced. Found through the tool's own lookup rather than by guessing a name:
        // an earlier version matched the room name against the root's children, found nothing, and reported "no
        // container" while 28 props stood in the room.
        var root = session.Root.transform;
        var folder = RoomPropPlacementTool.FindRoomFolder(session, kitchen);

        if (folder == null || folder.childCount == 0)
        {
            sb.AppendLine($"!! no container for {kitchen.Label} — nothing to render or check");
            return Write(sb);
        }

        sb.AppendLine($"container '{folder.name}' with {folder.childCount} child(ren)");
        sb.AppendLine();

        // ── THE INVARIANT: NO TWO FLOOR-STANDING PIECES STAND INSIDE EACH OTHER ───────────────────────────
        //
        // THIS IS THE ARM-VERSUS-ARM CHECK, and it is the one thing an L can get wrong that no joint measures.
        // A cabinet is 0.60 m deep, so the strip beside one wall and the strip beside the perpendicular wall
        // overlap in a 0.60 x 0.60 square at the corner; an arm that starts closer than the corner unit's own
        // span stands its cabinets through the arm on the other wall, and every joint still reads 0.001 mm.
        //
        // ONLY FLOOR-STANDING PIECES ARE COMPARED, and the exclusions are each a designed overlap rather than a
        // tolerated one: a wall cupboard hangs directly over the base unit it matches, sharing its whole
        // footprint; the hob sits ON a cabinet; the basin drops INTO the sink cutout; and the extractor canopy
        // deliberately rises behind the continuous cupboard run so its duct reaches the ceiling. Including any of
        // them turned three designed overlaps into "collisions" on a kitchen that measures perfectly.
        var boxes = new List<(string Name, Bounds Box)>(64);
        for (var i = 0; i < folder.childCount; i++)
        {
            var child = folder.GetChild(i);

            var box = new Bounds();
            var any = false;
            foreach (var r in child.GetComponentsInChildren<Renderer>(true))
            {
                if (!any) { box = r.bounds; any = true; }
                else box.Encapsulate(r.bounds);
            }

            if (any && box.min.y <= kitchen.FloorY + 0.05f)
                boxes.Add((child.name, box));
        }

        var clashes = 0;
        // ONE JOINT OF TOLERANCE IN XZ: mating sockets interpenetrate by 10 mm at every joint, so the corner
        // unit and the first piece of each arm share 10 mm of floor space on purpose.
        const float Joint = 0.012f;
        for (var a = 0; a < boxes.Count; a++)
            for (var b = a + 1; b < boxes.Count; b++)
            {
                var overlapX = Mathf.Min(boxes[a].Box.max.x, boxes[b].Box.max.x) -
                               Mathf.Max(boxes[a].Box.min.x, boxes[b].Box.min.x);
                var overlapZ = Mathf.Min(boxes[a].Box.max.z, boxes[b].Box.max.z) -
                               Mathf.Max(boxes[a].Box.min.z, boxes[b].Box.min.z);

                if (overlapX <= Joint || overlapZ <= Joint)
                    continue;

                clashes++;
                sb.AppendLine($"   !! '{boxes[a].Name}' and '{boxes[b].Name}' overlap " +
                              $"{overlapX * 1000f:F0} x {overlapZ * 1000f:F0} mm in plan");
            }

        sb.AppendLine(clashes == 0
            ? $"   no two floor-standing pieces share floor space ({boxes.Count} checked, " +
              $"joint tolerance {Joint * 1000f:F0} mm)"
            : $"   !! {clashes} collision(s)");
        sb.AppendLine();

        // ── THE VANTAGES ──────────────────────────────────────────────────────────────────────────────────
        var bounds = new Bounds();
        var first = true;
        foreach (var entry in boxes)
        {
            if (first) { bounds = entry.Box; first = false; }
            else bounds.Encapsulate(entry.Box);
        }

        // The room's own floor rectangle, in world, so the camera can stand in the clear part of it.
        var low = kitchen.ToWorld(root, new Vector3(0f, 0f, 0f));
        var high = kitchen.ToWorld(root, new Vector3(kitchen.Interior.width, 0f, kitchen.Interior.height));
        var floorY = kitchen.FloorY;

        // The corner of the room the kitchen does NOT turn into: the far diagonal, which is where a person
        // stands to see both arms at once.
        var nearCorner = new Vector3(
            Mathf.Abs(low.x - bounds.center.x) > Mathf.Abs(high.x - bounds.center.x) ? low.x : high.x,
            floorY,
            Mathf.Abs(low.z - bounds.center.z) > Mathf.Abs(high.z - bounds.center.z) ? low.z : high.z);

        var eye = Vector3.Lerp(nearCorner, bounds.center, 0.12f) + Vector3.up * 1.60f;
        var target = new Vector3(bounds.center.x, floorY + 0.95f, bounds.center.z);

        var views = new (string Name, Vector3 Eye, Vector3 Target, bool Ortho)[]
        {
            ("corner-3q", eye, target, false),
            ("corner-high", eye + Vector3.up * 0.9f, target, false),
            ("plan", new Vector3(bounds.center.x, bounds.max.y + 6f, bounds.center.z),
                new Vector3(bounds.center.x, bounds.min.y, bounds.center.z), true)
        };

        var key = new GameObject("ShapeLight");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.25f;
        keyLight.transform.rotation = Quaternion.Euler(58f, 34f, 0f);

        var fill = new GameObject("ShapeFill");
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.45f;
        fillLight.transform.rotation = Quaternion.Euler(30f, 215f, 0f);

        const int size = 1024;

        foreach (var view in views)
        {
            var cameraObject = new GameObject("ShapeCamera");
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

            sb.AppendLine($"   render[{view.Name}]: eye ({view.Eye.x:F2}, {view.Eye.y:F2}, {view.Eye.z:F2})  " +
                          $"target ({view.Target.x:F2}, {view.Target.y:F2}, {view.Target.z:F2})");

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
            var path = $"artifacts/kitchen-shape-{view.Name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            sb.AppendLine($"   render[{view.Name}] -> {path}");

            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(cameraObject);
        }

        Object.DestroyImmediate(key);
        Object.DestroyImmediate(fill);
        return Write(sb);
    }

    private static string Write(StringBuilder sb)
    {
        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }
}
