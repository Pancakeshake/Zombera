// CraftedItemsProbe.Report.cs - crafted-items-probe.json. Raw values only; no pass boolean. limits.md is the rule.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public static partial class CraftedItemsProbe
{
    private static string WriteReport(bool hadRecorder)
    {
        // Condition 1: restore first, then read the LIVE components, then write - never assume the state.
        EnsurePlayerAutoCombatReadBack();
        var json = new StringBuilder(8192);
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
        json.AppendLine("  \"runLabel\": \"" + RunLabel + "\",");
        json.AppendLine("  \"worktree\": \"" + Escape(Worktree) + "\",");
        json.AppendLine("  \"recorder\": \"" + (hadRecorder ? "present" : "MISSING") + "\",");
        json.AppendLine("  \"windowSeconds\": " + F(Window(Time.time)) + ",");
        json.AppendLine("  \"timedOut\": " + Bool(_timedOut) + ",");
        json.AppendLine("  \"maxRunSeconds\": " + F(MaxRunSeconds) + ",");
        json.AppendLine("  \"requestsPerItem\": " + RequestsPerItem + ",");
        json.AppendLine("  \"requestGapSeconds\": " + F(RequestGapSeconds) + ",");
        json.AppendLine("  \"spawnApi\": \"" + Escape(_spawnApi) + "\",");
        json.AppendLine("  \"limits\": \"artifacts/melee/p9/limits.md is the rule; this file has no pass boolean\",");
        json.AppendLine("  \"outbreak\": { \"startDayBefore\": " + _outbreakStartDay + ", \"startDayAfter\": " + _outbreakStartAfter +
                        ", \"restoredTo\": " + _outbreakRestored + ", \"captured\": " + Bool(_outbreakCaptured) + " },");
        json.AppendLine("  \"reflection\": { \"checked\": " + _preflightChecked + ", \"missing\": " + _preflightMissing +
                        ", \"summary\": \"" + Escape(_preflightSummary) + "\" },");
        json.AppendLine("  \"recipes\": { \"source\": \"" + Escape(_recipeCatalogSource) + "\", \"read\": " + Bool(_recipeCatalogRead) +
                        ", \"items\": [");
        for (var i = 0; i < RecipeReads.Count; i++) AppendRecipe(json, RecipeReads[i], i < RecipeReads.Count - 1);
        json.AppendLine("  ] },");
        json.AppendLine("  \"heals\": { \"player\": " + _heals + ", \"method\": \"public UnitHealth.ResetHealthToMax() below 35 % only (p6)\" },");
        json.AppendLine("  \"attackerReplacements\": " + _attackerReplacements + ",");
        json.AppendLine("  \"maxAttackerReplacements\": " + MaxAttackerReplacements + ",");
        // Raw count only: >= the cap is NOT VERIFIED (limits.md), never a pass.
        json.AppendLine("  \"replacementCapReached\": " + Bool(_attackerReplacements >= MaxAttackerReplacements) + ",");
        json.AppendLine("  \"stopReason\": \"" + Escape(_stopReason) + "\",");
        json.AppendLine("  \"exceptions\": " + _exceptions + ",");
        json.AppendLine("  \"requestFailures\": " + _requestFailures + ",");
        json.AppendLine("  \"gates\": { \"autoEngageField\": \"" + AutoEngageKey + "\", \"autoEngageResolved\": " +
                        Bool(_autoEngageField != null) + ", \"autoEngageCaptured\": " + Bool(_autoEngageCaptured) +
                        ", \"autoEngageWasCaptured\": " + Bool(_autoEngageWasCaptured) +
                        ", \"autoEngageRestored\": " + Bool(_autoEngageRestored) +
                        ", \"playerAutoCombatOff\": " + Bool(_playerAutoCombatOff) +
                        ", \"playerAutoCombatWasOff\": " + Bool(_playerAutoCombatWasOff) +
                        ", \"playerAutoCombatFound\": " + PlayerAutoCombat.Count +
                        ", \"playerAutoCombatRestored\": " + Bool(_playerAutoCombatRestored) +
                        ", \"playerAutoCombatReadBack\": " + Bool(_autoCombatReadBackDone) +
                        ", \"playerAutoCombatReadBackSummary\": \"" + Escape(AutoCombatReadBackSummary()) + "\"" +
                        ", \"foreignTicks\": " + _foreignTicks + ", \"foreignPlayerTicks\": " + _foreignPlayerTicks +
                        ", \"foreignZombieTicks\": " + _foreignZombieTicks + ", \"foreignDamage\": " + F(_foreignDamage) +
                        ", \"swingTimeouts\": " + _swingTimeouts + ", \"timeoutMarginSeconds\": " + F(TimeoutMarginSeconds) +
                        ", \"waitForClearMaxSeconds\": " + F(WaitForClearMaxSeconds) +
                        ", \"squadAutoEngage\": [");
        for (var i = 0; i < AutoCombatReadbacks.Count; i++)
        {
            var r = AutoCombatReadbacks[i];
            json.Append("    { \"component\": \"" + Escape(r.Component) + "\", \"instanceId\": " + r.InstanceId +
                        ", \"enabledBefore\": \"" + r.EnabledBefore + "\", \"enabledAfter\": \"" + r.EnabledAfter +
                        "\", \"disabledByProbe\": " + Bool(r.DisabledByProbe) + ", \"state\": \"" + r.State + "\" }" +
                        (i < AutoCombatReadbacks.Count - 1 ? "," : ""));
            json.AppendLine();
        }
        json.AppendLine("  ] },");
        json.AppendLine("  \"refusals\": [");
        for (var i = 0; i < Refusals.Count; i++) json.AppendLine("    \"" + Escape(Refusals[i]) + "\"" + (i < Refusals.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"gaps\": [");
        for (var i = 0; i < Gaps.Count; i++) json.AppendLine("    \"" + Escape(Gaps[i]) + "\"" + (i < Gaps.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"errors\": [");
        for (var i = 0; i < Errors.Count; i++) json.AppendLine("    \"" + Escape(Errors[i]) + "\"" + (i < Errors.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"deaths\": [");
        for (var i = 0; i < Deaths.Count; i++)
            json.AppendLine("    { \"unit\": \"" + Escape(Deaths[i].Unit) + "\", \"source\": \"" + Escape(Deaths[i].Source) +
                            "\", \"sourceRole\": \"" + Escape(Deaths[i].SourceRole) + "\", \"health\": " + F(Deaths[i].Health) +
                            ", \"damageTotal\": " + F(Deaths[i].DamageTotal) + ", \"lastDamageAt\": " + F(Deaths[i].LastDamageAt) +
                            ", \"at\": " + F(Deaths[i].At) + " }" + (i < Deaths.Count - 1 ? "," : ""));
        json.AppendLine("  ],");
        json.AppendLine("  \"items\": [");
        for (var i = 0; i < Results.Count; i++)
        {
            if (i > 0) json.AppendLine(",");
            AppendResult(json, Results[i]);
        }
        json.AppendLine();
        json.AppendLine("  ],");
        json.Append("  \"events\": [");
        for (var i = 0; i < Events.Count; i++) json.Append((i > 0 ? ", " : "") + "\"" + Escape(Events[i]) + "\"");
        json.AppendLine("]");
        json.AppendLine("}");

        try
        {
            var directory = Path.GetDirectoryName(ReportPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(ReportPath, json.ToString(), new UTF8Encoding(false));
            return ReportPath;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void AppendRecipe(StringBuilder json, RecipeRead r, bool comma)
    {
        json.Append("    { \"itemId\": \"" + Escape(r.ItemId) + "\", \"status\": \"" + r.Status +
                    "\", \"why\": \"" + Escape(r.Why) + "\", \"present\": " + Bool(r.Present) +
                    ", \"recipeId\": \"" + Escape(r.RecipeId) + "\", \"outputs\": [");
        for (var i = 0; i < r.Outputs.Count; i++)
        {
            var line = r.Outputs[i];
            json.Append("{ \"defId\": \"" + Escape(line.DefId) + "\", \"qty\": " + line.Qty +
                        ", \"resolves\": " + Bool(line.Resolves) + ", \"isAuthoredItem\": " + Bool(line.IsAuthoredItem) + " }" +
                        (i < r.Outputs.Count - 1 ? ", " : ""));
        }
        json.Append("], \"ingredients\": [");
        for (var i = 0; i < r.Ingredients.Count; i++)
        {
            var line = r.Ingredients[i];
            json.Append("{ \"kind\": \"" + line.Kind + "\", \"value\": \"" + Escape(line.Value) + "\", \"qty\": " + line.Qty +
                        ", \"resolves\": " + Bool(line.Resolves) + " }" + (i < r.Ingredients.Count - 1 ? ", " : ""));
        }
        json.Append("] }" + (comma ? "," : ""));
        json.AppendLine();
    }

    private static void AppendResult(StringBuilder json, ItemResult r)
    {
        json.Append("    { \"itemId\": \"" + Escape(r.ItemId) + "\", \"control\": " + Bool(r.Control) +
                    ", \"status\": \"" + r.Status + "\", \"why\": \"" + Escape(r.Why) + "\"" +
                    ", \"resolved\": " + Bool(r.Resolved) + ", \"equipped\": " + Bool(r.Equipped) +
                    ", \"classInt\": " + r.ClassInt + ", \"weaponId\": \"" + Escape(r.WeaponId) + "\"" +
                    ", \"weaponBaseDamage\": " + F(r.WeaponBaseDamage) +
                    ", \"classProfile\": { \"reach\": " + F(r.ClassReach) + ", \"lightDamage\": " + F(r.ClassLightDamage) +
                    ", \"heavyDamage\": " + F(r.ClassHeavyDamage) + ", \"lightSwingSeconds\": " + F(r.ClassLightSwingSeconds) +
                    ", \"lightStamina\": " + F(r.ClassLightStamina) + " }" +
                    ", \"resolvedProfile\": { \"reach\": " + F(r.ProfileReach) + ", \"lightDamage\": " + F(r.ProfileLightDamage) +
                    ", \"heavyDamage\": " + F(r.ProfileHeavyDamage) + " }" +
                    ", \"visualAppeared\": " + Bool(r.VisualAppeared) +
                    ", \"requests\": " + r.Requests + ", \"requestFailures\": " + r.RequestFailures +
                    ", \"requestRefusal\": \"" + Escape(r.RequestRefusal) + "\", \"ticks\": " + r.Ticks +
                    ", \"tickDamage\": " + F(r.TickDamage) +
                    ", \"landed\": " + Bool(r.Landed) + ", \"damage\": " + F(r.Damage) +
                    ", \"itemStartHealth\": " + F(r.ItemStartHealth) + ", \"healthAtRequest\": " + F(r.HealthAtRequest) +
                    ", \"healthAtTick\": " + F(r.HealthAtTick) + ", \"healthDelta\": " + F(r.HealthDelta) +
                    ", \"damageMatchesTick\": " + Bool(r.DamageMatchesTick) + ", \"foreignDamage\": " + F(r.ForeignDamage) +
                    ", \"healthSource\": \"" + Escape(r.HealthSource) + "\"" +
                    ", \"windupEncounterId\": " + r.WindupEncounterId +
                    ", \"windupAttackStyle\": \"" + Escape(r.WindupAttackStyle) + "\"" +
                    ", \"playerInEncounterBefore\": " + Bool(r.PlayerInEncounterBefore) +
                    ", \"zombieInEncounterBefore\": " + Bool(r.ZombieInEncounterBefore) +
                    ", \"zombieHealthBefore\": " + F(r.ZombieHealthBefore) + ", \"zombieHealthAfter\": " + F(r.ZombieHealthAfter) +
                    ", \"exceptions\": " + r.Exceptions + " }");
    }
}
