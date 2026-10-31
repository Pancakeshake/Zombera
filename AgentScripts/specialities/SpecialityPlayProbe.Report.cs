// SpecialityPlayProbe.Report.cs - the report rows, the overall summary/progress strings, the plain
// JSON report writer (JsonUtility cannot read script-local types) and the small shared formatting
// helpers. Kept out of the primary file for the 500-line rule.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Data;
using Zombera.Editor.PlayTest;
using Zombera.Environment;
using Zombera.Inventory;
using Zombera.Systems;

public static partial class SpecialityPlayProbe
{
    // ── Report ────────────────────────────────────────────────────────────────────────────────

    private static CaseRow AddRow(string name, string expected)
    {
        var row = new CaseRow { Case = name, Expected = expected, Actual = string.Empty, Status = "FAIL", Note = string.Empty };
        Rows.Add(row);
        return row;
    }

    private static void SetRow(CaseRow row, bool pass, string actual, string note = null)
    {
        row.Pass = pass;
        row.Status = pass ? "PASS" : "FAIL";
        row.Actual = actual;
        row.Note = note ?? string.Empty;
    }

    private static string Summary()
    {
        var pass = _failure == null && Rows.Count > 0 && Rows.TrueForAll(row => row.Pass) &&
                   _exceptionCount == 0 && _statsRestored && _weaponRestored && _ammoRestored && _outbreakRestored &&
                   _autoEngageRestored;
        return "overall=" + (pass ? "PASS" : "FAIL") + " cases=" + Rows.Count + " exceptions=" + _exceptionCount +
               " statsRestored=" + Bool(_statsRestored) + " weaponRestored=" + Bool(_weaponRestored) +
               " ammoRestored=" + Bool(_ammoRestored) + " outbreakRestored=" + Bool(_outbreakRestored) +
               " autoEngageRestored=" + Bool(_autoEngageRestored) + " wrote=" + _reportPath;
    }

    private static string Progress()
    {
        return "cases=" + Rows.Count + (Rows.Count > 0 ? " last=" + Rows[Rows.Count - 1].Case : string.Empty) +
               " exceptions=" + _exceptionCount;
    }

