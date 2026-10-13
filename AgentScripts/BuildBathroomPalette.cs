#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class BuildBathroomPalette
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props/Bathroom";
    private const string OutPath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bathroom_RoomPropPalette.asset";

    public static string Run()
    {
        var problems = new List<string>(16);
        var measured = RoomPropMeasure.MeasureFolders(new[] { Folder }, null, problems);

        // The AUTHORISED set, taken from the same catalog the generator packs with, so the palette and
        // the runtime path cannot disagree about what a bathroom is furnished from.
        var roles = new Dictionary<string, RoomPropRole>
        {
            { "BathTub03", RoomPropRole.Bathing },
            { "BathTub04", RoomPropRole.Bathing },
            { "BathTub06", RoomPropRole.Bathing },
            { "Toilet01", RoomPropRole.Sanitary },
            { "Toilet02", RoomPropRole.Sanitary },
            { "Toilet04", RoomPropRole.Sanitary },
            { "BathroomVanity01", RoomPropRole.Washing },
            { "BathroomVanity03", RoomPropRole.Washing },
            { "BathroomVanity05", RoomPropRole.Washing },
            { "TowelHanger03", RoomPropRole.Accessory },
            { "TowelHanger04", RoomPropRole.Accessory },
            { "TissueHanger01", RoomPropRole.Accessory },
        };

        var kept = new List<RoomPropPaletteEntry>(16);
        var skipped = new List<string>(32);

        // MOUNT HEIGHTS ARE AUTHORED, not inferred. Three of these props carry their geometry at floor
        // level (min.y −0.11 to 0.00) yet are wall clutter, so no geometric test can tell them from a
        // floor-standing item — the measurement legitimately reports "reaches the floor". The values are
        // the ones the generated bathrooms already place them at, so the tool and the game agree.
        var mountHeights = new Dictionary<string, float>
        {
            { "TowelHanger03", 1.13f },
            { "TowelHanger04", 1.21f },
            { "TissueHanger01", 0.70f },
        };

        foreach (var e in measured)
        {
            if (!roles.TryGetValue(e.prefabName, out var role))
            {
                skipped.Add(e.prefabName);
                continue;
            }

            e.role = role;
            e.enabled = true;

            e.mountHeight = mountHeights.TryGetValue(e.prefabName, out var mount) ? mount : 0f;

            // Only the freestanding tubs and trays are not wall-backed.
            e.wallBacked = e.prefabName != "BathTub06";

            kept.Add(e);
        }

        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(OutPath);
        if (palette == null)
        {
            palette = ScriptableObject.CreateInstance<RoomPropPalette>();
            RoomPropPalette.EnsureFolders(System.IO.Path.GetDirectoryName(OutPath).Replace('\\', '/'));
            AssetDatabase.CreateAsset(palette, OutPath);
        }

        palette.roomTypeName = "Bathroom";
        palette.roomPropFolder = Folder;
        palette.outputFolderPattern = "Assets/02_Shared/Prefabs/Prop_Placement/{room}/{size}";
        palette.requiredRoles = "Bathing,Sanitary,Washing";
        palette.optionalRoles = "Accessory";
        palette.doorBand = 0.7f;
        palette.windowBand = 0.7f;
        palette.moduleGap = 0.10f;
        palette.endInset = 0.05f;
        palette.freestandingGap = 0.05f;
        palette.wallBackGap = 0.02f;
        palette.maxAccessories = 2;

        palette.entries.Clear();
        palette.entries.AddRange(kept);

        palette.children.Clear();
        palette.children.Add(new RoomPropPaletteChild
        {
            parentPrefab = "BathroomVanity03", prefabName = "WashBasin03", height = 0.80f,
        });
        palette.children.Add(new RoomPropPaletteChild
        {
            parentPrefab = "BathroomVanity05", prefabName = "WashBasin05", height = 0.89f,
        });

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssets();

        var sb = new System.Text.StringBuilder(2048);
        sb.AppendLine($"Palette written to {OutPath}");
        sb.AppendLine($"  {kept.Count} prop(s) enabled, {skipped.Count} measured but not authorised");
        sb.AppendLine($"  required={palette.requiredRoles} optional={palette.optionalRoles}");

        foreach (var e in kept)
            sb.AppendLine($"    {e.role,-10} {e.prefabName,-20} run={e.run:F2} prot={e.protrusion:F2} " +
                          $"back={e.behindPivot:F2} below={e.belowPivot:F2} wall={e.wallBacked} " +
                          $"mount={e.mountHeight:F2}");

        var validation = palette.Validate();
        sb.AppendLine(validation.Count == 0
            ? "  VALIDATION: clean"
            : "  VALIDATION:\n    " + string.Join("\n    ", validation));

        if (problems.Count > 0)
            sb.AppendLine("  MEASUREMENT NOTES:\n    " + string.Join("\n    ", problems));

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
#endif
