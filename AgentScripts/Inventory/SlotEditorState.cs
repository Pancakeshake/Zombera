using System;
using System.Reflection;
using UnityEditor;

/// <summary>
///     Slot check: compile flags plus whether the loaded assemblies already carry slot-fix-1
///     (the stamper's per-room FloorY and the EditMode lifecycle helper).
/// </summary>
public static class SlotEditorState
{
    public static string Run()
    {
        var floorY = false;
        var lifecycle = false;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var room = assembly.GetType("Zombera.Editor.HousePropTagStamper+WholeHouseRoom");
            if (room != null && room.GetField("FloorY", BindingFlags.Public | BindingFlags.Instance) != null)
                floorY = true;

            if (assembly.GetType("Zombera.Tests.Inventory.EditModeLifecycle") != null)
                lifecycle = true;
        }

        return "compiling=" + EditorApplication.isCompiling
            + " updating=" + EditorApplication.isUpdating
            + " failed=" + EditorUtility.scriptCompilationFailed
            + " playing=" + EditorApplication.isPlaying
            + " stamperFloorY=" + floorY
            + " lifecycleHelper=" + lifecycle;
    }
}
