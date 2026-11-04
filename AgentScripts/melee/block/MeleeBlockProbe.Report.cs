// MeleeBlockProbe.Report.cs - the p6-probe.json writer and its counts. Split from .Rounds.cs for the
// 500-line rule; no behaviour lives here beyond serialising the round list and the top-level counters.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.Combat;
using Zombera.Core;

public static partial class MeleeBlockProbe
{
    /// <summary>Appends the per-scenario counts, exceptions, disagreements and every round.</summary>
    private static void AppendRoundsJson(StringBuilder json)
    {
        json.AppendLine("  \"roundsRequested\": 12,"); // target resolved rounds, not attempts
        json.AppendLine("  \"roundsCompleted\": " + CountResolved() + ",");
        json.AppendLine("  \"attempts\": " + CountAttempts() + ",");
        json.AppendLine("  \"foreignTicks\": " + _foreignTicks + ",");
        json.AppendLine("  \"roundTimeouts\": " + _roundTimeouts + ",");
        json.AppendLine("  \"missesDiscarded\": " + CountMisses() + ",");
        json.AppendLine("  \"inconclusive\": " + CountInconclusive() + ",");
        AppendScenarioCounts(json);
        json.AppendLine("  \"exceptions\": " + _exceptionCount + ",");
        json.Append("  \"exceptionSamples\": [");
        for (var i = 0; i < ExceptionSamples.Count; i++)
            json.Append((i > 0 ? ", " : string.Empty) + "\"" + Escape(ExceptionSamples[i]) + "\"");
        json.AppendLine("],");
        json.Append("  \"disagreements\": [");
        for (var i = 0; i < _disagreements.Count; i++)
            json.Append((i > 0 ? ", " : string.Empty) + "\"" + Escape(_disagreements[i]) + "\"");
        json.AppendLine("],");
        json.AppendLine("  \"rounds\": [");
        for (var i = 0; i < _rounds.Count; i++)
        {
            if (i > 0) json.AppendLine(",");
            AppendRound(json, _rounds[i]);
        }
        json.AppendLine();
        json.AppendLine("  ]");
    }

    /// <summary>Resolved means a non-miss round: a discarded MISS is not evidence and does not count.</summary>
    private static int CountResolved()
    {
        var count = 0;
        foreach (var round in _rounds) if (round.Finalised && !round.Discarded) count++;
        return count;
    }

    private static int CountAttempts()
    {
        var count = 0;
        foreach (var round in _rounds) if (round.Finalised && round.AttemptSpent) count++;
        return count;
    }

    private static int CountMisses()
    {
        var count = 0;
        for (var i = 0; i < _misses.Length; i++) count += _misses[i];
        return count;
    }

    /// <summary>A scenario that ended below 3 resolved rounds is inconclusive and must not pass.</summary>
    private static int CountInconclusive()
    {
        var count = 0;
        for (var i = 0; i < _resolved.Length; i++) if (_resolved[i] < RoundsPerScenario) count++;
        return count;
    }

    private static void AppendScenarioCounts(StringBuilder json)
    {
        json.AppendLine("  \"scenarios\": {");
        for (var s = 0; s < 4; s++)
        {
            var name = ((BlockScenario)s).ToString().ToUpperInvariant();
            var count = 0;
            var matched = 0;
            foreach (var round in _rounds)
            {
                if (!round.Finalised || round.Discarded || round.Scenario != (BlockScenario)s) continue;
                count++;
                if (Matches(round)) matched++;
            }
            json.AppendLine("    \"" + name + "\": { \"rounds\": " + count + ", \"matched\": " + matched +
                            ", \"attempts\": " + _attempts[s] + ", \"missesDiscarded\": " + _misses[s] +
                            ", \"inconclusive\": " + Bool(_resolved[s] < RoundsPerScenario) + " }" +
                            (s < 3 ? "," : string.Empty));
        }
        json.AppendLine("  },");
    }

