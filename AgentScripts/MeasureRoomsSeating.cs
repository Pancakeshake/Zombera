using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     READ-ONLY room audit: every room of the building staged in Prop Studio, measured against THAT ROOM's
///     own volume rectangle and its MEASURED wall faces.
/// </summary>
/// <remarks>
///     <para>
///     WHY THIS EXISTS RATHER THAN A PLACEMENT RUN. <c>PlacementHarness</c> measures one room by PLACING it
///     first, which overwrites whatever was in that room. The question here is the opposite one — what did
///     the EXISTING furniture do — so this adopts the staged building
///     (<see cref="RoomPropPlacementTool.Adopt"/>, which touches nothing) and measures the props that are
///     already there.
///     </para>
///     <para>
///     THE FRAME IS THE POINT, and it is not the room folder. A room folder is CENTRED on its room, so a
///     folder-local position says nothing about which wall a prop is against. Every number below is
///     measured in the room's own frame — origin at the MEASURED interior's (xMin, zMin) corner, floor at the
///     PROBED floor surface — because the volume's bounds are a floor plan and the plaster can stand a
///     decimetre inside them (see <c>RoomWallProbe</c>).
///     </para>
///     <para>
///     Columns, all in metres:
///     <list type="bullet">
///     <item><description><c>floorClr</c> — prop's lowest geometry minus the floor surface. 0.000 = seated.</description></item>
///     <item><description><c>-X/+X/-Z/+Z</c> — signed gap from each MEASURED wall face. Negative = inside the wall.</description></item>
///     <item><description><c>wallGap</c> — the smallest of the four, i.e. the distance to the nearest wall.</description></item>
///     <item><description><c>contact</c> — which wall that is.</description></item>
///     <item><description><c>aim</c> — the wall the prop's yaw turns its back to (needs a palette entry).</description></item>
///     </list>
///     </para>
/// </remarks>
public static class MeasureRoomsSeating
{
    /// <summary>Wall order used by every table here: -X, +X, -Z, +Z.</summary>
    private static readonly string[] Walls = { "-X", "+X", "-Z", "+Z" };

    /// <summary>A prop seated within this of the floor counts as on the floor.</summary>
    private const float FloorTolerance = 0.005f;

    /// <summary>A prop whose nearest wall gap is at most this counts as back-against-the-wall.</summary>
    private const float TouchGap = 0.060f;

