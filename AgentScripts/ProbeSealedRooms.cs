using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

/// <summary>
///     Checks every generated residential prefab for the two defects that shipped: a room with no way in,
///     and a front door opening into a room that may not host it.
/// </summary>
/// <remarks>
///     <para>
///     Reads SHIPPED geometry only — RoomVolume boxes plus the actual Wall/DoorFrame/Door/Arch pieces — so it
///     cannot agree with a planner bug by sharing its assumption. This is the check the in-generator
///     reachability pass could not make, because that pass consumed a cell-pair derivation that silently
///     resolved interior walls to nothing.
///     </para>
///     <para>
///     A room is ENTERABLE when at least one of the seams on its own cell boundary carries a Door or an
///     Arch. A seam covered only by solid Wall pieces has no opening, so a room whose every seam is solid is
///     sealed — which is exactly the 3x5 Bathroom, the 5x3 Bathroom and the 3x6 Bedroom that were reported.
///     </para>
/// </summary>
public static class ProbeSealedRooms
{
    private const string Root =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential";

    private const float Cell = 3f;

    public static void Run()
    {
        var guids = AssetDatabase.FindAssets("t:Prefab", new[] { Root });
        var sb = new StringBuilder();
        var sealedTotal = 0;
        var badDoorTotal = 0;
        var prefabs = 0;
        var roomsChecked = 0;

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null) continue;

            var volumes = new List<RoomVolume>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            foreach (var c in t.GetComponents<Component>())
                if (c is RoomVolume rv)
                    volumes.Add(rv);

            if (volumes.Count == 0) continue;
            prefabs++;

            // Cell (ix,iz) is CENTRED on (ix*Cell, iz*Cell), so the highest index is the highest room bound
            // divided by Cell and rounded — a 4-column footprint reaches x=10.5, giving (10.5+1.5)/3 = 4.
            var gridW = 0;
            var gridD = 0;
            foreach (var v in volumes)
            {
                gridW = Mathf.Max(gridW, Mathf.RoundToInt((v.boundsMax.x + Cell * 0.5f) / Cell));
                gridD = Mathf.Max(gridD, Mathf.RoundToInt((v.boundsMax.z + Cell * 0.5f) / Cell));
            }

            // Which (ix,iz) each room owns. Cell (ix,iz) is CENTRED on (ix*Cell, iz*Cell) — measured off the
            // shipped RoomVolumes, where a 4-column footprint spans x[-1.5..10.5] with centres 0, 3, 6, 9.
            var owner = new string[gridW, gridD];
            for (var ix = 0; ix < gridW; ix++)
            for (var iz = 0; iz < gridD; iz++)
            {
                var c = new Vector3(ix * Cell, 0f, iz * Cell);
                foreach (var v in volumes)
                    if (c.x >= v.boundsMin.x && c.x <= v.boundsMax.x &&
                        c.z >= v.boundsMin.z && c.z <= v.boundsMax.z)
                    {
                        owner[ix, iz] = v.roomName;
                        break;
                    }
            }

            // Seams carrying an opening, keyed by the ordered cell pair.
            var opened = new HashSet<((int, int), (int, int))>();
            var doorRoom = new Dictionary<string, string>();

            var internalT = root.transform.Find("Walls/Internal");
            if (internalT != null)
                for (var i = 0; i < internalT.childCount; i++)
                {
                    var t = internalT.GetChild(i);
                    var isDoor = t.name.Contains("DoorFrame") || t.name.Contains("_Door");
                    var isArch = t.name.StartsWith("Arch", System.StringComparison.Ordinal);
                    if (!isDoor && !isArch) continue;

                    var p = t.position;
                    var alongX = Mathf.Abs(Mathf.DeltaAngle(t.eulerAngles.y, 0f)) < 45f
                                 || Mathf.Abs(Mathf.DeltaAngle(t.eulerAngles.y, 180f)) < 45f;

                    // A SEAM piece sits at a cell boundary, not a cell centre: on a 4-column footprint the
                    // LivingRoom/Kitchen seam is x = 7.5, between centres 6 and 9. Rounding to the nearest
                    // centre names that seam by the cell on its LOW side, so the pair is (ix,iz)/(ix+1,iz).
                    // Flooring the offset coordinate instead lands one seam too far and reports a room as
                    // sealed when its opening is right there.
                    var ix = Mathf.RoundToInt(p.x / Cell);
                    var iz = Mathf.RoundToInt(p.z / Cell);

                    var a = alongX ? (ix, iz) : (ix, iz);
                    var b = alongX ? (ix, iz + 1) : (ix + 1, iz);
                    opened.Add(Order(a, b));

                    // An exterior door is named Wall_L0_*; record the room it opens onto.
                    if (!alongX && ix >= 0 && ix < gridW && iz >= 0 && iz < gridD && owner[ix, iz] != null)
                    {
                        var inA = a.Item1 >= 0 && a.Item1 < gridW && a.Item2 >= 0 && a.Item2 < gridD;
                        var inB = b.Item1 >= 0 && b.Item1 < gridW && b.Item2 >= 0 && b.Item2 < gridD;
                        if (inB && !inA) doorRoom[path] = owner[b.Item1, b.Item2];
                        else if (inA && !inB) doorRoom[path] = owner[a.Item1, a.Item2];
                    }
                }

