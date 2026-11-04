// ArmInventoryPlaySession.cs — arms a baseline-length play-test run that STAYS in play mode, so the I3/I4 probes can run
// against a joined world (`zombera_playtest_arm --mode baseline` exits play mode when its settle window ends).
//
//   unity command run_script --project-path A:/Zombera --file <WT>/AgentScripts/Inventory/ArmInventoryPlaySession.cs --entry ArmInventoryPlaySession.Arm
//   (end it with: unity command zombera_playtest_abort --project-path A:/Zombera)
using Zombera.Editor.PlayTest;

public static class ArmInventoryPlaySession
{
    public static string Arm() =>
        PlayTestHarness.Arm("inventory-i3i4", 5, perfTrace: false, deepProfile: false, unCapFrameRate: false,
            leaveInPlayMode: true);
}
