// LeaveFightProbe.Report.cs - leave-probe.json writer. No pass boolean anywhere: limits.md is the rule.
// Each repetition carries every sample raw (positions, displacements, encounter reads, move target,
// animator stance/weight) so the limits can be judged after the run. `errors` is non-empty only for a loud
// failure (missing reflected member, wrong return, reflection throw). A repetition that could not be
// exercised is `notExercised` with its `why`; an unfinished one is `inconclusive`. Neither ever passes.
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Core;

public static partial class LeaveFightProbe
{
    // Filled only after DestroyOwned + CaptureReadbackEnd in Collect; the refusal path replaces it with
    // the notAvailable readback (baseline is present, end read was not taken).
    private const string ReadbackPlaceholder = "__LEAVEFIGHT_READBACK__";

    private static int CountStatus(string status)
    {
        var count = 0;
        for (var i = 0; i < _reps.Count; i++)
            if (string.Equals(_reps[i].Status, status, StringComparison.Ordinal)) count++;
        return count;
    }

    private static RepRecord FindControl()
    {
        for (var i = 0; i < _reps.Count; i++) if (_reps[i].Control) return _reps[i];
        return null;
    }

    private static string WriteReport(bool hadRecorder)
    {
        return WriteReportText(BuildReport(hadRecorder).Replace(ReadbackPlaceholder, ReadbackJson()));
    }

