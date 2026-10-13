// SERIALIZATION DIAGNOSTIC: loads the kitchen palette as Unity parses it and re-writes it, so the YAML Unity
// EXPECTS can be compared against what is on disk. Reading the file by hand has already produced one corruption.
//
// RUN:  unity command run_script --file AgentScripts\DiagnosePaletteAsset.cs --entry DiagnosePaletteAsset.Run --project-path A:\Zombera
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class DiagnosePaletteAsset
{
    private const string Path =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Kitchen_RoomPropPalette.asset";

    public static string Run()
    {
        var sb = new StringBuilder(4096);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Path);

        if (palette == null)
            return "!! Unity could not load the palette at all\n";

        sb.AppendLine("== what UNITY parsed ==");
        sb.AppendLine($"   entries       = {palette.entries?.Count ?? -1}");
        sb.AppendLine($"   requiredRoles = {palette.requiredRoles}");
        sb.AppendLine($"   optionalRoles = {palette.optionalRoles}");
        sb.AppendLine($"   fittedRun     = {palette.fittedRun}");
        sb.AppendLine($"   jointOverlap  = {palette.jointOverlap}");
        sb.AppendLine($"   runDepth      = {palette.runDepth}");

        var usable = 0;
        if (palette.entries != null)
            foreach (var e in palette.entries)
                if (e != null && e.IsUsable)
                    usable++;

        sb.AppendLine($"   usable        = {usable}");
        sb.AppendLine();

        if (palette.entries != null)
        {
            for (var i = 0; i < Mathf.Min(3, palette.entries.Count); i++)
            {
                var e = palette.entries[i];
                sb.AppendLine($"   [{i}] name='{e?.prefabName}' role={e?.role} run={e?.run} " +
                              $"guid='{e?.guid}' belowPivot={e?.belowPivot}");
            }
        }

        // THE COMPARISON THAT MATTERS. Unity writes the format it reads, so a re-serialize that comes back with
        // every entry is the proof; a re-serialize that comes back with one says the on-disk file is malformed.
        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssets();

        var re = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(Path);
        sb.AppendLine();
        sb.AppendLine("== after a Unity re-serialize ==");
        sb.AppendLine($"   entries = {re?.entries?.Count ?? -1}");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/palette-serialize.txt", sb.ToString());
        return sb.ToString();
    }
}