    private static void WriteReport()
    {
        var pass = _failure == null && Rows.Count > 0 && Rows.TrueForAll(row => row.Pass) &&
                   _exceptionCount == 0 && _statsRestored && _weaponRestored && _ammoRestored && _outbreakRestored &&
                   _autoEngageRestored;
        var json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
        json.AppendLine("  \"runLabel\": \"" + RunLabel + "\",");
        json.AppendLine("  \"outDir\": \"" + Escape(OutDir) + "\",");
        json.AppendLine("  \"isPlaying\": " + Bool(Application.isPlaying) + ",");
        json.AppendLine("  \"gameState\": \"" + (GameManager.Instance != null ? GameManager.Instance.CurrentState.ToString() : "<none>") + "\",");
        json.AppendLine("  \"spawnedZombies\": " + _spawnedZombies + ",");
        json.AppendLine("  \"spawnedByWave\": " + _spawnedByWave + ",");
        json.AppendLine("  \"spawnedByFallback\": " + _spawnedByFallback + ",");
        json.AppendLine("  \"failure\": " + (string.IsNullOrEmpty(_failure) ? "null" : "\"" + Escape(_failure) + "\"") + ",");
        json.AppendLine("  \"cases\": [");
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            json.Append("    { \"case\": \"" + Escape(row.Case) + "\", \"expected\": \"" + Escape(row.Expected) +
                        "\", \"actual\": \"" + Escape(row.Actual) + "\", \"status\": \"" + row.Status +
                        "\", \"pass\": " + Bool(row.Pass) + ", \"note\": \"" + Escape(row.Note) + "\" }");
            json.AppendLine(i == Rows.Count - 1 ? string.Empty : ",");
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"exceptions\": " + _exceptionCount + ",");
        json.Append("  \"exceptionSamples\": [");
        for (var i = 0; i < Exceptions.Count; i++)
            json.Append((i > 0 ? ", " : string.Empty) + "\"" + Escape(Exceptions[i]) + "\"");
        json.AppendLine("],");
        json.AppendLine("  \"statsRestored\": " + Bool(_statsRestored) + ",");
        json.AppendLine("  \"weaponRestored\": " + Bool(_weaponRestored) + ",");
        json.AppendLine("  \"ammoRestored\": " + Bool(_ammoRestored) + ",");
        json.AppendLine("  \"outbreakRestored\": " + Bool(_outbreakRestored) + ",");
        json.AppendLine("  \"autoEngageRestored\": " + Bool(_autoEngageRestored) + ",");
        json.AppendLine("  \"overall\": \"" + (pass ? "PASS" : "FAIL") + "\"");
        json.AppendLine("}");
        try
        {
            Directory.CreateDirectory(OutDir);
            File.WriteAllText(_reportPath, json.ToString(), new UTF8Encoding(false));
        }
        catch (Exception exception)
        {
            _failure = "report write failed: " + Describe(exception);
        }
    }

    private static string OutDir
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("SPECIALITY_PROBE_OUT");
            return Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? DefaultOutDir : configured);
        }
    }

    // ── Small helpers ────────────────────────────────────────────────────────────────────────

    private static UnitStatKey[] SpecialityKeys()
    {
        var all = UnitStatCatalog.TrainableStatKeys;
        var keys = new List<UnitStatKey>(5);
        for (var i = 0; i < all.Length; i++)
            if (UnitStatCatalog.HasBase(all[i])) keys.Add(all[i]);
        return keys.ToArray();
    }

    private static void SetLevels(params object[] pairs)
    {
        for (var i = 0; i + 1 < pairs.Length; i += 2)
        {
            var key = (UnitStatKey)pairs[i];
            var level = (int)pairs[i + 1];
            _stats.SetStat(key, level);
            _stats.SetStatProgress(key, level, 0f);
        }
    }

    private static float[] XpOf(params UnitStatKey[] keys)
    {
        var values = new float[keys.Length];
        for (var i = 0; i < keys.Length; i++) values[i] = _stats.GetStatExperience(keys[i]);
        return values;
    }

    private static string Describe(Exception exception)
    {
        return exception.GetType().Name + ": " + exception.Message;
    }

    private static string Bool(bool value) { return value ? "true" : "false"; }
    private static string F(float value) { return value.ToString("0.000", CultureInfo.InvariantCulture); }
    private static string FloatOrNa(float value) { return float.IsNaN(value) ? "n/a" : F(value); }

    /// <summary>
    ///     Which TryRequestSwing guard most likely refused the stamina case, from the state the probe can
    ///     read: liveness, CombatPermission.CanAttack, stamina, the swing clock and the encounter flag.
    /// </summary>
    private static string SwingRefusal(Unit target)
    {
        var playerAlive = _player != null && _player.IsAlive;
        var targetAlive = target != null && target.IsAlive && target.Health != null && !target.Health.IsDead;
        var canAttack = target != null && CombatPermission.CanAttack(_player, target);
        var swinging = _manager.IsUnitSwinging(_player);
        var inEncounter = _manager.IsUnitInEncounter(_player);
        var probable = "unreadable guard";
        if (!playerAlive || !targetAlive) probable = "unit dead";
        else if (!canAttack) probable = "CombatPermission.CanAttack";
        else if (swinging) probable = "busy _swingClock";
        else if (inEncounter) probable = "encounter holding the clock";
        else if (_stats.Stamina <= 0f) probable = "_stats.Stamina";
        return "TryRequestSwing refused after " + _staminaTries + " tries/" + F(SwingRetrySeconds) +
               "s: playerAlive=" + Bool(playerAlive) + " targetAlive=" + Bool(targetAlive) +
               " canAttack=" + Bool(canAttack) + " stamina=" + F(_stats.Stamina) + "/" + F(_stats.MaxStamina) +
               " swinging=" + Bool(swinging) + " inEncounter=" + Bool(inEncounter) + " probable=" + probable;
    }

    private static string Escape(string value)
    {
        return (value ?? string.Empty)
            .Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
}