    private static void AppendRound(StringBuilder json, RoundRecord round)
    {
        json.Append("    { \"scenario\": \"" + round.Scenario.ToString().ToUpperInvariant() +
                    "\", \"expected\": \"" + round.Expected + "\", \"observed\": \"" + round.Observed +
                    "\", \"match\": " + Bool(Matches(round)) +
                    ", \"discarded\": " + Bool(round.Discarded) +
                    ", \"timedOut\": " + Bool(round.TimedOut) +
                    ", \"graze\": " + Bool(round.Graze) +
                    ", \"grazeIncoming\": " + F(round.GrazeIncoming) +
                    ", \"attempt\": " + round.Attempt +
                    ", \"attemptSpent\": " + Bool(round.AttemptSpent) +
                    ", \"requestAttempted\": " + Bool(round.RequestAttempted) +
                    ", \"requestAccepted\": " + Bool(round.RequestAccepted) +
                    ", \"requestSwingingBefore\": " + Bool(round.RequestSwingingBefore) +
                    ", \"requestRefusal\": \"" + Escape(round.RequestRefusal ?? string.Empty) + "\"" +
                    ", \"windupEncounterId\": " + round.WindupEncounterId +
                    ", \"swingSeconds\": " + F(round.SwingSeconds) +
                    ", \"zombieStamina\": { \"before\": " + F(round.ZombieStaminaBefore) +
                    ", \"after\": " + F(round.ZombieStaminaAfter) + " }" +
                    ", \"ticks\": " + round.Ticks + ", \"blockedEvents\": " + round.BlockedEvents +
                    ", \"breakEvents\": " + round.BreakEvents +
                    ", \"tick\": { \"didHit\": " + Bool(round.Tick.DidHit) + ", \"isGraze\": " + Bool(round.Tick.IsGraze) +
                    ", \"isCritical\": " + Bool(round.Tick.IsCritical) + ", \"damage\": " + F(round.Tick.Damage) + " }" +
                    ", \"blocked\": { \"damageAfterBlock\": " + F(round.Blocked.DamageAfterBlock) +
                    ", \"parried\": " + Bool(round.Blocked.Parried) + " }" +
                    ", \"broken\": { \"outOfStamina\": " + Bool(round.OutOfStamina) + " }" +
                    ", \"health\": { \"before\": " + F(round.HealthBefore) + ", \"after\": " + F(round.HealthAfter) +
                    ", \"delta\": " + F(round.HealthBefore - round.HealthAfter) + " }" +
                    ", \"stamina\": { \"before\": " + F(round.StaminaBefore) + ", \"after\": " + F(round.StaminaAfter) +
                    ", \"delta\": " + F(round.StaminaBefore - round.StaminaAfter) + " }" +
                    ", \"animatorState\": \"" + Escape(round.AnimatorState) +
                    "\", \"zombieWindupState\": \"" + Escape(round.ZombieWindupState) +
                    "\", \"at\": " + F(round.At) + " }");
    }

