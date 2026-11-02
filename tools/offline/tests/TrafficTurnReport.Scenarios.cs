// Scripted-scenario section of the turn report. Split from the main report file to keep both well under
// the file-size rule; the entry point is still TrafficTurnReport.WritesTheTrafficTurnReport.

using System.Text;

namespace Zombera.OfflineTests
{
    public sealed partial class TrafficTurnReport
    {
        private static void AppendScenarios(StringBuilder sb)
        {
            var results = TrafficTurnScenarios.RunAll();
            sb.AppendLine();
            sb.AppendLine("## Scripted pop scenarios (before = feature off, after = chosen)");
            sb.AppendLine();
            sb.AppendLine("| scenario | on | honk | U-turn | rejoin | park | start pos/tan | during pos/tan | " +
                          "finish pos/tan | rejoin pos/tan | park pos/tan | stop pos/tan | junction s | highway m/s |");
            sb.AppendLine("|---|---|---|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|");
            for (var i = 0; i < results.Count; i++)
            {
                var s = results[i];
                sb.Append("| ").Append(s.Label).Append(" | ").Append(s.Enabled ? "after" : "before").Append(" | ")
                    .Append(s.Honked ? "y" : "n").Append(" | ").Append(s.Turned ? "y" : "n").Append(" | ")
                    .Append(s.Rejoined ? "y" : "n").Append(" | ").Append(s.Parked ? "y" : "n").Append(" | ")
                    .Append(Pair(s.StartPositionJump, s.StartTangentJump)).Append(" | ")
                    .Append(Pair(s.DuringPositionJump, s.DuringTangentJump)).Append(" | ")
                    .Append(Pair(s.FinishPositionJump, s.FinishTangentJump)).Append(" | ")
                    .Append(Pair(s.RejoinPositionJump, s.RejoinTangentJump)).Append(" | ")
                    .Append(Pair(s.ParkPositionJump, s.ParkTangentJump)).Append(" | ")
                    .Append(Pair(s.StopPositionJump, s.StopTangentJump)).Append(" | ")
                    .Append(F(s.JunctionSeconds)).Append(" | ")
                    .Append(F(s.HighwayMeanSpeed)).AppendLine(" |");
            }

            sb.AppendLine();
            for (var i = 0; i < results.Count; i++)
            {
                if (string.IsNullOrEmpty(results[i].Note)) continue;
                sb.Append("- ").Append(results[i].Label).Append(": ").AppendLine(results[i].Note);
            }

            sb.AppendLine();
            sb.AppendLine("pos/tan = metres / degrees, largest single 1/30 s step in that phase. Honk is raised once " +
                          "per block at 2.5 s; the timed U-turn starts at 8 s. Highway mean is measured only on a " +
                          "shallow 3-vertex highway bend between 60 and 260 m.");
        }

        private static string Pair(float position, float tangent) =>
            F(position) + " m / " + F(tangent) + " deg";
    }
}