    /// <summary>
    ///     The report text, with the readback placeholder still in it. Collect builds this while the live
    ///     subjects exist, destroys everything probe-owned, takes the end read, then replaces the
    ///     placeholder and writes the file (p7 KoFlowProbe ordering).
    /// </summary>
    private static string BuildReport(bool hadRecorder)
    {
        var json = new StringBuilder(16384);
        var control = FindControl();
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
        json.AppendLine("  \"runLabel\": \"" + RunLabel + "\",");
        json.AppendLine("  \"worktree\": \"" + Escape(Worktree) + "\",");
        json.AppendLine("  \"recorder\": \"" + (hadRecorder ? "present" : "MISSING") + "\",");
        json.AppendLine("  \"windowSeconds\": " + F(Window(Time.time)) + ",");
        json.AppendLine("  \"timedOut\": " + Bool(_timedOut) + ",");
        json.AppendLine("  \"maxRunSeconds\": " + F(MaxRunSeconds) + ",");
        json.AppendLine("  \"isPlaying\": " + Bool(Application.isPlaying) + ",");
        json.AppendLine("  \"gameState\": \"" + (GameManager.Instance != null ? GameManager.Instance.CurrentState.ToString() : "<none>") + "\",");
        json.AppendLine("  \"spawnApi\": \"" + Escape(_spawnApi) + "\",");
        json.AppendLine("  \"limits\": \"artifacts/melee/p8/limits.md is the rule; this file has no pass boolean\",");
        json.AppendLine("  \"readback\": " + ReadbackPlaceholder + ",");
        json.AppendLine("  \"reflection\": " + ReflectionJson() + ",");
        json.AppendLine("  \"outbreak\": { \"startDayBefore\": " + _outbreakStartDay + ", \"startDayAfter\": " + _outbreakStartAfter +
                        ", \"restoredTo\": " + _outbreakRestored + ", \"captured\": " + Bool(_outbreakCaptured) + " },");
        json.AppendLine("  \"spawnFault\": \"" + Escape(_spawnFault) + "\",");
        json.AppendLine("  \"squadSubject\": { \"created\": " + Bool(_squadCreated) +
                        ", \"replacements\": " + _subjectReplacements +
                        ", \"source\": \"" + Escape(_squadCreated ? "probe-owned clone of Assets/Player.prefab" : "(none)") +
                        "\", \"why\": \"" + Escape(_squadGap) + "\" },");
        json.AppendLine("  \"errors\": [");
        for (var i = 0; i < Errors.Count; i++) json.AppendLine("    \"" + Escape(Errors[i]) + "\"" + (i < Errors.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"gaps\": [");
        for (var i = 0; i < Gaps.Count; i++) json.AppendLine("    \"" + Escape(Gaps[i]) + "\"" + (i < Gaps.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"input\": { \"realClick\": \"" + _realClicks + "/" + _clickAttempts + "\", \"attempted\": " + _clickAttempts +
                        ", \"reached\": " + _realClicks + ", \"fallback\": " + (_clickAttempts - _realClicks) +
                        ", \"notAttempted\": " + (Repetitions - _clickAttempts) + ", \"why\": \"" +
                        Escape(Gaps.Count > 0 ? Gaps[0] : "(none)") + "\" },");
        json.AppendLine("  \"counts\": { \"repetitionsRequested\": " + (Repetitions * 2 + 1) +
                        ", \"repetitionsRecorded\": " + _reps.Count +
                        ", \"recorded\": " + CountStatus("recorded") +
                        ", \"notExercised\": " + CountStatus("notExercised") +
                        ", \"inconclusive\": " + CountStatus("inconclusive") +
                        ", \"exceptions\": " + _exceptions + " },");
        json.AppendLine("  \"heals\": { \"player\": " + _heals + ", \"squadSubject\": " + _subjectHeals +
                        ", \"minHealthFraction\": " + F(_minHealth) +
                        ", \"method\": \"public UnitHealth.ResetHealthToMax() below 35 % only (p6)\" },");
        json.AppendLine("  \"control\": { \"present\": " + Bool(control != null) + ", \"noClick\": " + Bool(control != null && control.Control) +
                        ", \"repetitions\": " + (control != null ? 1 : 0) +
                        ", \"stayingInFightAtFirstSample\": " + Bool(control != null && ControlStaying(control)) +
                        ", \"roundStopObserved\": " + Bool(control != null && ControlRoundStop(control)) +
                        ", \"status\": \"" + (control != null ? control.Status : "absent") + "\" },");
        json.AppendLine("  \"deaths\": [");
        for (var i = 0; i < Deaths.Count; i++)
            json.AppendLine("    { \"unit\": \"" + Escape(Deaths[i].Unit) + "\", \"source\": \"" + Escape(Deaths[i].Source) +
                            "\", \"at\": " + F(Deaths[i].At) + " }" + (i < Deaths.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        AppendRoutes(json);
        AppendScenarios(json);
        json.AppendLine("  \"repetitions\": [");
        for (var i = 0; i < _reps.Count; i++)
        {
            if (i > 0) json.AppendLine(",");
            AppendRepetition(json, _reps[i]);
        }
        json.AppendLine();
        json.AppendLine("  ],");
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
            var directory = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(ReportPath, text, new UTF8Encoding(false));
            return ReportPath;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The declared control: with NO click the player is still in the zombie's fight at 0.2 s.</summary>
    private static bool ControlStaying(RepRecord control)
    {
        if (control.Samples.Count < 2) return false;
        return control.Samples[1].ZombieInEncounter;
    }

    /// <summary>The declared control alternative: the round stopped the non-leaver while the fight was live.</summary>
    private static bool ControlRoundStop(RepRecord control)
    {
        if (!control.MoveTargetDropped) return false;
        for (var i = 0; i < control.Samples.Count; i++)
        {
            var sample = control.Samples[i];
            if (Math.Abs(sample.T - control.DropAt) > 0.001f) continue;
            return sample.ZombieInEncounter;
        }
        return false;
    }

    private static void AppendScenarios(StringBuilder json)
    {
        json.AppendLine("  \"scenario\": {");
        AppendScenario(json, "player", "player", false);
        AppendScenario(json, "control", "control-no-click", false);
        AppendScenario(json, "squad", "squad", true);
        json.AppendLine("  },");
    }

    private static void AppendScenario(StringBuilder json, string key, string subject, bool last)
    {
        var records = 0;
        var recorded = 0;
        var notExercised = 0;
        var inconclusive = 0;
        var reopened = 0;
        var realClicks = 0;
        var maxDisplacement = 0f;
        var lastDisplacement = 0f;
        var finalMoveTarget = false;
        for (var i = 0; i < _reps.Count; i++)
        {
            var rep = _reps[i];
            if (!string.Equals(rep.Subject, subject, StringComparison.Ordinal)) continue;
            records++;
            if (string.Equals(rep.Status, "recorded", StringComparison.Ordinal))
            {
                recorded++;
                lastDisplacement = rep.SubjectDisplacement;
                maxDisplacement = Mathf.Max(maxDisplacement, rep.SubjectDisplacement);
                finalMoveTarget = rep.FinalHasMoveTarget;
                if (rep.Reopened) reopened++;
            }
            else if (string.Equals(rep.Status, "notExercised", StringComparison.Ordinal)) notExercised++;
            else inconclusive++;
            if (rep.RealClick) realClicks++;
        }
        json.AppendLine("    \"" + key + "\": { \"subject\": \"" + subject + "\", \"repetitions\": " + records +
                        ", \"recorded\": " + recorded + ", \"notExercised\": " + notExercised +
                        ", \"inconclusive\": " + inconclusive + ", \"reopens\": " + reopened +
                        ", \"realClicks\": " + realClicks + ", \"lastSubjectDisplacement\": " + F(lastDisplacement) +
                        ", \"maxSubjectDisplacement\": " + F(maxDisplacement) +
                        ", \"finalHasMoveTarget\": " + Bool(finalMoveTarget) + " }" + (last ? "" : ","));
    }

    private static void AppendRepetition(StringBuilder json, RepRecord rep)
    {
        json.Append("    { \"index\": " + rep.Index + ", \"subject\": \"" + Escape(rep.Subject) +
                    "\", \"control\": " + Bool(rep.Control) + ", \"status\": \"" + rep.Status +
                    "\", \"why\": \"" + Escape(rep.Why) + "\", \"via\": \"" + Escape(rep.Via) +
                    "\", \"realClick\": " + Bool(rep.RealClick) + ", \"clickAttempted\": " + Bool(rep.ClickAttempted) +
                    ", \"openSeen\": " + Bool(rep.OpenSeen) +
                    ", \"encounterTarget\": \"" + Escape(rep.EncounterTarget) + "\", \"encounterOnSubject\": " + Bool(rep.EncounterOnSubject) +
                    ", \"openAt\": " + F(rep.OpenAt) + ", \"clickAt\": " + F(rep.ClickAt) +
                    ", \"destination\": { \"x\": " + F(rep.Destination.x) + ", \"y\": " + F(rep.Destination.y) +
                    ", \"z\": " + F(rep.Destination.z) + " }, \"spawnApi\": \"" + Escape(rep.SpawnApi) +
                    "\", \"reopened\": " + Bool(rep.Reopened) + ", \"moveTargetDropped\": " + Bool(rep.MoveTargetDropped) +
                    ", \"dropAt\": " + F(rep.DropAt) + ", \"moveTargetAtReopen\": " + Bool(rep.MoveTargetAtReopen) +
                    ", \"subjectDisplacement\": " + F(rep.SubjectDisplacement) +
                    ", \"playerDisplacement\": " + F(rep.PlayerDisplacement) +
                    ", \"zombieDisplacement\": " + F(rep.ZombieDisplacement) +
                    ", \"finalHasMoveTarget\": " + Bool(rep.FinalHasMoveTarget) + ", \"samples\": [");
        for (var i = 0; i < rep.Samples.Count; i++)
        {
            if (i > 0) json.Append(", ");
            AppendSample(json, rep.Samples[i]);
        }
        json.Append("] }");
    }

    private static void AppendSample(StringBuilder json, Sample sample)
    {
        json.Append("{\"t\":" + F(sample.T) +
                    ",\"subjectPosition\":{\"x\":" + F(sample.SubjectPosition.x) + ",\"y\":" + F(sample.SubjectPosition.y) + ",\"z\":" + F(sample.SubjectPosition.z) + "}" +
                    ",\"zombiePosition\":{\"x\":" + F(sample.ZombiePosition.x) + ",\"y\":" + F(sample.ZombiePosition.y) + ",\"z\":" + F(sample.ZombiePosition.z) + "}" +
                    ",\"playerPosition\":{\"x\":" + F(sample.PlayerPosition.x) + ",\"y\":" + F(sample.PlayerPosition.y) + ",\"z\":" + F(sample.PlayerPosition.z) + "}" +
                    ",\"distance\":" + F(sample.Distance) +
                    ",\"subjectDisplacement\":" + F(sample.SubjectDisplacement) +
                    ",\"playerDisplacement\":" + F(sample.PlayerDisplacement) +
                    ",\"zombieDisplacement\":" + F(sample.ZombieDisplacement) +
                    ",\"zombieInEncounter\":" + Bool(sample.ZombieInEncounter) +
                    ",\"playerInEncounter\":" + Bool(sample.PlayerInEncounter) +
                    ",\"subjectHasMoveTarget\":" + Bool(sample.SubjectHasMoveTarget) +
                    ",\"playerHasMoveTarget\":" + Bool(sample.PlayerHasMoveTarget) +
                    ",\"combatStance\":\"" + Escape(sample.Stance) + "\"" +
                    ",\"combatLookAtWeight\":" + F(sample.LookWeight) + "}");
    }
}
