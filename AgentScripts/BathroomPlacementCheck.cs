// Runs the Build Prop Placement placer against a REAL generated bathroom and checks the geometry it produces.
//
// The placer is pure geometry with a long history of sign bugs — a yaw that stood every prop sideways, a wall
// side term that buried fixtures by exactly the clearance, a run min that put one asymmetric tray through the
// wall. Each was found by measuring placed geometry, not by reading the code. So this measures.
//
// For each of several seeds it reports, per prop: the room-local pivot the placer chose, the world AABB that
// pivot produces, and whether that AABB is inside the room's clear space, clear of the doorways, and seated on
// a wall when the role says it should be.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

public static class BathroomPlacementCheck
{
    private const float CellSize = 3f;

    /// <summary>How far a prop's geometry may poke past the room's plaster before it counts as a breach.</summary>
    private const float BreachTolerance = 0.005f;

    public static void Run()
    {
        var sb = new StringBuilder();
        var path = ModularSingleLevelHouseGeneratorTool.Generate(MakeSettings());

        if (string.IsNullOrEmpty(path))
        {
            Write(sb.AppendLine("GENERATE FAILED"));
            return;
        }

        AssetDatabase.Refresh();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            Write(sb.AppendLine("not loadable: " + path));
            return;
        }

        var preview = EditorSceneManager.NewPreviewScene();
        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
        root.transform.position = Vector3.zero;

        try
        {
            Physics.SyncTransforms();

            var rooms = RoomScan.FindRooms(root, CellSize);
            sb.AppendLine("building = " + path);
            sb.AppendLine(RoomScan.Describe(rooms));
            sb.AppendLine();

            var palette = LoadPalette("Bathroom");
            if (palette == null)
            {
                Write(sb.AppendLine("no Bathroom palette found"));
                return;
            }

            sb.AppendLine($"palette '{palette.name}'  required=[{string.Join(",", palette.RequiredRoles)}]"
                          + $"  optional=[{string.Join(",", palette.OptionalRoles)}]"
                          + $"  modules={palette.BuildModules().Count}");
            sb.AppendLine($"gaps: module={palette.moduleGap} end={palette.endInset}"
                          + $" wallBack={palette.wallBackGap} freestanding={palette.freestandingGap}"
                          + $" doorBand={palette.doorBand} windowBand={palette.windowBand}");
            sb.AppendLine();

            var found = 0;
            foreach (var room in rooms)
            {
                if (!string.Equals(room.RoomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                found++;
                CheckRoom(sb, root, room, palette);
            }

            if (found == 0)
                sb.AppendLine("no Bathroom room in this building");
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(preview);
            AssetDatabase.DeleteAsset(path);
        }

        sb.AppendLine("(probe building deleted)");
        Write(sb);
    }

    private static void CheckRoom(StringBuilder sb, GameObject root, RoomScan.RoomCandidate room,
        RoomPropPalette palette)
    {
        sb.AppendLine("================================================================");
        sb.AppendLine($"{room.Label}   interior {room.Interior.width:F3} x {room.Interior.height:F3} m"
                      + $"  origin({room.Interior.xMin:F2}, {room.Interior.yMin:F2})  floorY={room.FloorY:F3}");
        sb.AppendLine($"  wall insets -Z={room.WallInsets[0]:F3} +X={room.WallInsets[1]:F3}"
                      + $" +Z={room.WallInsets[2]:F3} -X={room.WallInsets[3]:F3}");
        sb.AppendLine($"  doorways(room-local) = {string.Join(", ", Describe(room.Doorways))}");
        sb.AppendLine($"  windows(room-local)  = {string.Join(", ", DescribeW(room.Windows))}");
        sb.AppendLine();

        for (var seed = 0; seed < 4; seed++)
        {
            var request = RoomPropPlacementTool.BuildRequestForDiagnostics(room, palette, true, seed);
            var modules = palette.BuildModules();
            var placements = new List<RoomPropPlacement>(8);

            if (!RoomPropPlacer.TryPack(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                    placements, out var reason))
            {
                sb.AppendLine($"  seed {seed}: DECLINED — {reason}");
                continue;
            }

            sb.AppendLine($"  seed {seed}: {placements.Count} prop(s)"
                          + $"  blockedWalls={request.BlockedWalls}");

            // The room's clear space in WORLD terms. `Interior` is already pulled in to the measured plaster, and
            // it is building-local, so the root's transform carries it to world.
            var lo = root.transform.TransformPoint(
                new Vector3(room.Interior.xMin, 0f, room.Interior.yMin));
            var hi = root.transform.TransformPoint(
                new Vector3(room.Interior.xMax, 0f, room.Interior.yMax));

            foreach (var p in placements)
            {
                var module = TryFindModule(modules, p, out var known);
                var world = MeasureProp(root, room, p, palette);
                if (world.size == Vector3.zero)
                {
                    sb.AppendLine($"    {p.Prefab,-22} NO GEOMETRY");
                    continue;
                }

                // Which wall the pivot is nearest, and how far the geometry sits from that wall's plaster.
                var flags = new StringBuilder();
                var over = Overrun(world, lo, hi);
                if (over > BreachTolerance)
                    flags.Append($"  *** OUTSIDE ROOM by {over:F3} m");

                if (module && (known.WallBacked || known.IsWallMounted))
                {
                    var gap = NearestWallGap(world, room, root);
                    if (gap < -BreachTolerance)
                        flags.Append($"  *** {(-gap):F3} m INTO WALL");
                    else if (gap > 0.35f)
                        flags.Append($"  ! stands {gap:F3} m off every wall");
                }

                if (InDoorway(world, p, room, root))
                    flags.Append("  *** ACROSS DOORWAY");

                sb.AppendLine($"    {p.Prefab,-22} pivot=({p.Pivot.x,7:F3}, {p.Pivot.y,6:F3}, {p.Pivot.z,7:F3})"
                              + $"  yaw={p.Yaw,6:F1}"
                              + (module ? $"  mount={known.MountHeight:F3} below={known.BelowPivot:F3}" : "  (module not found)")
                              + $"  world X {world.min.x:F2}..{world.max.x:F2}"
                              + $" Z {world.min.z:F2}..{world.max.z:F2}"
                              + $" Y {world.min.y:F2}..{world.max.y:F2}"
                              + flags);
            }

            sb.AppendLine();
        }
    }

    /// <summary>The placed prop's world AABB, built the way the tool instantiates it.</summary>
    private static Bounds MeasureProp(GameObject root, RoomScan.RoomCandidate room, in RoomPropPlacement p,
        RoomPropPalette palette)
    {
        // BY GUID THROUGH THE TOOL'S OWN RESOLVER, not by name against a guessed folder: these props are named
        // '<Prop> Variant' and live in a per-room set, so a hand-built path finds nothing and every prop reports
        // "no geometry" — which reads as a placement failure rather than a lookup one.
        var prefab = RoomPropPlacementTool.ResolveProp(palette, p.Prefab, p.Guid);
        if (prefab == null)
            return new Bounds();

        var world = room.ToWorld(root.transform, p.Pivot);
        var rotation = root.transform.rotation * Quaternion.Euler(0f, p.Yaw, 0f);

        // Instantiated beside the building, then removed: the bounds have to come from real renderers, because a
        // module's extents about its pivot are exactly what the placer gets wrong.
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform.parent);
        instance.transform.SetPositionAndRotation(world, rotation);

        var bounds = new Bounds();
        var started = false;
        foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
        {
            var b = r.bounds;
            if (b.size == Vector3.zero) continue;
            if (!started) { bounds = b; started = true; }
            else bounds.Encapsulate(b);
        }

        Object.DestroyImmediate(instance);
        return bounds;
    }

