// Builds the living room's television prefab and then authors every living-room socket from geometry.
//
// The television has to come first: `LivingRoomSocketAuthoringTool` writes sockets onto prefabs that already
// exist, and there was no television prefab at all — only the raw model.
using System.Text;
using Zombera.Editor;

public static class BuildLivingRoomSockets
{
    public static string Run()
    {
        var report = new StringBuilder(4096);

        report.AppendLine("──────── STEP 1a: television prefab ────────");
        report.AppendLine(TvPrefabAuthoringTool.Run());

        report.AppendLine("──────── STEP 1b + 2: sockets ────────");
        var sockets = LivingRoomSocketAuthoringTool.Run();

        // The tool's own report is long and goes to artifacts/; the summary line is what matters here.
        var firstBreak = sockets.IndexOf('\n');
        report.AppendLine(firstBreak > 0 ? sockets.Substring(0, firstBreak) : sockets);

        return report.ToString();
    }
}
