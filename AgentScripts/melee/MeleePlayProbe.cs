// MeleePlayProbe.cs - P4 in-play probe. ONE entry per run_script call:
//   Arm (edit mode, Boot) | Start (playing, joined) | Collect (writes p4-probe.json) | Stop (harness abort).
// The recorder is static and survives Start -> Collect only inside one play-mode domain; each run_script
// call compiles a new assembly, so Collect/Stop forward to the copy that ran Start by reflection.
// Swings are forced through CombatEncounterManager.TryRequestSwing so hit/graze/miss counts are guaranteed
// while natural squad combat still runs. Never saves a scene.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Data;
using Zombera.Editor.PlayTest;
using Zombera.Environment;
using Zombera.Systems;

public static class MeleePlayProbe
{
    private const string RunLabel = "melee-play", ArtifactDirectory = "artifacts/melee", ArtifactFileName = "p4-probe.json";
    private const int ZombieCount = 6, MinimumZombies = 3;
    private const float ZombieRadius = 5f, MatchWindowSeconds = 0.25f, ForceIntervalSeconds = 0.45f;
    private const float StateMatchPassRatio = 0.95f;

    private sealed class SwingRecord
    {
        public int AttackerId;
        public CombatAttackStyle Style;
        public string Expected;
        public Animator Animator;
        public bool Visible;
        public bool Resolved;
        public bool Matched;
        public bool Counted;
        public float Deadline;
    }

    private sealed class AnimatorTrack
    {
        public Animator Animator;
        public int PrevA;
        public int PrevB;
    }

    private static readonly List<SwingRecord> Swings = new List<SwingRecord>(512);
    private static readonly Dictionary<int, float> LastSwingEnd = new Dictionary<int, float>(16);
    private static readonly Dictionary<int, AnimatorTrack> Tracks = new Dictionary<int, AnimatorTrack>(16);
    private static readonly List<ZombieController> Zombies = new List<ZombieController>(ZombieCount);
    private static readonly List<string> ExceptionSamples = new List<string>(5);

    private static Unit _anchor;
    private static CombatEncounterManager _manager;
    private static bool _recording, _subscribed, _ticking;
    private static float _startedAt, _nextForceAt, _minStamina;
    private static int _hits, _grazes, _misses, _takedowns, _resolves, _violations;
    private static int _forced, _requested, _visibleAnimators, _matched, _evaluated, _exceptionCount;
    private static string _spawnApi = "(none)";