    /// <summary>How far the AABB pokes outside the room's clear box, on the horizontal axes.</summary>
    private static float Overrun(in Bounds b, Vector3 lo, Vector3 hi)
    {
        var over = 0f;
        over = Mathf.Max(over, lo.x - b.min.x);
        over = Mathf.Max(over, b.max.x - hi.x);
        over = Mathf.Max(over, lo.z - b.min.z);
        over = Mathf.Max(over, b.max.z - hi.z);
        return over;
    }

    /// <summary>
    ///     Distance from the AABB to the nearest wall face, positive when clear of it and negative when the
    ///     geometry is inside the wall.
    /// </summary>
    private static float NearestWallGap(in Bounds b, RoomScan.RoomCandidate room, GameObject root)
    {
        var lo = root.transform.TransformPoint(new Vector3(room.Interior.xMin, 0f, room.Interior.yMin));
        var hi = root.transform.TransformPoint(new Vector3(room.Interior.xMax, 0f, room.Interior.yMax));

        return Mathf.Min(
            Mathf.Min(b.min.x - lo.x, hi.x - b.max.x),
            Mathf.Min(b.min.z - lo.z, hi.z - b.max.z));
    }

    /// <summary>
    ///     True when a prop stands in a doorway's way.
    /// </summary>
    /// <remarks>
    ///     A DOORWAY IS BLOCKED BY A PROP ON ITS OWN WALL, NOT BY ANY PROP NEAR IT. The first version of this
    ///     measured the prop's distance to the doorway's position and flagged anything within a metre, which
    ///     reported a shower standing at the far END of the door wall — beyond the door band, on the free run the
    ///     placer had correctly chosen — as "across the doorway". Presence on the wall is what matters, and the
    ///     wall is named by the prop's own facing.
    /// </remarks>
    private static bool InDoorway(in Bounds b, in RoomPropPlacement p, RoomScan.RoomCandidate room,
        GameObject root)
    {
        const float band = 0.7f;

        // The wall the prop FACES, from its yaw: local +Z is its front, so the wall it backs onto is the
        // direction its front points away from. Rounded, because a placement's yaw is exactly 0/90/180/270.
        var yaw = Mathf.Repeat(p.Yaw, 360f);
        var frontX = Mathf.Sin(yaw * Mathf.Deg2Rad);
        var frontZ = Mathf.Cos(yaw * Mathf.Deg2Rad);

        var facesX = Mathf.Abs(frontX) > 0.5f;
        var onward = facesX
            ? (frontX > 0f ? 1 : -1)
            : (frontZ > 0f ? 1 : -1);

        foreach (var door in room.Doorways)
        {
            var d = door.Position;

            // Which wall is this doorway in? It sits on the one whose coordinate is outside the interior.
            var onXWall = d.x < 0f || d.x > room.Interior.width;
            if (onXWall != facesX)
                continue;

            var doorOnMax = onXWall ? d.x > room.Interior.width : d.y > room.Interior.height;
            if ((onward > 0) != doorOnMax)
                continue;

            // Same wall. The prop blocks it when its span along the wall overlaps the doorway's span.
            var doorSpanLow = (onXWall ? d.y : d.x) - band;
            var doorSpanHigh = (onXWall ? d.y : d.x) + band;

            // The prop's own coordinates are room-local, so its span is compared there rather than in world.
            var propLow = onXWall ? p.Pivot.z : p.Pivot.x;
            var propHigh = propLow;

            // Half the extent along the wall, from the world AABB so a rotated prop is measured after rotation.
            var half = onXWall
                ? (b.max.z - b.min.z) * 0.5f
                : (b.max.x - b.min.x) * 0.5f;
            propLow -= half;
            propHigh += half;

            if (propHigh > doorSpanLow && propLow < doorSpanHigh)
                return true;
        }

        return false;
    }