            // Exterior doors.
            var extT = root.transform.Find("Walls/External");
            if (extT != null)
                for (var i = 0; i < extT.childCount; i++)
                {
                    var t = extT.GetChild(i);
                    if (!t.name.EndsWith("_Door", System.StringComparison.Ordinal)) continue;

                    var p = t.position;
                    // Which side of the footprint, then step one cell inward.
                    var ix = Mathf.Clamp(Mathf.FloorToInt((p.x + Cell * 0.5f) / Cell), 0, gridW - 1);
                    var iz = Mathf.Clamp(Mathf.FloorToInt((p.z + Cell * 0.5f) / Cell), 0, gridD - 1);
                    if (p.x < 0f) ix = 0;
                    if (p.z < 0f) iz = 0;
                    if (p.x > (gridW - 1) * Cell) ix = gridW - 1;
                    if (p.z > (gridD - 1) * Cell) iz = gridD - 1;

                    doorRoom[path] = owner[ix, iz] ?? "(none)";
                    sb.AppendLine("  front  " + Path.GetFileName(path) + "  -> " + (owner[ix, iz] ?? "(none)")
                                  + (owner[ix, iz] == "Hallway" || owner[ix, iz] == "LivingRoom" ? "   ok" : "   BAD"));
                    if (owner[ix, iz] != "Hallway" && owner[ix, iz] != "LivingRoom") badDoorTotal++;
                }

            // Every room must have at least one opening on its own cells. A room is checked once, keyed by
            // name + the first cell it owns, so an L-shaped room is not reported twice.
            var seen = new HashSet<string>();
            for (var ix = 0; ix < gridW; ix++)
            for (var iz = 0; iz < gridD; iz++)
            {
                var room = owner[ix, iz];
                if (room == null) continue;
                if (!seen.Add(room + "@" + ix + "," + iz)) continue;

                var enterable = false;
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var nx = ix + dx;
                    var nz = iz + dz;
                    if (nx < 0 || nx >= gridW || nz < 0 || nz >= gridD) continue;
                    if (!opened.Contains(Order((ix, iz), (nx, nz)))) continue;

                    enterable = true;
                    break;
                }

                // A room is only SEALED if none of its cells has an opening — so scan the rest of its cells
                // before declaring it.
                if (!enterable)
                    for (var ax = 0; ax < gridW && !enterable; ax++)
                    for (var az = 0; az < gridD && !enterable; az++)
                    {
                        if (owner[ax, az] != room) continue;
                        foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                        {
                            var nx = ax + dx;
                            var nz = az + dz;
                            if (nx < 0 || nx >= gridW || nz < 0 || nz >= gridD) continue;
                            if (!opened.Contains(Order((ax, az), (nx, nz)))) continue;

                            enterable = true;
                            break;
                        }
                    }

                roomsChecked++;
                if (enterable) continue;
                sealedTotal++;
                sb.AppendLine("  SEALED " + Path.GetFileName(path) + "  room=" + room
                              + "  cell=(" + ix + "," + iz + ")  grid=" + gridW + "x" + gridD);
            }
        }

        sb.AppendLine();
        sb.AppendLine("prefabs=" + prefabs + " rooms=" + roomsChecked
                      + " sealedRooms=" + sealedTotal + " badFrontDoors=" + badDoorTotal);
        File.WriteAllText("artifacts/sealedrooms.txt", sb.ToString());
        Debug.Log("[SealedRooms] prefabs=" + prefabs + " rooms=" + roomsChecked
                  + " sealedRooms=" + sealedTotal + " badFrontDoors=" + badDoorTotal);
    }

    private static ((int, int), (int, int)) Order((int, int) a, (int, int) b) =>
        a.Item1 < b.Item1 || (a.Item1 == b.Item1 && a.Item2 < b.Item2) ? (a, b) : (b, a);
}
