// Gives the Bedroom palette its prop budget and filler roles.
//
// WRITTEN THROUGH UNITY'S SERIALIZER, not by editing the YAML. Hand-adding a line to one of these assets has
// already failed here once: the text was present on disk and the loaded object still reported the old value
// after a forced reimport, because the value is only real once the serializer has written it.
using System.IO;
using System.Text;
using UnityEditor;
using Zombera.Editor;

public static class SetBedroomBudget
{
    private const string PalettePath =
        "Assets/02_Shared/ScriptableObjects/Buildings/Props/Bedroom_RoomPropPalette.asset";

    private const int Budget = 7;
    private const string Fillers = "Storage";

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        var palette = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        if (palette == null)
            return $"!! no palette at {PalettePath}";

        sb.AppendLine($"before: propBudget={palette.propBudget} fillRoles='{palette.fillRoles}' " +
                      $"required='{palette.requiredRoles}' optional='{palette.optionalRoles}' " +
                      $"maxAccessories={palette.maxAccessories}");

        palette.propBudget = Budget;
        palette.fillRoles = Fillers;

        EditorUtility.SetDirty(palette);
        AssetDatabase.SaveAssetIfDirty(palette);
        AssetDatabase.Refresh();

        // RE-READ FROM DISK rather than trusting the in-memory object, which is what the hand-edit failure taught.
        var reloaded = AssetDatabase.LoadAssetAtPath<RoomPropPalette>(PalettePath);
        sb.AppendLine($"after : propBudget={reloaded.propBudget} fillRoles='{reloaded.fillRoles}' " +
                      $"fillRolesParsed={reloaded.FillRoles.Count} " +
                      $"requiredParsed={reloaded.RequiredRoles.Count}");

        return sb.ToString();
    }
}
