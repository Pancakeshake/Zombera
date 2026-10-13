using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Prints every renderer under each placed prop, individually. A prop whose combined bounds do not match
///     its own prefab measurement has a child reaching somewhere its pivot does not describe — and only a
///     per-renderer listing tells those two apart.
/// </summary>
public static class DiagPropRenderers
{
    private const string Building =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/4x6/" +
        "Residential_1_Bedroom_4x6.prefab";

    private const string Palette =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(3000);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Palette);
        var session = RoomPropPlacementTool.Stage(
            Building, RoomPropPlacementTool.DefaultCellSize, true, out _);
        if (session?.Root == null || palette == null)
            return "stage or palette failed";

        RoomScan.RoomCandidate room = null;
        foreach (var r in session.Rooms)
            if (r.RoomName == "Bathroom") { room = r; break; }
        if (room == null)
            return "no bathroom";

        RoomPropPlacementTool.Place(session, room, palette, true);

        var corner = room.ToWorld(session.Root.transform, Vector3.zero);
        sb.AppendLine($"room x=[{corner.x:F3}..{corner.x + room.Interior.width:F3}] " +
                      $"z=[{corner.z:F3}..{corner.z + room.Interior.height:F3}]");
        sb.AppendLine();

        var container = RoomPropPlacementTool.FindRoomFolder(session, room);
        if (container == null)
            return sb.ToString() + "no room folder";

        foreach (Transform child in container)
        {
            sb.AppendLine($"=== {child.name} ===");
            sb.AppendLine($"  transform worldPos={child.position} localPos={child.localPosition}");
            sb.AppendLine($"  WORLD rotation euler={child.rotation.eulerAngles}  " +
                          $"LOCAL rotation euler={child.localRotation.eulerAngles}  " +
                          $"lossyScale={child.lossyScale}");
            sb.AppendLine($"  parent '{child.parent.name}' rotation={child.parent.rotation.eulerAngles} " +
                          $"scale={child.parent.lossyScale}");

            // The prefab's OWN root rotation — a prop authored with a baked rotation would disagree with
            // every measurement taken by instantiating it.
            var src = PrefabUtility.GetCorrespondingObjectFromSource(child.gameObject);
            if (src != null)
                sb.AppendLine($"  prefab root '{src.name}' rotation={src.transform.rotation.eulerAngles} " +
                              $"localRotation={src.transform.localRotation.eulerAngles}");

            var rs = child.GetComponentsInChildren<Renderer>(true);
            sb.AppendLine($"  {rs.Length} renderer(s):");
            foreach (var r in rs)
            {
                var b = r.bounds;
                sb.AppendLine($"    {r.transform.name,-24} active={r.gameObject.activeInHierarchy} " +
                              $"x=[{b.min.x:F3}..{b.max.x:F3}] z=[{b.min.z:F3}..{b.max.z:F3}]");
            }

            var active = 0;
            foreach (var r in rs)
                if (r.gameObject.activeInHierarchy) active++;
            sb.AppendLine($"  active renderers: {active} of {rs.Length}");
            sb.AppendLine();
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