    /// <summary>Edit mode only, active scene Boot: arm the leave-in-play harness run.</summary>
    public static string Arm()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: play mode is already active or starting.";
        var active = SceneManager.GetActiveScene();
        if (!active.IsValid() || !string.Equals(active.name, PlayTestHarness.BootSceneName, StringComparison.OrdinalIgnoreCase))
            return "REFUSED: active scene is '" + (active.IsValid() ? active.name : "<invalid>") + "', not Boot.";
        var result = PlayTestHarness.Arm(RunLabel, 5, false, false, false, true);
        if (string.IsNullOrEmpty(result) || !result.StartsWith("QUEUED", StringComparison.Ordinal))
            return result ?? "REFUSED: PlayTestHarness.Arm returned no status.";
        return result + " label=" + RunLabel;
    }

    /// <summary>Playing and world joined: spawn zombies, subscribe the recorder, start forcing swings.</summary>
    public static string Start()
    {
        if (!Application.isPlaying) return "REFUSED: not in play mode.";
        var manager = GameManager.Instance;
        if (manager == null) return "REFUSED: no GameManager in the loaded scene.";
        if (manager.CurrentState != GameState.Playing)
            return "REFUSED: world not joined yet (GameState=" + manager.CurrentState + ").";
        var units = UnitManager.Instance;
        if (units == null) return "REFUSED: no UnitManager; the session has not joined.";
        var anchor = units.FindFirstUnitByRole(UnitRole.Player) ?? units.FindFirstUnitByRole(UnitRole.SquadMember) ??
                     units.FindFirstUnitByRole(UnitRole.Survivor);
        if (anchor == null) return "REFUSED: no player/squad unit to spawn near.";
        var zombies = UnityEngine.Object.FindFirstObjectByType<ZombieManager>();
        if (zombies == null) return "REFUSED: no ZombieManager in the loaded scene.";
        if (!zombies.IsInitialized) zombies.Initialize();
        if (_recording)
            return "ALREADY RECORDING window=" + F(Time.time - _startedAt) + "s hits=" + _hits + " grazes=" + _grazes + " misses=" + _misses;

        Swings.Clear();
        LastSwingEnd.Clear();
        Tracks.Clear();
        Zombies.Clear();
        ExceptionSamples.Clear();
        _hits = _grazes = _misses = _takedowns = _resolves = _violations = 0;
        _forced = _requested = _visibleAnimators = _matched = _evaluated = _exceptionCount = 0;
        _anchor = anchor;
        _manager = CombatEncounterManager.Instance != null
            ? CombatEncounterManager.Instance
            : UnityEngine.Object.FindFirstObjectByType<CombatEncounterManager>();
        _minStamina = anchor.Stats != null ? anchor.Stats.Stamina : 0f;
        _startedAt = Time.time;
        _nextForceAt = Time.time + 1f;
        Subscribe();
        _recording = true;

        if (!_outbreakCaptured)
        {
            _outbreakStartDay = OutbreakGate.OutbreakStartDay;
            _outbreakCaptured = true;
        }
        OutbreakGate.OutbreakStartDay = 1;
        var clock = DayNightController.Instance;
        if (clock != null && clock.DayNumber < 2) clock.SetDayNumber(2);

        var zombieType = zombies.ResolveAmbientZombieTypeForSpawn();
        var spawned = new List<ZombieController>(ZombieCount);
        zombies.SpawnZombieWave(zombieType, anchor.transform.position, ZombieCount, ZombieRadius, spawned);
        _spawnApi = "ZombieManager.SpawnZombieWave(count=" + ZombieCount + ", radius=" + F(ZombieRadius) + ")";
        if (spawned.Count < MinimumZombies) SpawnFallback(zombieType, anchor.transform.position, spawned);
        foreach (var zombie in spawned) if (zombie != null) Zombies.Add(zombie);

        return "STARTED windowStart=" + F(_startedAt) + " spawned=" + Zombies.Count + " spawnApi=" + _spawnApi +
               " manager=" + (_manager != null) + " recorder=" + (_subscribed ? "subscribed" : "NO EVENT BUS");
    }

    /// <summary>Write p4-probe.json, unsubscribe and disable the probe. One call, no waiting.</summary>
    public static string Collect()
    {
        if (!_recording && TryForwardToLiveRecorder("Collect", out var forwarded)) return forwarded;
        var collectedAt = Time.time;
        var hadRecorder = _startedAt > 0f;
        Unsubscribe();
        _recording = false;
        FinalisePending();

        var window = WindowSeconds(collectedAt);
        var ratio = _evaluated > 0 ? (float)_matched / _evaluated : 0f;
        var pass = _hits > 0 && _grazes > 0 && _misses > 0 && _violations == 0 &&
                   _evaluated > 0 && ratio >= StateMatchPassRatio && _minStamina >= 0f && _exceptionCount == 0;
        var path = WriteReport(collectedAt, window, ratio, pass, hadRecorder);
        return "COLLECTED window=" + F(window) + "s hits=" + _hits + " grazes=" + _grazes + " misses=" + _misses +
               " takedowns=" + _takedowns + " resolves=" + _resolves + " violations=" + _violations +
               " forced=" + _forced + "/" + _requested + " stateMatch=" + _matched + "/" + _evaluated +
               " visible=" + _visibleAnimators + " minStamina=" + F(_minStamina) + " exceptions=" + _exceptionCount +
               " recorder=" + (hadRecorder ? "present" : "MISSING") + " pass=" + pass +
               " wrote=" + (path ?? "<write failed>");
    }

    /// <summary>End the armed or leave-in-play run through the harness so its flags are restored.</summary>
    public static string Stop()
    {
        if (_startedAt <= 0f && TryForwardToLiveRecorder("Stop", out var forwarded)) return forwarded;
        Unsubscribe();
        _recording = false;
        if (_outbreakCaptured) { OutbreakGate.OutbreakStartDay = _outbreakStartDay; _outbreakCaptured = false; }
        return PlayTestHarness.Abort();
    }

    private static bool _outbreakCaptured;
    private static int _outbreakStartDay;

    private static void SpawnFallback(ZombieType zombieType, Vector3 center, List<ZombieController> spawned)
    {
        var spawner = UnityEngine.Object.FindFirstObjectByType<ZombieSpawner>();
        if (spawner == null) return;
        var offsets = new[] { new Vector3(2.5f, 0f, 0f), new Vector3(-2.5f, 0f, 0f), new Vector3(0f, 0f, 2.5f), new Vector3(0f, 0f, -2.5f) };
        for (var i = 0; i < offsets.Length && spawned.Count < MinimumZombies; i++)
        {
            var zombie = spawner.SpawnZombie(zombieType, center + offsets[i]);
            if (zombie != null) spawned.Add(zombie);
        }
        _spawnApi += " + ZombieSpawner.SpawnZombie(fallback count=" + spawned.Count + ")";
    }

    private static void Subscribe()
    {
        if (!_ticking) { EditorApplication.update += Tick; _ticking = true; }
        Application.logMessageReceived += OnLog;
        var bus = CoreEventBus.Instance;
        if (bus == null) return;
        bus.Subscribe<CombatAttackWindupEvent>(OnWindup);
        bus.Subscribe<CombatTickResolvedEvent>(OnResolved);
        _subscribed = true;
    }

    private static void Unsubscribe()
    {
        if (_ticking) { EditorApplication.update -= Tick; _ticking = false; }
        Application.logMessageReceived -= OnLog;
        if (!_subscribed) return;
        var bus = CoreEventBus.Instance;
        if (bus != null)
        {
            bus.Unsubscribe<CombatAttackWindupEvent>(OnWindup);
            bus.Unsubscribe<CombatTickResolvedEvent>(OnResolved);
        }
        _subscribed = false;
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error) return;
        var text = condition + "\n" + stackTrace;
        if (text.IndexOf("Melee", StringComparison.OrdinalIgnoreCase) < 0 &&
            text.IndexOf("Zombera.Combat", StringComparison.OrdinalIgnoreCase) < 0 &&
            text.IndexOf("CombatEncounterManager", StringComparison.OrdinalIgnoreCase) < 0 &&
            text.IndexOf("UnitStats", StringComparison.OrdinalIgnoreCase) < 0) return;
        _exceptionCount++;
        if (ExceptionSamples.Count < 5) ExceptionSamples.Add(condition);
    }

    private static void OnWindup(CombatAttackWindupEvent e)
    {
        var now = Time.time;
        var attackerId = e.Attacker != null ? e.Attacker.GetInstanceID() : 0;
        if (LastSwingEnd.TryGetValue(attackerId, out var previousEnd) && now < previousEnd - 0.02f) _violations++;
        LastSwingEnd[attackerId] = now + e.SwingSeconds;

        var animator = e.Attacker != null ? e.Attacker.GetComponentInChildren<Animator>() : null;
        var expected = CombatSwingCatalog.StateNameFor(e.AttackStyle);
        var record = new SwingRecord
        {
            AttackerId = attackerId,
            Style = e.AttackStyle,
            Expected = expected,
            Animator = animator,
            Deadline = now + MatchWindowSeconds
        };
        record.Visible = expected != null && animator != null && IsVisible(animator);
        if (record.Visible)
        {
            _visibleAnimators++;
            if (animator != null) TrackAnimator(animator, attackerId);
        }
        if (expected == null || animator == null) record.Resolved = true;
        Swings.Add(record);
    }

    private static void OnResolved(CombatTickResolvedEvent e)
    {
        _resolves++;
        if (e.IsTakedown) _takedowns++;
        if (e.DidHit) _hits++;
        else if (e.IsGraze) _grazes++;
        else _misses++;
    }

    private static void Tick()
    {
        if (!_recording) return;
        var now = Time.time;
        PollSwings(now);
        if (now >= _nextForceAt)
        {
            _nextForceAt = now + ForceIntervalSeconds;
            TryForceSwing();
        }
        if (_anchor != null && _anchor.Stats != null)
            _minStamina = Mathf.Min(_minStamina, _anchor.Stats.Stamina);
    }

    private static void TryForceSwing()
    {
        if (_anchor == null || _manager == null || !_anchor.IsAlive) return;
        ZombieController target = null;
        for (var i = 0; i < Zombies.Count; i++)
        {
            var candidate = Zombies[i];
            if (candidate == null || candidate.Health == null || candidate.Health.IsDead) continue;
            if (candidate.Unit == null || !candidate.Unit.IsAlive) continue;
            target = candidate;
            break;
        }
        if (target == null) return;
        _requested++;
        if (_manager.TryRequestSwing(_anchor, target.Unit)) _forced++;
    }

    private static void PollSwings(float now)
    {
        foreach (var record in Swings)
        {
            if (record.Resolved) { Count(record); continue; }
            if (record.Animator == null) { record.Resolved = true; Count(record); continue; }
            GetHashPair(record.Animator, out var current, out var next);
            var expectedHash = Animator.StringToHash(record.Expected);
            if (current == expectedHash || next == expectedHash)
            {
                record.Matched = true;
                record.Resolved = true;
            }
            else if (now >= record.Deadline) record.Resolved = true;
            Count(record);
        }
    }

    private static void Count(SwingRecord record)
    {
        if (!record.Resolved || !record.Visible || record.Counted) return;
        record.Counted = true;
        _evaluated++;
        if (record.Matched) _matched++;
    }

    private static void TrackAnimator(Animator animator, int attackerId)
    {
        if (Tracks.ContainsKey(attackerId)) return;
        GetHashPair(animator, out var current, out var next);
        Tracks[attackerId] = new AnimatorTrack { Animator = animator, PrevA = current, PrevB = next };
    }

    private static void GetHashPair(Animator animator, out int current, out int next)
    {
        current = 0;
        next = 0;
        if (animator.layerCount == 0) return;
        current = animator.GetCurrentAnimatorStateInfo(0).shortNameHash;
        next = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0).shortNameHash : current;
    }

    private static bool IsVisible(Animator animator)
    {
        if (animator == null || !animator.isActiveAndEnabled) return false;
        foreach (var renderer in animator.GetComponentsInChildren<Renderer>())
            if (renderer != null && renderer.isVisible) return true;
        return false;
    }

    private static void FinalisePending()
    {
        var now = Time.time;
        PollSwings(now);
        foreach (var record in Swings)
            if (!record.Resolved) { record.Resolved = true; Count(record); }
    }

    private static bool TryForwardToLiveRecorder(string method, out string result)
    {
        result = null;
        const System.Reflection.BindingFlags statics =
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        Type live = null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("MeleePlayProbe", false);
            if (type == null || type == typeof(MeleePlayProbe)) continue;
            var started = type.GetField("_startedAt", statics);
            if (started != null && (float)started.GetValue(null) > 0f) live = type;
        }
        if (live == null) return false;
        result = "FORWARDED to " + live.Assembly.GetName().Name + ": " + live.GetMethod(method)?.Invoke(null, null);
        return true;
    }

    private static string WriteReport(float collectedAt, float window, float ratio, bool pass, bool hadRecorder)
    {
        var json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
        json.AppendLine("  \"runLabel\": \"" + RunLabel + "\",");
        json.AppendLine("  \"recorder\": \"" + (hadRecorder ? "present" : "MISSING") + "\",");
        json.AppendLine("  \"windowSeconds\": " + F(window) + ",");
        json.AppendLine("  \"isPlaying\": " + (Application.isPlaying ? "true" : "false") + ",");
        json.AppendLine("  \"gameState\": \"" + (GameManager.Instance != null ? GameManager.Instance.CurrentState.ToString() : "<none>") + "\",");
        json.AppendLine("  \"spawnedZombies\": " + Zombies.Count + ",");
        json.AppendLine("  \"spawnApi\": \"" + Escape(_spawnApi) + "\",");
        json.AppendLine("  \"forcedSwings\": " + _forced + ",");
        json.AppendLine("  \"requestedSwings\": " + _requested + ",");
        json.AppendLine("  \"hits\": " + _hits + ",");
        json.AppendLine("  \"grazes\": " + _grazes + ",");
        json.AppendLine("  \"misses\": " + _misses + ",");
        json.AppendLine("  \"takedownTicks\": " + _takedowns + ",");
        json.AppendLine("  \"totalResolves\": " + _resolves + ",");
        json.AppendLine("  \"swingCadenceViolations\": " + _violations + ",");
        json.AppendLine("  \"visibleAnimators\": " + _visibleAnimators + ",");
        json.AppendLine("  \"stateMatch\": { \"matched\": " + _matched + ", \"evaluated\": " + _evaluated + ", \"ratio\": " + F(ratio) + " },");
        json.AppendLine("  \"minStamina\": " + F(_minStamina) + ",");
        json.AppendLine("  \"meleeExceptions\": " + _exceptionCount + ",");
        json.Append("  \"exceptionSamples\": [");
        for (var i = 0; i < ExceptionSamples.Count; i++)
            json.Append((i > 0 ? ", " : string.Empty) + "\"" + Escape(ExceptionSamples[i]) + "\"");
        json.AppendLine("],");
        json.AppendLine("  \"pass\": {");
        json.AppendLine("    \"hitsGrazesMisses\": " + Bool(_hits > 0 && _grazes > 0 && _misses > 0) + ",");
        json.AppendLine("    \"cadenceZero\": " + Bool(_violations == 0) + ",");
        json.AppendLine("    \"stateMatchAtLeast95\": " + Bool(_evaluated > 0 && ratio >= StateMatchPassRatio) + ",");
        json.AppendLine("    \"staminaNonNegative\": " + Bool(_minStamina >= 0f) + ",");
        json.AppendLine("    \"meleeExceptionsZero\": " + Bool(_exceptionCount == 0) + ",");
        json.AppendLine("    \"overall\": " + Bool(pass));
        json.AppendLine("  }");
        json.AppendLine("}");
        try
        {
            var root = Directory.GetParent(Application.dataPath);
            if (root == null) return null;
            var directory = Path.Combine(root.FullName, ArtifactDirectory);
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, ArtifactFileName);
            File.WriteAllText(path, json.ToString(), new UTF8Encoding(false));
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static float WindowSeconds(float collectedAt)
    {
        return _startedAt > 0f && collectedAt >= _startedAt ? collectedAt - _startedAt : 0f;
    }

    private static string Bool(bool value) { return value ? "true" : "false"; }
    private static string F(float value) { return value.ToString("0.000", CultureInfo.InvariantCulture); }
    private static string Escape(string value) { return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\""); }
}