    public static string Run()
    {
        var sb = new StringBuilder(16384);

        if (!PropStudioScene.IsOpen)
            return "REFUSED: Prop Studio is not the active scene, so nothing is staged to measure.";

        var staged = FindDressedRoot();
        if (staged == null)
            return "REFUSED: Prop Studio holds no building root with a '" +
                   RoomObjectHierarchy.RootName + "' container.";

        // ADOPT, never Stage: staging would instantiate a second copy at the same origin, and this script
        // must not disturb work that is already in the studio.
        var session = RoomPropPlacementTool.Adopt(staged, RoomPropPlacementTool.DefaultCellSize);
        if (session?.Root == null)
            return "REFUSED: adopt returned no session.";

        var root = session.Root.transform;
        var palettes = LoadPalettesByRoomType();

        sb.AppendLine("READ-ONLY ROOM AUDIT - nothing was placed, moved or discarded.");
        sb.AppendLine($"ADOPTED   '{staged.name}'   rooms={session.Rooms.Count}   " +
                      $"dressedRooms={CountRoomFolders(staged.transform.Find(RoomObjectHierarchy.RootName))}   " +
                      $"source={SourcePath(staged)}");
        sb.AppendLine($"RULES     on the floor = |floorClr| <= {FloorTolerance:F3};  " +
                      $"against a wall = 0 <= wallGap <= {TouchGap:F3}.");
        sb.AppendLine();

        var summary = new Dictionary<string, RoomTally>();
        var first = true;

        foreach (var room in session.Rooms)
        {
            var box = MeasureRoom(room, root);

            if (!first)
                sb.AppendLine();
            first = false;

            sb.AppendLine($"=== {room.Label}   cells={room.CellsX}x{room.CellsZ}   " +
                          $"doors={room.Doorways.Count} windows={room.Windows.Count}");

            // THE TWO RECTANGLES, printed because the difference is invisible in the scene: nothing draws the
            // volume bound, so a prop buried in plaster looks identical to one 20 mm off it.
            if (room.Volume != null)
            {
                var vMin = room.Volume.boundsMin;
                var vMax = room.Volume.boundsMax;
                sb.AppendLine($"    volume    x=[{vMin.x,8:F3}..{vMax.x,8:F3}]  z=[{vMin.z,8:F3}..{vMax.z,8:F3}]");
                sb.AppendLine($"    MEASURED  x=[{box.MinX,8:F3}..{box.MaxX,8:F3}]  z=[{box.MinZ,8:F3}..{box.MaxZ,8:F3}]" +
                              $"  ({box.Width:F3} x {box.Depth:F3} m)  floorY={box.FloorY:F3}" +
                              Insets(room));
            }
            else
            {
                sb.AppendLine($"    MEASURED  x=[{box.MinX,8:F3}..{box.MaxX,8:F3}]  z=[{box.MinZ,8:F3}..{box.MaxZ,8:F3}]" +
                              $"  floorY={box.FloorY:F3}");
            }

            var container = RoomPropPlacementTool.FindRoomFolder(session, room);
            if (container == null)
            {
                sb.AppendLine("    NO ROOM FOLDER - nothing has been placed in this room.");
                continue;
            }

            var props = CollectProps(container, root);
            var modules = ModulesFor(palettes, room.RoomName);

            sb.AppendLine($"    folder    {container.name}   placedProps={props.Count}");
            sb.AppendLine("    prop                        yaw   floorClr    wallGap  contact      -X      +X      -Z      +Z  " +
                          "mnt  verdict");

            var tally = Tally(summary, room.RoomName);

            foreach (var p in props)
            {
                var floorClr = p.Bounds.min.y - box.FloorY;
                var clearance = new float[Walls.Length];
                for (var i = 0; i < Walls.Length; i++)
                    clearance[i] = WallClearance(p.Bounds, box, i);

                var contact = NearestWall(clearance);
                var wallGap = clearance[contact];

                var module = FindModule(modules, p.Name);
                var mounted = module.IsValid && module.MountHeight > 0f;
                var aim = module.IsValid ? WallFromYaw(p.Yaw, module.FrontIsNegativeZ) : null;

                var verdict = Verdict(floorClr, wallGap, mounted, aim, Walls[contact]);
                Count(tally, verdict);

                sb.AppendLine($"    {Short(p.Name),-24} {p.Yaw,4:F0}  {floorClr,8:F3}  {wallGap,9:F3}  " +
                              $"{Walls[contact],7}  {clearance[0],7:F3} {clearance[1],7:F3} " +
                              $"{clearance[2],7:F3} {clearance[3],7:F3}  " +
                              $"{(mounted ? "yes" : " - "),3}  {verdict}");
            }
        }

        AppendSummary(sb, summary);
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    // ── Classification ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    ///     What one prop is doing, in the terms the seating rule is stated in: is it on the floor, and is it
    ///     against a wall.
    /// </summary>
    /// <remarks>
    ///     A BREACH IS REPORTED FIRST, because it is the only outcome that is never a layout decision. After
    ///     that the order is floor then wall: a prop standing in the middle of the room at the right height is
    ///     a different finding from one hovering at the right distance off a wall.
    /// </remarks>
    private static string Verdict(float floorClr, float wallGap, bool wallMounted, string aim, string contact)
    {
        if (wallGap < -FloorTolerance)
            return "THROUGH " + contact;
        if (floorClr < -FloorTolerance)
            return wallMounted ? "mounted, low" : "SUNKEN into the floor";
        if (wallMounted)
            return "wall clutter (mounted)";
        if (floorClr > FloorTolerance)
            return $"FLOATING {floorClr:F3} above the floor";
        if (wallGap <= TouchGap)
            return aim == null || aim == contact ? "on floor, back to " + contact
                                                 : $"on floor, back to {contact} but aimed {aim}";

        return $"FREESTANDING (nearest wall {contact}, {wallGap:F3} away)";
    }

    /// <summary>Per-room-type counts, so the rule can be read as a proportion rather than a wall of rows.</summary>
    private sealed class RoomTally
    {
        internal int Total;
        internal int AgainstWall;
        internal int Freestanding;
        internal int NotOnFloor;
        internal readonly List<string> FreestandingNames = new(8);
        internal readonly List<string> NotOnFloorNames = new(8);
        internal readonly List<string> Breaches = new(8);
    }

    private static RoomTally Tally(Dictionary<string, RoomTally> map, string roomType)
    {
        var key = string.IsNullOrEmpty(roomType) ? "(unnamed)" : roomType;
        if (!map.TryGetValue(key, out var tally))
        {
            tally = new RoomTally();
            map[key] = tally;
        }

        return tally;
    }

    private static void Count(RoomTally tally, string verdict)
    {
        tally.Total++;

        if (verdict.StartsWith("THROUGH", System.StringComparison.Ordinal))
        {
            tally.Breaches.Add(verdict);
            return;
        }

        if (verdict.StartsWith("on floor", System.StringComparison.Ordinal))
            tally.AgainstWall++;
        else if (verdict.StartsWith("FREESTANDING", System.StringComparison.Ordinal))
        {
            tally.Freestanding++;
            tally.FreestandingNames.Add(verdict);
        }

        if (verdict.StartsWith("FLOATING", System.StringComparison.Ordinal) ||
            verdict.StartsWith("SUNKEN", System.StringComparison.Ordinal))
        {
            tally.NotOnFloor++;
            tally.NotOnFloorNames.Add(verdict);
        }
    }

    private static void AppendSummary(StringBuilder sb, Dictionary<string, RoomTally> map)
    {
        sb.AppendLine();
        sb.AppendLine("SUMMARY by room type");
        sb.AppendLine("roomType           props  againstWall  freestanding  offFloor  breaches");

        var keys = new List<string>(map.Keys);
        keys.Sort(System.StringComparer.Ordinal);

        foreach (var key in keys)
        {
            var t = map[key];
            sb.AppendLine($"{key,-18} {t.Total,5}  {t.AgainstWall,11}  {t.Freestanding,12}  " +
                          $"{t.NotOnFloor,8}  {t.Breaches.Count,8}");

            for (var i = 0; i < t.FreestandingNames.Count; i++)
                sb.AppendLine($"      freestanding: {t.FreestandingNames[i]}");
            for (var i = 0; i < t.NotOnFloorNames.Count; i++)
                sb.AppendLine($"      off floor:    {t.NotOnFloorNames[i]}");
            for (var i = 0; i < t.Breaches.Count; i++)
                sb.AppendLine($"      BREACH:       {t.Breaches[i]}");
        }
    }

    // ── Geometry, copied in frame from PlacementHarness so the two agree ─────────────────────────

    /// <summary>The room's world footprint and floor, from the MEASURED interior rather than the volume.</summary>
    private readonly struct RoomBox
    {
        internal readonly float MinX;
        internal readonly float MaxX;
        internal readonly float MinZ;
        internal readonly float MaxZ;
        internal readonly float FloorY;

        internal RoomBox(float minX, float maxX, float minZ, float maxZ, float floorY)
        {
            MinX = minX;
            MaxX = maxX;
            MinZ = minZ;
            MaxZ = maxZ;
            FloorY = floorY;
        }

        internal float Width => MaxX - MinX;
        internal float Depth => MaxZ - MinZ;
    }

    private readonly struct Prop
    {
        internal readonly string Name;
        internal readonly Bounds Bounds;
        internal readonly float Yaw;

        internal Prop(string name, Bounds bounds, float yaw)
        {
            Name = name;
            Bounds = bounds;
            Yaw = yaw;
        }
    }

    /// <summary>
    ///     The room's world rectangle from all four corners, so a rotated staged root is still measured
    ///     correctly — origin-plus-size is only right while the root is unrotated.
    /// </summary>
    private static RoomBox MeasureRoom(RoomScan.RoomCandidate room, Transform root)
    {
        var w = room.Interior.width;
        var h = room.Interior.height;

        var a = room.ToWorld(root, Vector3.zero);
        var b = room.ToWorld(root, new Vector3(w, 0f, 0f));
        var c = room.ToWorld(root, new Vector3(0f, 0f, h));
        var d = room.ToWorld(root, new Vector3(w, 0f, h));

        return new RoomBox(
            Mathf.Min(Mathf.Min(a.x, b.x), Mathf.Min(c.x, d.x)),
            Mathf.Max(Mathf.Max(a.x, b.x), Mathf.Max(c.x, d.x)),
            Mathf.Min(Mathf.Min(a.z, b.z), Mathf.Min(c.z, d.z)),
            Mathf.Max(Mathf.Max(a.z, b.z), Mathf.Max(c.z, d.z)),
            room.FloorY);
    }

    /// <summary>
    ///     The objects the placer placed: the room folder's OWN children.
    /// </summary>
    /// <remarks>
    ///     A descendant of a placed object is the prefab's own build at offsets its author chose, so it is not
    ///     a placement decision and measuring it invents expectations no rule can act on. The subtree's
    ///     renderers ARE unioned, so a prop whose meshes live under a model node still measures by its real
    ///     extents.
    /// </remarks>
    private static List<Prop> CollectProps(Transform container, Transform root)
    {
        var props = new List<Prop>(16);

        foreach (Transform child in container)
        {
            var bounds = BoundsOf(child);
            if (bounds == null)
                continue;

            props.Add(new Prop(child.name, bounds.Value, LocalYaw(child, root)));
        }

        return props;
    }

    private static Bounds? BoundsOf(Transform t)
    {
        var renderers = t.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return null;

        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds;
    }

    private static float LocalYaw(Transform t, Transform root) =>
        (Quaternion.Inverse(root.rotation) * t.rotation).eulerAngles.y;

    /// <summary>Signed gap from one wall's MEASURED face; negative means the geometry is through it.</summary>
    private static float WallClearance(Bounds b, in RoomBox box, int wallIndex)
    {
        switch (wallIndex)
        {
            case 0: return b.min.x - box.MinX;
            case 1: return box.MaxX - b.max.x;
            case 2: return b.min.z - box.MinZ;
            default: return box.MaxZ - b.max.z;
        }
    }

    /// <summary>
    ///     The wall the prop is physically against: the smallest SIGNED clearance. Using the smallest
    ///     absolute value instead reports a prop 0.39 m through one wall as sitting against another whose
    ///     gap merely happened to be smaller in magnitude.
    /// </summary>
    private static int NearestWall(float[] clearance)
    {
        var best = 0;
        for (var i = 1; i < clearance.Length; i++)
            if (clearance[i] < clearance[best])
                best = i;

        return best;
    }

    /// <summary>The wall a prop turns its back to, from its yaw plus its own front datum.</summary>
    private static string WallFromYaw(float yaw, bool frontIsNegativeZ)
    {
        var rad = (frontIsNegativeZ ? yaw + 180f : yaw) * Mathf.Deg2Rad;
        var nx = Mathf.Sin(rad);
        var nz = Mathf.Cos(rad);

        if (Mathf.Abs(nx) >= Mathf.Abs(nz))
            return nx > 0f ? "-X" : "+X";

        return nz > 0f ? "-Z" : "+Z";
    }

    private static string Insets(RoomScan.RoomCandidate room)
    {
        var insets = room.WallInsets;
        if (insets == null)
            return "   insets=unmeasured";

        return $"   insets(-X {insets[3]:F3}, +X {insets[1]:F3}, -Z {insets[0]:F3}, +Z {insets[2]:F3})";
    }

    // ── Palette lookup, so "mounted" and the aim come from authored data ─────────────────────────

    private static Dictionary<string, RoomPropPalette> LoadPalettesByRoomType()
    {
        var map = new Dictionary<string, RoomPropPalette>(System.StringComparer.OrdinalIgnoreCase);

        foreach (var guid in AssetDatabase.FindAssets("t:RoomPropPalette"))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(path);
            if (palette == null || string.IsNullOrEmpty(palette.roomTypeName))
                continue;

            map[palette.roomTypeName] = palette;
        }

        return map;
    }

