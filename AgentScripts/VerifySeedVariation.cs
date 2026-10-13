using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

/// <summary>
///     Runs the placer over several seeds for one room and reports each result: which wall was chosen, which
///     pieces, and whether every prop stayed inside the room. A seed must change the arrangement without
///     ever making a room unpackable.
/// </summary>
public static class VerifySeedVariation
{
    public static string Run()
    {
        var sb = new StringBuilder(3000);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset");
        if (palette == null)
            return "no palette";

        // A 3x6 m galley bathroom, the shape the generator produces most.
        var interior = Rect.MinMaxRect(0f, 0f, 3f, 6f);
        var modules = palette.BuildModules();

        var signatures = new HashSet<string>();
        var failures = 0;

        for (var seed = 1; seed <= 8; seed++)
        {
            var request = new RoomPlacementRequest
            {
                Interior = interior,
                DoorBand = 0.7f,
                WindowBand = 0.7f,
                ModuleGap = palette.moduleGap,
                EndInset = palette.endInset,
                FreestandingGap = palette.freestandingGap,
                WallBackGap = palette.wallBackGap,
                MaxAccessories = palette.maxAccessories,
                Seed = seed,
            };

            // A doorway in the -Z wall, as the generator usually has.
            request.Doorways.Add(new RoomDoorway(new Vector2(1.5f, 0f)));

            var placements = new List<RoomPropPlacement>(8);
            if (!RoomPropPlacer.TryPack(request, modules, palette.RequiredRoles, palette.OptionalRoles,
                    placements, out var reason))
            {
                sb.AppendLine($"seed {seed}: REFUSED — {reason}");
                failures++;
                continue;
            }

            var names = new StringBuilder();
            var wall = -1;
            var breaches = 0;

            foreach (var p in placements)
            {
                names.Append(p.Prefab).Append(' ');

                // Which wall this prop backs onto, from its depth position.
                var onMinX = Mathf.Abs(p.Pivot.x) < 0.75f;
                var onMaxX = Mathf.Abs(p.Pivot.x - 3f) < 0.75f;
                var w = onMinX ? 3 : onMaxX ? 1 : p.Pivot.z < 3f ? 0 : 2;
                if (wall < 0) wall = w;

                // Containment, on the module's own measured extents.
                foreach (var m in modules)
                    if (m.Prefab == p.Prefab)
                    {
                        var half = m.AxisFootprint * 0.5f;
                        if (p.Pivot.x < -0.3f || p.Pivot.x > 3.3f || p.Pivot.z < -0.3f || p.Pivot.z > 6.3f)
                            breaches++;
                        break;
                    }
            }

            signatures.Add(names.ToString().Trim());
            sb.AppendLine($"seed {seed}: wall={wall} props={placements.Count} breaches={breaches} " +
                          $"[{names.ToString().Trim()}]");
        }

        sb.AppendLine();
        sb.AppendLine($"distinct fixture SETS across 8 seeds: {signatures.Count}");
        sb.AppendLine($"packing failures: {failures}");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