    private static bool TryFindModule(IReadOnlyList<RoomPropModule> modules, in RoomPropPlacement p,
        out RoomPropModule found)
    {
        for (var i = 0; i < modules.Count; i++)
        {
            if (modules[i].Prefab != p.Prefab)
                continue;

            found = modules[i];
            return true;
        }

        found = default;
        return false;
    }

    private static string Describe(IReadOnlyList<RoomDoorway> doors)
    {
        var parts = new List<string>(doors.Count);
        foreach (var d in doors) parts.Add($"({d.Position.x:F2},{d.Position.y:F2})");
        return string.Join(", ", parts);
    }

    private static string DescribeW(IReadOnlyList<RoomWindow> windows)
    {
        var parts = new List<string>(windows.Count);
        foreach (var w in windows) parts.Add($"({w.Position.x:F2},{w.Position.y:F2})");
        return string.Join(", ", parts);
    }

    private static RoomPropPalette LoadPalette(string room)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var p = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(AssetDatabase.GUIDToAssetPath(guid));
            if (p != null && p.name.IndexOf(room, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return p;
        }

        return null;
    }

    private static void Write(StringBuilder sb)
    {
        var outPath = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "bathroom-placement.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log("[BathroomPlacementCheck] wrote " + outPath);
    }

    private static GeneratorSettings MakeSettings()
    {
        var lib = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset");

        var idx = 0;
        if (lib != null)
        {
            var templates = lib.GetTemplatesForLotType(Zombera.World.City.CityDistrictType.Residential);
            for (var i = 0; i < templates.Length; i++)
                if (templates[i] != null && templates[i].name == "Residential_1BR") idx = i;
        }

        return new GeneratorSettings
        {
            BuildingCategoryOverride = Zombera.World.City.CityDistrictType.Residential,
            UseManualGeneration = true,
            FloorCount = 1,
            GroundDoorCount = 1,
            FixedWidthCells = 4,
            FixedDepthCells = 6,
            MinRoomsPerFloor = 4,
            MaxRoomsPerFloor = 4,
            WindowChance = 0.5f,
            UseFixedRandomSeed = true,
            RandomSeed = 12345,
            SkipRoofAndCeiling = true,
            ArchetypeLibrary = lib,
            SelectedTemplateIndex = idx,
            GenerateProxyPrefab = false,
            KitConfig = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(
                "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset"),
            RoomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(
                "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset")
        };
    }
}