    /// <summary>Writes the JSON next to this probe's partials, never into the LIVE project.</summary>
    private static string WriteReport(float collectedAt, bool hadRecorder)
    {
        // Restore, then read the live components, then write: the report must carry the read-back even on
        // the path where TimeOut writes and then exits play itself.
        EnsurePlayerAutoCombatReadBack();
        var json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
        json.AppendLine("  \"runLabel\": \"" + RunLabel + "\",");
        json.AppendLine("  \"worktree\": \"" + Escape(Worktree) + "\",");
        json.AppendLine("  \"recorder\": \"" + (hadRecorder ? "present" : "MISSING") + "\",");
        json.AppendLine("  \"windowSeconds\": " + F(WindowSeconds(collectedAt)) + ",");
        json.AppendLine("  \"timedOut\": " + Bool(_timedOut) + ",");
        json.AppendLine("  \"maxRunSeconds\": " + F(MaxRunSeconds) + ",");
        json.AppendLine("  \"isPlaying\": " + Bool(Application.isPlaying) + ",");
        json.AppendLine("  \"gameState\": \"" +
                        (GameManager.Instance != null ? GameManager.Instance.CurrentState.ToString() : "<none>") + "\",");
        json.AppendLine("  \"anchor\": \"" + Escape(_anchor != null ? _anchor.name : "<none>") + "\",");
        json.AppendLine("  \"arena\": { \"x\": " + F(_arena.x) + ", \"y\": " + F(_arena.y) + ", \"z\": " + F(_arena.z) + " },");
        json.AppendLine("  \"spawnApi\": \"" + Escape(_spawnApi) + "\",");
        json.AppendLine("  \"outbreakStartDayBefore\": " + _outbreakStartDay + ",");
        json.AppendLine("  \"outbreakStartDayAfter\": " + _outbreakStartDayAfter + ",");
        json.AppendLine("  \"reflection\": { \"checked\": " + _reflectionChecked + ", \"missing\": " + _reflectionMissing +
                        ", \"summary\": \"" + Escape(_reflectionSummary) + "\" },");
        json.AppendLine("  \"requestFailures\": " + _requestFailures + ",");
        json.AppendLine("  \"healsApplied\": " + _heals + ",");
        json.AppendLine("  \"minHealthFraction\": " + F(_minHealthFraction) + ",");
        AppendAttackerJson(json);
        AppendRoundsJson(json);
        json.AppendLine("}");
        try
        {
            var directory = System.IO.Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(directory)) System.IO.Directory.CreateDirectory(directory);
            System.IO.File.WriteAllText(ReportPath, json.ToString(), new UTF8Encoding(false));
            return ReportPath;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    ///     A graze that reaches a held block carries its own, already graze-reduced incoming amount.
    ///     Limits 4 and 6 are checked against that amount, never against a full hit.
    /// </summary>
    private static void CheckGraze(RoundRecord record)
    {
        var reduction = MeleeDefenseRules.DamageReduction(MeleeLevel());
        var damage = record.Blocked.DamageAfterBlock;
        switch (record.Observed)
        {
            case "PARRIED":
                record.GrazeIncoming = 0f; // the parry takes the whole amount; 0 is all that is observable
                return;
            case "BLOCKED":
                // Block: DamageTaken = grazeIncoming * (1 - reduction).
                record.GrazeIncoming = reduction < 1f ? damage / (1f - reduction) : 0f;
                if (record.GrazeIncoming <= 0f || damage <= 0f || damage >= record.GrazeIncoming)
                    _disagreements.Add(Describe(record, "graze block damage " + F(damage) +
                        " not below its own incoming " + F(record.GrazeIncoming)));
                if (Mathf.Abs((record.HealthBefore - record.HealthAfter) - damage) > 0.01f)
                    _disagreements.Add(Describe(record, "graze block health delta " +
                        F(record.HealthBefore - record.HealthAfter) + " != damageAfterBlock " + F(damage)));
                return;
            case "BREAK":
                // Break: DamageTaken = incoming unchanged, i.e. the graze's own reduced amount.
                record.GrazeIncoming = damage;
                if (record.GrazeIncoming <= 0f)
                    _disagreements.Add(Describe(record, "graze break has no incoming amount"));
                else if (Mathf.Abs((record.HealthBefore - record.HealthAfter) - record.GrazeIncoming) > 0.01f)
                    _disagreements.Add(Describe(record, "graze break health delta " +
                        F(record.HealthBefore - record.HealthAfter) + " != graze incoming " + F(record.GrazeIncoming)));
                return;
        }
    }

    private static float MeleeLevel()
    {
        return _anchor != null && _anchor.Stats != null ? _anchor.Stats.GetStatValue(UnitStatKey.Melee) : 1f;
    }

    private static string RoundsSummary()
    {
        var builder = new StringBuilder();
        foreach (var scenario in new[] { "CONTROL", "BLOCKED", "PARRIED", "BREAK" })
        {
            var count = 0;
            var matched = 0;
            foreach (var round in _rounds)
            {
                if (!round.Finalised || round.Discarded ||
                    !string.Equals(round.Expected, scenario, StringComparison.Ordinal)) continue;
                count++;
                if (Matches(round)) matched++;
            }
            if (builder.Length > 0) builder.Append(' ');
            builder.Append(scenario).Append('=').Append(matched).Append('/').Append(count);
        }
        return builder.ToString();
    }

    private static string StateLabel(Animator animator)
    {
        if (animator == null || animator.layerCount == 0) return "<no animator>";
        var hash = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        if (animator.IsInTransition(0)) hash = animator.GetNextAnimatorStateInfo(0).shortNameHash;
        var rows = CombatSwingCatalog.Rows;
        for (var i = 0; i < rows.Length; i++)
            if (rows[i] != null && !string.IsNullOrEmpty(rows[i].StateName) &&
                Animator.StringToHash(rows[i].StateName) == hash) return rows[i].StateName;
        var controller = animator.runtimeAnimatorController;
        if (controller != null)
        {
            var clips = controller.animationClips;
            for (var i = 0; i < clips.Length; i++)
                if (clips[i] != null && Animator.StringToHash(clips[i].name) == hash) return clips[i].name;
        }
        return "hash:" + hash;
    }
}
