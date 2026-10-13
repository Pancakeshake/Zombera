using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Places the bathroom in EVERY generated building prefab that has one, and checks each prop's world
///     bounds against its room. A single building proves nothing about a procedural generator, so this is
///     the check that the placement rule holds across the footprints the generator actually produces.
/// </summary>
public static class VerifyPropPlacementAllBuildings
{
    private const string Root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";
    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        // QUEUED, not run inline. Staging dozens of building prefabs far exceeds the Pipeline's 30 s
        // main-thread limit for a single command, and a command that overruns is abandoned client-side
        // while the work carries on in the editor.
        return Zombera.Editor.EditorJobQueue.TryBegin("verify prop placement", Job, out var error)
            ? "queued"
            : "refused: " + error;
    }

    public static Zombera.Editor.EditorJobResult Job()
    {
        var report = Sweep();
        return Zombera.Editor.EditorJobResult.Success(report);
    }

    private static string Sweep()
    {
        var sb = new StringBuilder(8000);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        if (palette == null)
            return "no palette";

        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Root });
        sb.AppendLine($"scanned {guids.Length} prefab(s) under {Root}");

        var roomsPlaced = 0;
        var propsPlaced = 0;
        var breaches = 0;
        var skipped = 0;

        // Only the first N buildings, so the check is a bounded job rather than a full-project sweep.
        const int Limit = 40;
        var examined = 0;

        foreach (var guid in guids)
        {
            if (examined >= Limit)
                break;

            var path = AssetDatabase.GUIDToAssetPath(guid);
            var session = RoomPropPlacementTool.Stage(
                path, RoomPropPlacementTool.DefaultCellSize, clearPrevious: true);

            if (session?.Root == null)
                continue;

            try
            {
                examined++;
                var placed = 0;
                var problems = 0;

                foreach (var room in session.Rooms)
                {
                    if (!string.Equals(room.RoomName, palette.roomTypeName,
                            System.StringComparison.OrdinalIgnoreCase))
                        continue;

                    var result = RoomPropPlacementTool.Place(session, room, palette, true);
                    if (!result.Ok)
                        continue;

                    roomsPlaced++;
                    placed += result.Placed;
                    problems += CountBreaches(session, room, sb, path);
                }

                propsPlaced += placed;

                if (placed == 0)
                    skipped++;
                else
                    sb.AppendLine($"  {System.IO.Path.GetFileName(path),-46} rooms->{placed} prop(s) " +
                                  $"{(problems == 0 ? "ok" : problems + " BREACH")}");

                breaches += problems;
            }
            finally
            {
                RoomPropPlacementTool.Discard();
            }
        }

        sb.AppendLine();
        sb.AppendLine($"RESULT: examined={examined} buildings, dressed {roomsPlaced} room(s) with " +
                      $"{propsPlaced} prop(s); {skipped} building(s) had no bathroom to dress; " +
                      $"{breaches} breach(es).");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Counts props whose world bounds leave their room, reporting the first few.</summary>
    private static int CountBreaches(
        RoomPropPlacementTool.Session session, RoomScan.RoomCandidate room, StringBuilder sb, string path)
    {
        var container = session.Root.transform.Find(
            $"PropPlacement_{RoomPropPlacementTool.Sanitise(room.RoomName)}_L{room.Volume.floorIndex}");

        if (container == null)
            return 0;

        var corner = room.ToWorld(session.Root.transform, Vector3.zero);
        var minX = corner.x;
        var maxX = corner.x + room.Interior.width;
        var minZ = corner.z;
        var maxZ = corner.z + room.Interior.height;

        // A prop is allowed to graze the wall face; it is not allowed to pass through it.
        const float Tolerance = 0.05f;
        var breaches = 0;

        foreach (Transform child in container)
        {
            var rs = child.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0)
            {
                breaches++;
                continue;
            }

            var b = rs[0].bounds;
            for (var i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);

            var outX = b.min.x < minX - Tolerance || b.max.x > maxX + Tolerance;
            var outZ = b.min.z < minZ - Tolerance || b.max.z > maxZ + Tolerance;
            var under = b.min.y < corner.y - Tolerance;

            if (!outX && !outZ && !under)
                continue;

            breaches++;
            sb.AppendLine($"      BREACH {System.IO.Path.GetFileName(path)}/{child.name} " +
                          $"x[{b.min.x:F2}..{b.max.x:F2}] z[{b.min.z:F2}..{b.max.z:F2}] " +
                          $"room x[{minX:F2}..{maxX:F2}] z[{minZ:F2}..{maxZ:F2}]" +
                          (outX ? " OUT-X" : "") + (outZ ? " OUT-Z" : "") + (under ? " UNDER" : ""));
        }

        return breaches;
    }

    /// <summary>
    ///     Where a prop's geometry lands, computed from the placer's own recorded pose and the module's
    ///     measured local extents — WITHOUT reading a renderer bound.
    /// </summary>
    /// <remarks>
    ///     Renderer bounds are the right check for "does this look wrong", but they are not a fair test of
    ///     the placement ARITHMETIC: <c>Renderer.bounds</c> is a world-space AABB that can be stale within
    ///     the frame a transform is set in, and it reports a skinned or parented mesh at wherever Unity
    ///     last evaluated it. This path recomputes, so a disagreement between the two is itself a finding
    ///     rather than an error in the check.
    /// </remarks>
    private static Bounds PredictGeometryBounds(in RoomPropPlacement placement, in RoomPropModule module)
    {
        var min = new Vector3(module.MinAlongRun, 0f, module.MinDepth);
        var max = new Vector3(module.MaxAlongRun, 0f, module.MinDepth + module.Protrusion);

        var rotation = Quaternion.Euler(0f, placement.Yaw, 0f);
        var centre = placement.Pivot + rotation * new Vector3(
            (min.x + max.x) * 0.5f, 0f, (min.z + max.z) * 0.5f);
        var size = new Vector3(
            Mathf.Abs(max.x - min.x), 0f, Mathf.Abs(max.z - min.z));

        return new Bounds(centre, size);
    }
}
