// KoFlowProbe.Report.cs - ko-probe.json writer. No pass boolean anywhere: limits.md is the rule. Every
// scenario block carries enough raw evidence (states, counts, times, frame numbers) for the limits to be
// judged after the run, and `errors` is non-empty only for a loud failure (a missing reflected member, a
// wrong return, a capture exception). `notExercised` names its reason in `why`/`error`.
using System;
using System.Globalization;
using System.IO;
using System.Text;

public static partial class KoFlowProbe
{
    private const string ReadbackPlaceholder = "__KOFLOW_READBACK__";

    private static string WriteReport(bool hadRecorder)
    {
        var text = BuildReport(hadRecorder).Replace(ReadbackPlaceholder, ReadbackJson());
        return WriteReportText(text);
    }

    /// <summary>
    ///     Builds the report while the live subjects still exist (names, poses, panel data), with a
    ///     placeholder where Collect splices the post-teardown readback before the file is written.
    /// </summary>
    private static string BuildReport(bool hadRecorder)
    {
        // Restore, then read the live components, then write: BuildReport is used by Collect and by every
        // refusing Start, and the read-back must be in the file on all of them.
        EnsurePlayerAutoCombatReadBack();
        var json = new StringBuilder(8192);
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
        json.AppendLine("  \"runLabel\": \"" + RunLabel + "\",");
        json.AppendLine("  \"recorder\": \"" + (hadRecorder ? "present" : "MISSING") + "\",");
        json.AppendLine("  \"windowSeconds\": " + F(Window(Time.time)) + ",");
        json.AppendLine("  \"timedOut\": " + Bool(_timedOut) + ",");
        json.AppendLine("  \"inconclusive\": " + Bool(_inconclusive) + ",");
        json.AppendLine("  \"unexpectedDeaths\": " + _unexpectedDeaths + ",");
        json.AppendLine("  \"maxRunSeconds\": " + F(MaxRunSeconds) + ",");
        json.AppendLine("  \"gameState\": \"" + (GameManager.Instance != null ? GameManager.Instance.CurrentState.ToString() : "<none>") + "\",");
        json.AppendLine("  \"spawned\": \"" + Escape(_spawned) + "\",");
        json.AppendLine("  \"errors\": [");
        for (var i = 0; i < Errors.Count; i++) json.AppendLine("    \"" + Escape(Errors[i]) + "\"" + (i < Errors.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"gaps\": [");
        for (var i = 0; i < Gaps.Count; i++) json.AppendLine("    \"" + Escape(Gaps[i]) + "\"" + (i < Gaps.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"counts\": { \"knockoutEnded\": " + _knockoutEnded + ", \"unitTied\": " + _unitTied +
                        ", \"unitFreed\": " + _unitFreed + ", \"unitDeath\": " + _unitDeath +
                        ", \"zombieDamage\": " + _zombieDamage + ", \"exceptions\": " + _exceptions + " },");
        json.AppendLine("  \"ko\": { \"positionDrift\": " + F(_koPosition) + ", \"orderDrift\": " + F(_orderPositionAfter - _orderPositionBefore) +
                        ", \"moveToRefused\": " + Bool(_moveToRefused) + ", \"agentStopped\": " + Bool(_agentStopped) + " },");
        json.AppendLine("  \"wake\": { \"knockoutEnded\": " + _knockoutEnded + ", \"orderBeforeHold\": " + Bool(_orderAcceptedBeforeHold) +
                        ", \"orderAfterHold\": " + Bool(_orderAcceptedAfterHold) +
                        ", \"shortenedBy\": \"UnitKnockout.Apply(3f) public seconds; the real timer is 60-180 s\" },");
        json.AppendLine("  \"countsNote\": \"a count is evidence only when limits.md says so; this file has no pass boolean\",");
        SubjectsJson(json);
        ZombieJson(json);
        PanelJson(json);
        LootJson(json);
        PoseJson(json);
        json.AppendLine("  \"reflection\": " + ReflectionJson() + ",");
        json.AppendLine("  \"readback\": " + ReadbackPlaceholder + ",");
        json.AppendLine("  \"input\": { \"tap\": \"notExercised\", \"hold\": \"notExercised\"," +
                        " \"why\": \"Application.isFocused cancels the tracker when the editor is unfocused; QueueStateEvent path not proven\" },");
        json.AppendLine("  \"healsApplied\": " + _heals + ",");
        json.AppendLine("  \"minHealthFraction\": " + F(_minHealth) + ",");
        json.Append("  \"events\": [");
        for (var i = 0; i < Events.Count; i++) json.Append((i > 0 ? ", " : "") + "\"" + Escape(Events[i]) + "\"");
        json.AppendLine("]");
        json.AppendLine("}");
        return json.ToString();
    }

    private static string WriteReportText(string text)
    {
        try
        {
            var dir = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(ReportPath, text, new UTF8Encoding(false));
            return ReportPath;
        }
        catch (Exception) { return null; }
    }

    private static void PoseJson(StringBuilder json)
    {
        json.AppendLine("  \"pose\": { \"status\": \"" + Escape(_pose) + "\", \"tileSize\": \"" + PoseTileWidth + "x" + PoseTileHeight +
                        "\", \"samplesPerClip\": " + PoseSamples + ", \"subjects\": [");
        for (var i = 0; i < _poseResults.Count; i++)
        {
            var subject = _poseResults[i];
            json.AppendLine("    { \"label\": \"" + Escape(subject.Label) + "\", \"role\": \"" + Escape(subject.Role) +
                            "\", \"sex\": \"" + Escape(subject.Sex) + "\", \"arm\": \"" + Escape(subject.Arm) +
                            "\", \"status\": \"" + Escape(subject.Status) + "\", \"error\": \"" + Escape(subject.Error) + "\",");
            json.AppendLine("      \"fallClip\": \"" + Escape(subject.FallClip) + "\", \"getUpClip\": \"" + Escape(subject.GetUpClip) +
                            "\", \"fallSeconds\": " + F(subject.FallSeconds) + ", \"getUpSeconds\": " + F(subject.GetUpSeconds) +
                            ", \"applyRootMotion\": " + Bool(subject.ApplyRootMotion) + ", \"sheet\": \"" + Escape(subject.Sheet) + "\",");
            json.Append("      \"frames\": [");
            for (var f = 0; f < subject.Frames.Count; f++)
            {
                var frame = subject.Frames[f];
                json.Append((f > 0 ? ", " : "") + "{ \"phase\": \"" + frame.Phase + "\", \"index\": " + frame.Index +
                            ", \"t\": " + F(frame.T) + ", \"hipHeight\": " + F(frame.HipHeight) +
                            ", \"xzDisplacement\": " + F(frame.XzDisplacement) + " }");
            }
            json.AppendLine("] }" + (i < _poseResults.Count - 1 ? "," : ""));
        }
        json.AppendLine("  ] },");
    }
}
