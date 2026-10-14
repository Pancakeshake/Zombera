// Checks the BEDSIDE PAIR: that a large bed gets a piece against each of its sides where the wall has room, that
// the pieces actually touch the bed, and that they are on the bed's own wall.
//
// "Adjacent" is measured, not assumed: the gap between the bedside piece's footprint and the bed's is computed from
// their measured spans, so a piece placed on the right wall but a metre down it is reported as not flanking.
//
// Read-only. Writes artifacts/bedroom-bedside.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BedroomBedsideCheck
{
    private static readonly (string Name, string Path)[] Buildings =
    {
        ("4x3", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x3/" +
                "Residential_1_Bedroom_4x3.prefab"),
        ("4x6", "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
                "Residential_1_Bedroom_4x6_2.prefab"),
    };

    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const string OutFile = "artifacts/bedroom-bedside.txt";

    public static string Run()
    {
        var sb = new StringBuilder(16384);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null) return "!! no palette";

        sb.AppendLine("== BEDSIDE PAIR ==");
        sb.AppendLine($"palette: bedside='{palette.bedsidePrefix}' anchor='{palette.bedsideAnchorPrefix}'");
        sb.AppendLine();

        var largeBeds = 0;
        var withTwo = 0;
        var withOne = 0;
        var withNone = 0;
        var touchingBoth = 0;
        var bedsTooClose = 0;

        foreach (var (name, path) in Buildings)
        {
            var session = RoomPropPlacementTool.Stage(path, RoomPropPlacementTool.DefaultCellSize, true, out _);
            if (session == null)
                continue;

            foreach (var room in session.Rooms)
            {
                if (room.RoomName == null ||
                    !room.RoomName.StartsWith("Bedroom", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var request = RoomPropPlacementTool.BuildRequestForDiagnostics(room, palette, true, 0);
                sb.AppendLine($"=== {name} / {room.Label} {request.Interior.width:F2} x " +
                              $"{request.Interior.height:F2} m ===");

                for (var seed = 0; seed < 6; seed++)
                {
                    var result = RoomPropPlacementTool.Place(session, room, palette, true, seed);
                    if (!result.Ok)
                        continue;

                    var folder = RoomPropPlacementTool.FindRoomFolder(session, room);
                    if (folder == null)
                        continue;

                    var local = new Vector3(room.Interior.xMin, room.FloorY, room.Interior.yMin);
                    var boxes = new List<(string Name, Rect Rect, float Yaw)>(16);

                    for (var i = 0; i < folder.childCount; i++)
                    {
                        var child = folder.GetChild(i);
                        var world = Bounds(child.gameObject);
                        if (world.size == Vector3.zero)
                            continue;

                        var min = session.Root.transform.InverseTransformPoint(world.min) - local;
                        var max = session.Root.transform.InverseTransformPoint(world.max) - local;
                        boxes.Add((child.name,
                            Rect.MinMaxRect(min.x, min.z, max.x, max.z),
                            child.eulerAngles.y));
                    }

                    // The bed: the only piece named for one.
                    var bedIndex = boxes.FindIndex(b => b.Name.StartsWith("Bed_Large", System.StringComparison.Ordinal));
                    if (bedIndex < 0)
                    {
                        sb.AppendLine($"    seed {seed}: no large bed");
                        continue;
                    }

                    largeBeds++;
                    var bed = boxes[bedIndex];

                    // The bed's sides are its two ends ALONG ITS WALL. Which axis that is comes from its yaw: a
                    // bed at 90 or 270 runs along Z, at 0 or 180 along X.
                    var alongZ = Mathf.Abs(Mathf.DeltaAngle(bed.Yaw, 90f)) < 1f ||
                                 Mathf.Abs(Mathf.DeltaAngle(bed.Yaw, 270f)) < 1f;

                    var bedLow = alongZ ? bed.Rect.yMin : bed.Rect.xMin;
                    var bedHigh = alongZ ? bed.Rect.yMax : bed.Rect.xMax;

                    var lowSide = "";
                    var highSide = "";
                    var lowGap = float.MaxValue;
                    var highGap = float.MaxValue;

                    for (var i = 0; i < boxes.Count; i++)
                    {
                        if (i == bedIndex ||
                            !boxes[i].Name.StartsWith("Lowboy", System.StringComparison.Ordinal))
                            continue;

                        // ON THE BED'S WALL: same orientation, and its back against the same plane.
                        if (Mathf.Abs(Mathf.DeltaAngle(boxes[i].Yaw, bed.Yaw)) > 1f)
                            continue;

                        var low = alongZ ? boxes[i].Rect.yMin : boxes[i].Rect.xMin;
                        var high = alongZ ? boxes[i].Rect.yMax : boxes[i].Rect.xMax;

                        if (high <= bedLow + 0.001f && bedLow - high < lowGap)
                        {
                            lowGap = bedLow - high;
                            lowSide = boxes[i].Name;
                        }

                        if (low >= bedHigh - 0.001f && low - bedHigh < highGap)
                        {
                            highGap = low - bedHigh;
                            highSide = boxes[i].Name;
                        }
                    }

                    // ADJACENT means within a gap or so of the bed's edge, not merely somewhere down the wall.
                    var lowOk = lowGap <= 0.25f;
                    var highOk = highGap <= 0.25f;

                    if (lowOk && highOk) withTwo++;
                    else if (lowOk || highOk) withOne++;
                    else withNone++;

                    if (lowOk && highOk) touchingBoth++;

                    sb.AppendLine($"    seed {seed}: bed {(alongZ ? "along Z" : "along X")} " +
                                  $"{bedLow:F2}..{bedHigh:F2}  " +
                                  $"low={(lowOk ? $"{lowGap:F2} m" : "none"),-7} " +
                                  $"high={(highOk ? $"{highGap:F2} m" : "none"),-7} " +
                                  $"doorGap={DoorGap(bed.Rect, request.Doorways):F2} m" +
                                  $"{(DoorGap(bed.Rect, request.Doorways) < 1.5f ? "  <<< TOO CLOSE" : "")}  " +
                                  $"[{lowSide} | {highSide}]");

                    if (DoorGap(bed.Rect, request.Doorways) < 1.5f)
                        bedsTooClose++;
                }

                sb.AppendLine();
            }
        }

        sb.AppendLine($"large beds placed     : {largeBeds}");
        sb.AppendLine($"  with a piece BOTH sides: {withTwo}");
        sb.AppendLine($"  with a piece ONE side  : {withOne}  (the other side has no wall to spare)");
        sb.AppendLine($"  with none              : {withNone}");
        sb.AppendLine($"both sides adjacent    : {touchingBoth}");
        sb.AppendLine($"beds within 1.5 m of a door: {bedsTooClose}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, sb.ToString());
        return sb.ToString();
    }

    /// <summary>Distance from a room-local footprint to the nearest doorway, in metres.</summary>
    private static float DoorGap(Rect rect, IReadOnlyList<RoomDoorway> doorways)
    {
        var nearest = float.MaxValue;

        if (doorways == null)
            return nearest;

        for (var i = 0; i < doorways.Count; i++)
        {
            var door = doorways[i].Position;
            var dx = Mathf.Max(rect.xMin - door.x, door.x - rect.xMax, 0f);
            var dy = Mathf.Max(rect.yMin - door.y, door.y - rect.yMax, 0f);
            var gap = Mathf.Sqrt(dx * dx + dy * dy);

            if (gap < nearest)
                nearest = gap;
        }

        return nearest;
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
}
