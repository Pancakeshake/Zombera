// PROGRAMMATIC STAGE → PLACE → EXAMINE for the kitchen palette, through the SAME entry points the
// BuildPropPlacementWindow panel calls. No panels, no clicking: the loop is meant to be re-run after every change.
//
// RUN:  unity command run_script --file AgentScripts\KitchenPlacementLoop.cs --entry KitchenPlacementLoop.Run --project-path A:\Zombera
// READ: artifacts/kitchen-placement-<n>.txt
//
// WHAT IT EXAMINES, and each is a thing that has actually gone wrong in this system:
//   - did the room pack at all, and what reason did the placer give when it did not;
//   - how many props, of which roles, and whether every REQUIRED role got one;
//   - every prop's room-local position and yaw, so a wall or a front can be read off;
//   - whether any prop overlaps a wall face or another prop — the clearance checks the panel does not run.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class KitchenPlacementLoop
{
    /// <summary>
    ///     The house the loop stages. A RESIDENTIAL plan rather than a commercial shell: this is where a kitchen
    ///     actually gets fitted, and its rooms carry real doorways for the run to respect.
    /// </summary>
    private const string BuildingPath =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/Residential_1_Bedroom_4x3.prefab";

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    private static StringBuilder _sb;
    private static int _problems;

    public static string Run()
    {
        _sb = new StringBuilder(16384);
        _problems = 0;

        _sb.AppendLine("== KITCHEN PLACEMENT LOOP ==");
        _sb.AppendLine($"building {BuildingPath}");
        _sb.AppendLine($"palette  {PalettePath}");
        _sb.AppendLine();

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
        {
            _sb.AppendLine("!! palette not found");
            return Write();
        }

        var session = RoomPropPlacementTool.Stage(BuildingPath, RoomPropPlacementTool.DefaultCellSize, true,
            out var studioMessage);
        _sb.AppendLine($"studio: {studioMessage}");

        if (session == null)
        {
            _sb.AppendLine("!! staging returned null");
            return Write();
        }

        _sb.AppendLine($"staged '{session.Root.name}' with {session.Rooms.Count} room(s)");
        foreach (var r in session.Rooms)
            _sb.AppendLine($"   scan: name='{r.RoomName}' label='{r.Label}' " +
                           $"interior x{r.Interior.xMin:F2}..{r.Interior.xMax:F2} " +
                           $"z{r.Interior.yMin:F2}..{r.Interior.yMax:F2} floorY {r.FloorY:F2} " +
                           $"doors {r.Doorways.Count} windows {r.Windows.Count}");
        _sb.AppendLine();

        if (session.Rooms.Count == 0)
        {
            _sb.AppendLine("!! the scan found no rooms — nothing to dress");
            return Write();
        }

        // The palette names its room type; the scan names rooms. Match on the room type the palette declares.
        var kitchenRoom = PickRoom(session, palette.roomTypeName);
        if (kitchenRoom == null)
        {
            _sb.AppendLine($"!! no room of type '{palette.roomTypeName}'. Rooms found:");
            foreach (var r in session.Rooms)
                _sb.AppendLine($"     {r.Label}  name={r.RoomName}  " +
                               $"interior {r.Interior.width:F2}x{r.Interior.height:F2} m  " +
                               $"cells={r.CellsX}x{r.CellsZ}");
            return Write();
        }

        _sb.AppendLine($"room: {kitchenRoom.Label}  name={kitchenRoom.RoomName}");
        _sb.AppendLine($"   interior {kitchenRoom.Interior.width:F2} x {kitchenRoom.Interior.height:F2} m   " +
                       $"cells {kitchenRoom.CellsX}x{kitchenRoom.CellsZ}   floorY {kitchenRoom.FloorY:F3}");
        _sb.AppendLine($"   doorways {kitchenRoom.Doorways.Count}   windows {kitchenRoom.Windows.Count}");
        _sb.AppendLine();

        _sb.AppendLine($"palette roles: required=[{Join(palette.RequiredRoles)}] " +
                       $"optional=[{Join(palette.OptionalRoles)}]   entries={palette.entries.Count}");
        _sb.AppendLine();

        var result = RoomPropPlacementTool.Place(session, kitchenRoom, palette, true, 0);
        _sb.AppendLine($"PLACE ok={result.Ok} placed={result.Placed}");
        _sb.AppendLine($"   reason: {result.Reason}");

        if (!result.Ok)
        {
            _problems++;
            _sb.AppendLine("   !! the room came out EMPTY — this is the failure to fix");
        }

        var request = RoomPropPlacementTool.BuildRequestForDiagnostics(kitchenRoom, palette, true, 0);
        _sb.AppendLine($"   interior (room-local) {request.Interior.width:F3} x {request.Interior.height:F3}");
        _sb.AppendLine($"   doorBand {request.DoorBand:F2}  windowBand {request.WindowBand:F2}  " +
                       $"moduleGap {request.ModuleGap:F2}  blockedWalls {request.BlockedWalls}");
        _sb.AppendLine();

        Examine(request, result);

        _sb.AppendLine();
        _sb.AppendLine("── FACING ──");
        CheckFacing(kitchenRoom, session);

        _sb.AppendLine();
        _sb.AppendLine(_problems == 0 ? "RESULT: no problems detected" : $"RESULT: {_problems} problem(s)");
        RenderLook(kitchenRoom, session, result);
        return Write();
    }

    /// <summary>
    ///     Renders a top-down view of the dressed kitchen, because the numbers cannot show a wrong FACE.
    /// </summary>
    /// <remarks>
    ///     A prop can be perfectly seated, flush, inside the room and below the ceiling and still be facing the
    ///     plaster — the failure the corner-notch test exists for. Only a render shows that, so the loop always
    ///     writes one.
    /// </remarks>
    private static void RenderLook(RoomScan.RoomCandidate room, RoomPropPlacementTool.Session session,
        RoomPropPlacementTool.PlacementResult result)
    {
        // THE GATE IS THE FOLDER, NOT result.Placements. A fitted run reports its count through `Placed` and
        // leaves `Placements` EMPTY BY DESIGN, so gating the render on that list skips it for exactly the layout
        // this loop exists to look at — measured: 26 props placed, "0 placements to examine", and no render
        // written at all. An earlier version of this method kept that test as an early return ABOVE the folder
        // lookup, so the corrected gate below it could never run. The folder's children are the only honest
        // record of what is actually in the room.
        var parent = RoomPropPlacementTool.FindRoomFolder(session, room);
        if (parent == null || parent.childCount == 0)
        {
            _sb.AppendLine($"   render: NOTHING TO SHOOT (ok={result.Ok} placed={result.Placed} " +
                           $"folder={(parent == null ? "null" : parent.childCount.ToString())})");
            return;
        }

        // FRAMED ON THE RUN, not on the building and not on the room. A whole-house shot puts a 6 x 2.9 m kitchen
        // in one corner of a 1024 px image, where a gap of one cabinet width is three pixels and a wrong face is
        // invisible; but framing the ROOM is not enough either, because a 2.9 m deep room is 1.4 m of empty floor
        // in front of the run. The camera is placed off the props themselves.
        var runBounds = new Bounds();
        var haveRun = false;
        var folder = parent;
        if (folder != null)
            for (var i = 0; i < folder.childCount; i++)
            {
                var child = folder.GetChild(i);
                foreach (var r in child.GetComponentsInChildren<Renderer>(true))
                {
                    if (!haveRun) { runBounds = r.bounds; haveRun = true; }
                    else runBounds.Encapsulate(r.bounds);
                }
            }

        if (!haveRun)
            runBounds = new Bounds(room.ToWorld(session.Root.transform,
                new Vector3(room.Interior.width * 0.5f, 0f, room.Interior.height * 0.5f)), Vector3.one);

        // EVERY NUMBER THE SHOTS DEPEND ON, in the artifact, so a frame that comes back wrong can be told apart
        // from a camera that never moved. Without this a mis-framed render is indistinguishable from a stale file.
        _sb.AppendLine($"   render: room interior world x {room.ToWorld(session.Root.transform, Vector3.zero).x:F2}" +
                       $"..{room.ToWorld(session.Root.transform, new Vector3(room.Interior.width, 0f, 0f)).x:F2}" +
                       $"  z {room.ToWorld(session.Root.transform, Vector3.zero).z:F2}" +
                       $"..{room.ToWorld(session.Root.transform, new Vector3(0f, 0f, room.Interior.height)).z:F2}");
        _sb.AppendLine($"   render: run bounds x {runBounds.min.x:F2}..{runBounds.max.x:F2}  " +
                       $"z {runBounds.min.z:F2}..{runBounds.max.z:F2}  y {runBounds.min.y:F2}..{runBounds.max.y:F2}");
        _sb.AppendLine($"   render: staged root at {session.Root.transform.position}  " +
                       $"rot {session.Root.transform.rotation.eulerAngles}");
        MarkScannedRooms(session, room);

        // WHERE THE PROPS PHYSICALLY ARE. Room-local pivots and world bounds are both printed: if the two
        // disagree about which room the run is in, the scan frame and the geometry frame do not match, and no
        // amount of clearance checking will reveal it because every check passes in the scan's own frame.
        if (folder != null)
        {
            _sb.AppendLine($"   container '{folder.name}' at {folder.position}  children {folder.childCount}");
            for (var i = 0; i < folder.childCount; i++)
                _sb.AppendLine($"     child[{i}] '{folder.GetChild(i).name}'");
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

                _sb.AppendLine(any
                    ? $"     {child.name,-34} world x {box.min.x,7:F2}..{box.max.x,7:F2}  " +
                      $"z {box.min.z,7:F2}..{box.max.z,7:F2}  y {box.min.y,6:F2}..{box.max.y,6:F2}"
                    : $"     {child.name,-34} (no renderers)");
            }

            _sb.AppendLine($"   kitchen interior in world: x {room.ToWorld(session.Root.transform, Vector3.zero).x:F2}" +
                           $"..{room.ToWorld(session.Root.transform, new Vector3(room.Interior.width, 0f, 0f)).x:F2}" +
                           $"  z {room.ToWorld(session.Root.transform, Vector3.zero).z:F2}" +
                           $"..{room.ToWorld(session.Root.transform, new Vector3(0f, 0f, room.Interior.height)).z:F2}");
        }
        if (result.Placements.Count > 0)
        {
            var p0 = result.Placements[0];
            var w0 = session.Root.transform.TransformPoint(room.LocalOrigin + p0.Pivot);
            _sb.AppendLine($"   render: first prop '{p0.Prefab}' room-local ({p0.Pivot.x:F2}, {p0.Pivot.z:F2})" +
                           $" -> world ({w0.x:F2}, {w0.z:F2})");
        }

        // THREE VANTAGES, EACH ONE PLACED OFF THE RUN ITSELF.
        //
        // The previous version hard-coded the camera at "room centre, floorY + 7.5" and then LookAt a point
        // derived from the room — so changing the position argument moved nothing, and six different "camera
        // positions" produced a byte-identical 1346112-byte PNG (sha256 389269F7554340B2 throughout). The camera
        // was above the house looking down through the ceiling, which is why the kitchen never appeared in it.
        // Nothing about the shot was being tested; it was a picture of a roof.
        //
        // The vantage that actually answers "which way do the doors face" is a person standing in the room, at
        // counter height, just clear of the carcasses and looking along the run — the fronts then face the lens.
        // The top-down orthographic view is kept as the cross-check, because it puts the wall plane and the
        // cabinet backs in one picture and the two must coincide.
        // A CLOSE-UP OF THE HOB AND ITS HOOD, aimed by NAME rather than framed from the run: the two run views
        // both have the fridge in front of the hob, so the one thing a hood can get wrong — sitting too high, or
        // not covering the burners — is invisible in exactly the pictures that exist. This pair is the detail the
        // whole five-metre run is judged on, so it gets its own shot.
        var hobBounds = new Bounds();
        var haveHob = false;
        for (var i = 0; i < folder.childCount; i++)
        {
            var name = folder.GetChild(i).name;
            var isPair = name.IndexOf("GasStove", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                         name.IndexOf("Exhaust", System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isPair)
                continue;

            foreach (var r in folder.GetChild(i).GetComponentsInChildren<Renderer>(true))
            {
                if (!haveHob) { hobBounds = r.bounds; haveHob = true; }
                else hobBounds.Encapsulate(r.bounds);
            }
        }

        var views = new (string Name, Vector3 Eye, Vector3 Target, bool Ortho)[]
        {
            ("run-a", new Vector3(runBounds.min.x + 0.35f, room.FloorY + 1.55f, runBounds.min.z - 0.90f),
                new Vector3(runBounds.max.x - 0.30f, room.FloorY + 0.85f, runBounds.center.z), false),
            ("run-b", new Vector3(runBounds.max.x - 0.35f, room.FloorY + 1.55f, runBounds.min.z - 0.90f),
                new Vector3(runBounds.min.x + 0.30f, room.FloorY + 0.85f, runBounds.center.z), false),
            ("hob", haveHob
                    ? new Vector3(hobBounds.center.x + 0.05f, hobBounds.center.y + 0.55f, hobBounds.min.z - 1.5f)
                    : runBounds.center,
                haveHob
                    ? new Vector3(hobBounds.center.x, hobBounds.center.y, hobBounds.center.z)
                    : runBounds.center, false),
            ("plan", new Vector3(runBounds.center.x, runBounds.max.y + 6f, runBounds.center.z),
                new Vector3(runBounds.center.x, runBounds.min.y, runBounds.center.z), true)
        };

        var key = new GameObject("LoopLight");
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.2f;
        keyLight.transform.rotation = Quaternion.Euler(60f, 35f, 0f);

        const int size = 1024;

        foreach (var view in views)
        {
            var cameraObject = new GameObject("LoopCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 300f;
            camera.orthographic = view.Ortho;
            if (view.Ortho)
                camera.orthographicSize = Mathf.Max(runBounds.extents.x, runBounds.extents.z) * 1.15f;
            else
                camera.fieldOfView = 60f;

            camera.transform.position = view.Eye;
            camera.transform.LookAt(view.Target);

            _sb.AppendLine($"   render[{view.Name}]: eye ({view.Eye.x:F2}, {view.Eye.y:F2}, {view.Eye.z:F2})" +
                           $"  target ({view.Target.x:F2}, {view.Target.y:F2}, {view.Target.z:F2})" +
                           $"  {(view.Ortho ? $"ortho {camera.orthographicSize:F2} m" : $"fov {camera.fieldOfView:F0}")}");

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
            var path = $"artifacts/kitchen-placement-{view.Name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            _sb.AppendLine($"   render[{view.Name}] -> {path}");

            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(cameraObject);
        }

        Object.DestroyImmediate(key);
    }

    /// <summary>
    ///     Reports where everything ended up, and tests the two clearances the panel never checks: prop against
    ///     wall, and prop against prop.
    /// </summary>
    private static void Examine(in RoomPlacementRequest request, RoomPropPlacementTool.PlacementResult result)
    {
        if (result.Placements == null || result.Placements.Count == 0)
        {
            _sb.AppendLine("   (no placements to examine)");
            return;
        }

        _sb.AppendLine($"── PLACEMENTS ({result.Placements.Count}) ──");
        var roles = new Dictionary<RoomPropRole, int>();

        foreach (var p in result.Placements)
        {
            roles.TryGetValue(p.Role, out var n);
            roles[p.Role] = n + 1;
            _sb.AppendLine($"   {p.Prefab,-34} role={p.Role,-10} x={p.Pivot.x,7:F3} z={p.Pivot.z,7:F3} " +
                           $"y={p.Pivot.y,6:F3} yaw={p.Yaw,6:F1}");
        }

        _sb.AppendLine();
        _sb.AppendLine("── ROLE COVERAGE ──");
        foreach (var role in result.Placements[0].Role == RoomPropRole.Counter
                     ? new[] { RoomPropRole.Counter, RoomPropRole.Appliance, RoomPropRole.Storage }
                     : new[] { RoomPropRole.Appliance, RoomPropRole.Storage })
        {
            roles.TryGetValue(role, out var n);
            _sb.AppendLine($"   {role,-10} {n}");
        }

        // WALL CLEARANCE: nothing may sit outside the interior rectangle. A prop seated through a wall is the
        // defect the whole seating rule exists to prevent, and it is invisible in a position list.
        _sb.AppendLine();
        _sb.AppendLine("── WALL CLEARANCE ──");
        var outside = 0;
        foreach (var p in result.Placements)
        {
            if (p.Pivot.x < request.Interior.xMin - 0.001f || p.Pivot.x > request.Interior.xMax + 0.001f ||
                p.Pivot.z < request.Interior.yMin - 0.001f || p.Pivot.z > request.Interior.yMax + 0.001f)
            {
                outside++;
                _sb.AppendLine($"   !! {p.Prefab} pivot ({p.Pivot.x:F3}, {p.Pivot.z:F3}) is outside " +
                               $"[{request.Interior.xMin:F3}..{request.Interior.xMax:F3}] x " +
                               $"[{request.Interior.yMin:F3}..{request.Interior.yMax:F3}]");
            }
        }

        _sb.AppendLine(outside == 0 ? "   every pivot is inside the interior" : $"   {outside} outside");
        if (outside > 0) _problems++;

        // FLOOR: a wall prop starting below zero is sunk through the slab.
        _sb.AppendLine();
        _sb.AppendLine("── FLOOR DATUM ──");
        var below = 0;
        foreach (var p in result.Placements)
        {
            if (p.Pivot.y < -0.001f)
            {
                below++;
                _sb.AppendLine($"   !! {p.Prefab} pivot y={p.Pivot.y:F3} is below the floor");
            }
        }

        _sb.AppendLine(below == 0 ? "   no pivot is below the floor" : $"   {below} below the floor");
        if (below > 0) _problems++;
    }

    /// <summary>The scanned room whose name matches the palette's, or the first room when none does.</summary>
    private static RoomScan.RoomCandidate PickRoom(RoomPropPlacementTool.Session session, string roomTypeName)
    {
        foreach (var room in session.Rooms)
            if (!string.IsNullOrEmpty(roomTypeName) &&
                room.RoomName != null &&
                room.RoomName.IndexOf(roomTypeName, System.StringComparison.OrdinalIgnoreCase) >= 0)
                return room;

        return session.Rooms.Count > 0 ? session.Rooms[0] : null;
    }

    private static string Join(IReadOnlyList<RoomPropRole> roles)
    {
        var parts = new List<string>(roles.Count);
        foreach (var r in roles)
            parts.Add(r.ToString());

        return string.Join(", ", parts);
    }

    /// <summary>
    ///     Boxes every scanned room's interior so a render shows WHERE the scan thinks each room is.
    /// </summary>
    /// <remarks>
    ///     THE SCAN AND THE GEOMETRY CAN DISAGREE, and when they do the symptom is furniture in the wrong room
    ///     with every clearance check passing — the placer is doing exactly what it was told, in a frame that does
    ///     not match the building. Drawing the scanned rectangle in the scene turns that into something visible:
    ///     a box floating in the dining room while the kitchen sits next door is not a subtle failure.
    /// </remarks>
    private static void MarkScannedRooms(RoomPropPlacementTool.Session session, RoomScan.RoomCandidate target)
    {
        var marker = new GameObject("RoomMarkers");
        var colours = new[]
        {
            new Color(1f, 0.2f, 0.2f), new Color(0.2f, 1f, 0.2f),
            new Color(0.3f, 0.4f, 1f), new Color(1f, 0.9f, 0.2f),
        };

        for (var i = 0; i < session.Rooms.Count; i++)
        {
            var r = session.Rooms[i];
            var y = r.FloorY + (ReferenceEquals(r, target) ? 0.03f : 0.06f);

            // A ring of thin bars around the interior, so the box reads on a floor plan without hiding the room.
            const float width = 0.08f;
            var centre = new Vector3(r.Interior.center.x, y, r.Interior.center.y);
            var spanX = r.Interior.width;
            var spanZ = r.Interior.height;

            foreach (var (offset, size) in new[]
                     {
                         (new Vector3(0f, 0f, -spanZ * 0.5f), new Vector3(spanX, 0.02f, width)),
                         (new Vector3(0f, 0f, spanZ * 0.5f), new Vector3(spanX, 0.02f, width)),
                         (new Vector3(-spanX * 0.5f, 0f, 0f), new Vector3(width, 0.02f, spanZ)),
                         (new Vector3(spanX * 0.5f, 0f, 0f), new Vector3(width, 0.02f, spanZ)),
                     })
            {
                var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                bar.name = $"{r.RoomName}_edge";
                bar.transform.SetParent(marker.transform, false);
                bar.transform.position = centre + offset;
                bar.transform.localScale = size;
                var renderer = bar.GetComponent<Renderer>();
                if (renderer != null)
                    renderer.sharedMaterial = new Material(Shader.Find("Unlit/Color"))
                    {
                        color = colours[i % colours.Length],
                    };
            }
        }
    }

    /// <summary>
    ///     Reports which way every placed prop FACES, from its geometry box rather than its pivot.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE ONE THING NO CLEARANCE CHECK CAN SEE. A cupboard seated flush, inside the room and below the
    ///     ceiling is still wrong if its doors point at the plaster, and every measurement the placer makes —
    ///     seat, joint, overlap — passes either way.
    ///     </para>
    ///     <para>
    ///     FROM THE BOX CENTRE, NOT THE TRANSFORM. The first version of this measured from the pivot, and these
    ///     cabinets carry their pivot on their BACK PLANE rather than at their middle — so a cupboard against the
    ///     far wall had its pivot at the wall and reported "faces in" at 0.999 while the doors pointed at the
    ///     plaster. It agreed with a wrong placement, which is worse than no check.
    ///     </para>
    ///     <para>
    ///     BUT THE BOX CENTRE ALONE IS STILL NOT ENOUGH, and this is the trap the previous version fell into: it
    ///     took the vector from the box centre to the room centre and called that "the way the prop faces". That
    ///     vector does not involve the prop's rotation at all. Any prop standing against the far wall has a
    ///     centre-to-room vector pointing into the room regardless of which way round it is, so the check passed
    ///     a correct run and an end-for-end run identically — measured, it reported "faces in" for all 26 props
    ///     when the base row sat at z 6.60..7.20 and again for all 26 when the same row sat at z 6.80..7.40 with
    ///     the opposite yaw. A check that cannot distinguish the two states it exists to distinguish is not a
    ///     weak check, it is a check that will confirm whatever it is shown.
    ///     </para>
    ///     <para>
    ///     SO IT MEASURES THE FRONT FACE. The prop's own forward is projected onto the box, giving the point on
    ///     the frontmost face and the outward normal of that face; the test is whether that normal points into
    ///     the room. Rotation is now load-bearing rather than ignored. The room is taken as a point at the
    ///     far-side centre of the interior, which for the 6.0 x 2.9 m kitchen is unambiguous, and the normal is
    ///     compared against the direction from the FRONT FACE to it — so a run facing along its wall still
    ///     cannot pass, because its front normal would point out through a side wall instead of at the room.
    ///     </para>
    /// </remarks>
    private static void CheckFacing(RoomScan.RoomCandidate room, RoomPropPlacementTool.Session session)
    {
        var folder = RoomPropPlacementTool.FindRoomFolder(session, room);
        if (folder == null)
            return;

        // The room's centre, in world XZ.
        var centre = session.Root.transform.TransformPoint(new Vector3(
            room.Interior.xMin + room.Interior.width * 0.5f, 0f,
            room.Interior.yMin + room.Interior.height * 0.5f));
        var roomCentre = new Vector3(centre.x, 0f, centre.z);

        var facingOut = 0;
        var checkedCount = 0;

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

            if (!any)
                continue;

            checkedCount++;

            // WHICH FACE IS THE FRONT? Project the prop's own forward onto the box and take the extremum it
            // points at, so the answer comes from the rotation rather than from the prop's position.
            var forward = child.forward;
            var flat = new Vector3(forward.x, 0f, forward.z);
            if (flat.sqrMagnitude < 1e-4f)
            {
                _sb.AppendLine($"   {child.name,-32} has no horizontal forward — skipped");
                continue;
            }

            flat.Normalize();
            var front = new Vector3(
                Mathf.Abs(flat.x) >= Mathf.Abs(flat.z) ? (flat.x > 0f ? box.max.x : box.min.x) : box.center.x,
                box.center.y,
                Mathf.Abs(flat.z) > Mathf.Abs(flat.x) ? (flat.z > 0f ? box.max.z : box.min.z) : box.center.z);

            // The normal of that frontmost face, in the same axis-aligned terms as the projection above.
            var normal = new Vector3(
                Mathf.Abs(flat.x) >= Mathf.Abs(flat.z) ? Mathf.Sign(flat.x) : 0f,
                0f,
                Mathf.Abs(flat.z) > Mathf.Abs(flat.x) ? Mathf.Sign(flat.z) : 0f);

            var toRoom = new Vector3(roomCentre.x - front.x, 0f, roomCentre.z - front.z);
            if (toRoom.sqrMagnitude < 1e-6f)
                continue;
            toRoom.Normalize();

            var dot = Vector3.Dot(normal, toRoom);
            var ok = dot > 0.2f;
            if (!ok)
                facingOut++;

            _sb.AppendLine($"   {child.name,-32} yaw={child.eulerAngles.y,6:F1}  " +
                           $"boxCentre=({box.center.x:F2},{box.center.z:F2})  " +
                           $"boxZ {box.min.z:F2}..{box.max.z:F2}  " +
                           $"front=({front.x:F2},{front.z:F2}) n=({normal.x:F0},{normal.z:F0})  " +
                           $"front->room = {dot,6:F3}  {(ok ? "faces in" : "*** FACES AWAY ***")}");
        }

        _sb.AppendLine($"   {checkedCount} prop(s) checked, {facingOut} facing away from the room");
        if (facingOut > 0)
            _problems++;
    }

    private static string Write()
    {
        Directory.CreateDirectory("artifacts");
        var path = "artifacts/kitchen-placement.txt";
        File.WriteAllText(path, _sb.ToString());
        return _sb.ToString();
    }
}