    private static IReadOnlyList<RoomPropModule> ModulesFor(
        Dictionary<string, RoomPropPalette> palettes, string roomTypeName)
    {
        if (string.IsNullOrEmpty(roomTypeName))
            return System.Array.Empty<RoomPropModule>();

        return palettes.TryGetValue(roomTypeName, out var palette)
            ? palette.BuildModules()
            : System.Array.Empty<RoomPropModule>();
    }

    private static RoomPropModule FindModule(IReadOnlyList<RoomPropModule> modules, string propName)
    {
        for (var i = 0; i < modules.Count; i++)
            if (propName.StartsWith(modules[i].Prefab, System.StringComparison.OrdinalIgnoreCase))
                return modules[i];

        return default;
    }

    // ── Scene plumbing ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    ///     The building root in the studio, identified by what it CONTAINS rather than by its name.
    /// </summary>
    /// <remarks>
    ///     THE NAME IS NOT A RELIABLE MARKER. A root staged by the tool ends in <c>_Stage</c>, but the
    ///     hand-authored reference the rules are read off is called <c>Correct</c> and carries no suffix — so
    ///     a name test silently measures nothing on the one building worth measuring. A root that holds a
    ///     layouts container with room folders is a dressed building whatever it is called; a bare building
    ///     with no container is skipped in favour of one that has placements.
    /// </remarks>
    private static GameObject FindDressedRoot()
    {
        var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
        GameObject withFolders = null;
        GameObject fallback = null;

        for (var i = 0; i < roots.Length; i++)
        {
            var root = roots[i];
            if (root == null)
                continue;

            var layouts = root.transform.Find(RoomObjectHierarchy.RootName);
            if (layouts == null)
                continue;

            if (CountRoomFolders(layouts) > 0 && withFolders == null)
                withFolders = root;

            if (fallback == null)
                fallback = root;
        }

        return withFolders ?? fallback;
    }

    /// <summary>Room folders under a layouts container, i.e. rooms this building has furniture in.</summary>
    private static int CountRoomFolders(Transform layouts)
    {
        var count = 0;
        foreach (Transform typeFolder in layouts)
        foreach (Transform roomFolder in typeFolder)
        {
            _ = roomFolder;
            count++;
        }

        return count;
    }

    private static string SourcePath(GameObject staged)
    {
        var source = PrefabUtility.GetCorrespondingObjectFromSource(staged);
        var path = source == null ? null : AssetDatabase.GetAssetPath(source);
        return string.IsNullOrEmpty(path) ? "(not a prefab instance)" : path;
    }

    /// <summary>A prop name trimmed to the prefab, so the column stays readable.</summary>
    private static string Short(string name)
    {
        const int Max = 24;
        return name.Length <= Max ? name : name.Substring(0, Max);
    }
}
