// InventorySlotSteps.cs — scene-dirtiness clears around the EditMode run (the Test Runner refuses a dirty scene and
// offers to save it; it must never be saved). Run before AND after the tests.
//
//   unity command run_script --project-path A:/Zombera --file <WT>/AgentScripts/Inventory/InventorySlotSteps.cs --entry InventorySlotSteps.ClearBefore
//   unity command run_script --project-path A:/Zombera --file <WT>/AgentScripts/Inventory/InventorySlotSteps.cs --entry InventorySlotSteps.ClearAfter
using Zombera.Editor;

public static class InventorySlotSteps
{
    public static string ClearBefore() =>
        "cleared=" + SceneDirtiness.ClearForTests("before inventory I3+I4 tests");

    public static string ClearAfter() =>
        "cleared=" + SceneDirtiness.ClearForTests("after inventory I3+I4 tests");
}
