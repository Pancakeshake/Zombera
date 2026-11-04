#if UNITY_EDITOR
// KoFlowProbe.cs - P7 in-play probe for the KO flow: takedown -> out -> wake/tie/free/kill, the zombie
// reaction, the real choice panel, the loot refusal and the pose contact sheets. Modelled on
// artifacts/melee/p6/MeleeBlockProbe*.cs: Arm (edit mode, Boot) | Start (playing, joined) | Collect
// (writes ko-probe.json) | Stop (harness abort).
// Safety rules copied from p6: never touch save/delete APIs, never save a scene or SaveAssets, keep the
// player alive, spawn nothing this probe does not own, destroy the ~ root, every spawned zombie, every
// camera/RenderTexture and any spawned unit on EVERY exit (Collect, Stop, refusal, MaxRunSeconds timeout,
// ExitingPlayMode), restore every changed static. The report carries no pass boolean;
// artifacts/melee/p7/limits.md is the rule. A scenario that could not be exercised is reported
// notExercised, never passed. Every reflected member is listed by Preflight at Start; a missing one ends
// the run as an error naming it (see KoFlowProbe.Reflection.cs).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Editor.PlayTest;
using Zombera.Environment;
using Zombera.Interaction;
using Zombera.Systems;
using Zombera.UI;

public static partial class KoFlowProbe
{
    private const string RunLabel = "ko-flow-p7";
    private const string Worktree = "A:\\Zombera\\.claude\\worktrees\\melee-weapons-da2553";
    private const string ReportPath = Worktree + "\\artifacts\\melee\\p7\\ko-probe.json";
    private const string FramesDir = Worktree + "\\artifacts\\melee\\p7\\frames";
    private const float MaxRunSeconds = 190f; // ends well inside the 270 s slot
    private const float KoSeconds = 3f;       // only via public Apply(seconds); real 60-180 s does not fit
    private const float HoverSeconds = 0.35f;

    private static Unit _player, _survivor, _second, _third;
    private static UnitKnockout _koOut, _koTied, _koKilled;
    private static CombatEncounterManager _manager;
    private static PlayerInputController _input;
    private static GameObject _root;
    private static bool _recording, _ticking, _subscribed, _timedOut, _playModeSubscribed, _outbreakCaptured, _inconclusive;
    // P7i (p9 model): the auto-engage field alone does not stop an encounter's own swing. Both are gated for
    // the run and restored on every exit path. Every reported value below is READ BACK from the live
    // component/field after the restore, never a count of writes.
    private sealed class AutoCombatRecord
    {
        public SquadAutoEngage Component;
        public string Name = "";
        public int InstanceId;
        public bool EnabledBefore;
        public bool DisabledByProbe;
    }

    private sealed class AutoCombatReadback
    {
        public string Component = "", EnabledBefore = "missing", EnabledAfter = "missing", State = "missing";
        public int InstanceId;
        public bool DisabledByProbe;
    }

    // Never cleared by the restore: it is the list the report reads back after the restore ran.
    private static readonly System.Collections.Generic.List<AutoCombatRecord> _playerAutoCombat =
        new System.Collections.Generic.List<AutoCombatRecord>(2);
    private static readonly System.Collections.Generic.List<AutoCombatReadback> _playerAutoCombatReadbacks =
        new System.Collections.Generic.List<AutoCombatReadback>(2);
    private static bool _playerAutoCombatOff, _playerAutoCombatWasOff, _playerAutoCombatReadBackDone;
    private static int _playerAutoCombatFound, _playerAutoCombatDisabled;
    private static bool _autoEngageCaptured;
    private static float _autoEngageWas, _autoEngageBefore = float.NaN, _autoEngageAfter = float.NaN;
    private static bool _autoEngageObserved;
    private static int _autoEngageRestored;
    private static int _subjectReplacements, _subjectHeals;
    // run_script compiles a fresh assembly per call; these mark the assembly that owns the run so a
    // later Collect/Stop forwards to it instead of writing an empty ko-probe.json (p6 contract).
    private static bool _armed, _stopped;
    private static int _outbreakStartDay;
    private static float _startedAt, _next, _minHealth = 1f;
    private static int _heals, _exceptions, _knockoutEnded, _unitFreed, _unitTied, _unitDeath, _zombieDamage;
    private static string _phase = "idle", _spawned = "(none)", _pose = "notExercised";
    private static float _koPosition, _orderPositionBefore, _orderPositionAfter;
    private static bool _moveToRefused, _agentStopped, _orderAcceptedBeforeHold, _orderAcceptedAfterHold;
    private static readonly List<string> Gaps = new List<string>(12);
    private static readonly List<string> Errors = new List<string>(8);
    private static readonly List<string> Events = new List<string>(24);
    private static readonly List<Unit> _pool = new List<Unit>(8);
    private static string _preflightSummary = "not run";
    private static int _preflightChecked, _preflightMissing;

    /// <summary>Edit mode, active scene Boot: arm the leave-in-play harness run (p6 contract).</summary>
    public static string Arm()
    {
        if (_armed) return "ALREADY ARMED label=" + RunLabel + " (this assembly armed the harness; not arming twice).";
        if (TryForwardToLiveRecorder("Arm", out var forwarded)) return forwarded;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: play mode is already active or starting.";
        var active = SceneManager.GetActiveScene();
        if (!active.IsValid() || !string.Equals(active.name, PlayTestHarness.BootSceneName, StringComparison.OrdinalIgnoreCase))
            return "REFUSED: active scene is '" + (active.IsValid() ? active.name : "<invalid>") + "', not Boot.";
        var armed = PlayTestHarness.Arm(RunLabel, 5, false, false, false, true);
        if (string.IsNullOrEmpty(armed) || !armed.StartsWith("QUEUED", StringComparison.Ordinal))
            return armed ?? "REFUSED: PlayTestHarness.Arm returned no status.";
        _armed = true;
        return armed + " label=" + RunLabel;
    }

    /// <summary>
    ///     Playing and joined: preflight every reflected member, take this probe's own subjects, then start
    ///     the scenario clock. A missing reflected member refuses the run and writes the error report.
    /// </summary>
    public static string Start()
    {
        if (TryForwardToLiveRecorder("Start", out var forwarded)) return forwarded;
        if (!Application.isPlaying) return "REFUSED: not in play mode.";
        var game = GameManager.Instance;
        if (game == null) return "REFUSED: no GameManager.";
        if (game.CurrentState != GameState.Playing) return "REFUSED: world not joined (GameState=" + game.CurrentState + ").";
        var units = UnitManager.Instance;
        if (units == null) return "REFUSED: no UnitManager.";
        _player = units.FindFirstUnitByRole(UnitRole.Player);
        if (_player == null) return "REFUSED: no player unit.";
        _input = UnityEngine.Object.FindFirstObjectByType<PlayerInputController>();
        if (_input == null) return "REFUSED: no PlayerInputController; auto-engage cannot be gated.";
        if (_recording) return "ALREADY RECORDING phase=" + _phase;

        // The Queue's before read: Start, before any subject exists (BeginSubjects is below).
        CaptureReadbackBaseline();

        var missing = Preflight();
        if (missing.Count > 0)
        {
            _preflightMissing = missing.Count;
            for (var i = 0; i < missing.Count; i++) Errors.Add("reflected member missing: " + missing[i]);
            Debug.LogError("[KoFlowProbe] preflight FAILED: " + string.Join(", ", missing));
            WriteReport(false);
            return "REFUSED: reflected member missing: " + string.Join(", ", missing);
        }

        BuildSubjectPool(units);
        _manager = CombatEncounterManager.Instance ?? UnityEngine.Object.FindFirstObjectByType<CombatEncounterManager>();
        if (_manager == null) return "REFUSED: no CombatEncounterManager.";

        BeginRecording();
        _root = new GameObject("~KoFlowProbe") { hideFlags = HideFlags.HideAndDontSave };
        BeginSubjects();
        Debug.Log("[KoFlowProbe] reflection preflight: " + _preflightSummary);
        return "STARTED player=" + _player.name + " worldPool=" + _pool.Count +
               " manager=true preflight=" + _preflightSummary + " subjects=\"" + _subjectsWhy + "\"";
    }

    /// <summary>Write ko-probe.json, restore statics, destroy everything this probe owns and stop the clock.</summary>
    public static string Collect()
    {
        // run_script's fresh assembly has empty statics. Forward to the assembly that is recording;
        // with no live recorder write NOTHING, so an empty report never overwrites ko-probe.json.
        if (!_recording && (_startedAt <= 0f || _stopped))
        {
            if (TryForwardToLiveRecorder("Collect", out var forwarded)) return forwarded;
            return "NO LIVE RECORDER: Collect wrote nothing (no recording in this or any loaded assembly).";
        }
        var had = _startedAt > 0f;
        Unsubscribe();
        _recording = false;
        RestoreOutbreak();
        // Build while the live subjects still exist; the readback placeholder is filled only after teardown.
        var report = BuildReport(had);
        // The Queue's after read: every subject is destroyed first, then the read, then the report file.
        DestroyOwned();
        CaptureReadbackEnd();
        var path = WriteReportText(report.Replace(ReadbackPlaceholder, ReadbackJson()));
        return "COLLECTED phase=" + _phase + " window=" + F(Window(Time.time)) + "s timedOut=" + Bool(_timedOut) +
               " koEnded=" + _knockoutEnded + " tied=" + _unitTied + " freed=" + _unitFreed +
               " death=" + _unitDeath + " zombieDamage=" + _zombieDamage + " gaps=" + Gaps.Count +
               " errors=" + Errors.Count + " wrote=" + (path ?? "<write failed>");
    }

    /// <summary>End the run and restore every static this probe changed (p6 Stop contract).</summary>
    public static string Stop()
    {
        if (!_recording && (_startedAt <= 0f || _stopped))
        {
            if (TryForwardToLiveRecorder("Stop", out var forwarded)) return forwarded;
            return "NO LIVE RECORDER: Stop did nothing (nothing to abort in this or any loaded assembly).";
        }
        Unsubscribe();
        _recording = false;
        _stopped = true;
        RestoreOutbreak();
        DestroyOwned();
        return PlayTestHarness.Abort();
    }

    /// <summary>
    ///     The one idempotent restore. Paths that call it: Collect, Stop, a Start that refuses after the
    ///     gate opened, TimeOut, and ExitingPlayMode. Safe repeatedly.
    /// </summary>
    private static void RestoreOutbreak()
    {
        RestoreAutoEngage();
        RestorePlayerAutoCombat();
        if (_playModeSubscribed)
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            _playModeSubscribed = false;
        }
        if (!_outbreakCaptured) return;
        OutbreakGate.OutbreakStartDay = _outbreakStartDay;
        _outbreakCaptured = false;
    }

    /// <summary>Capture the pre-run suppression value before this probe writes it.</summary>
    private static void CaptureAutoEngage()
    {
        if (_autoEngageCaptured || _input == null) return;
        var field = Require(_input, "_suppressAutoEngageUntilAt") as System.Reflection.FieldInfo;
        if (field == null || field.FieldType != typeof(float)) return;
        _autoEngageWas = (float)field.GetValue(_input);
        _autoEngageBefore = _autoEngageWas; // the value BEFORE this probe writes the field
        _autoEngageCaptured = true;
    }

    /// <summary>Hold the player's nearby-threat auto-engage shut for the whole run; re-asserted every tick.</summary>
    private static void SuppressAutoEngage()
    {
        if (_input == null) return;
        var field = Require(_input, "_suppressAutoEngageUntilAt") as System.Reflection.FieldInfo;
        if (field != null && field.FieldType == typeof(float))
            field.SetValue(_input, Time.time + MaxRunSeconds + 60f);
    }

    /// <summary>Every exit path: put the captured value back and count the restore.</summary>
    private static void RestoreAutoEngage()
    {
        if (!_autoEngageCaptured || _input == null) return;
        var field = Require(_input, "_suppressAutoEngageUntilAt") as System.Reflection.FieldInfo;
        if (field != null && field.FieldType == typeof(float))
        {
            field.SetValue(_input, _autoEngageWas);
            _autoEngageAfter = (float)field.GetValue(_input); // read back after the restore
            _autoEngageObserved = true;
            _autoEngageRestored = Mathf.Abs(_autoEngageAfter - _autoEngageBefore) < 0.0001f ? 1 : 0;
        }
        _autoEngageCaptured = false;
    }

    /// <summary>
    ///     Stop the player's own auto-combat. SquadAutoEngageBootstrap attaches it to the player too
    ///     (SquadAutoEngageBootstrap.cs:24-26,136), and its Engage calls UnitCombat.Attack
    ///     (SquadAutoEngage.cs:307), which reaches TryRequestDirectSwing for the player (UnitCombat.cs:154-168).
    ///     That is a player-owned hit on a subject and is invisible to PlayerInputController's field.
    /// </summary>
    private static void DisablePlayerAutoCombat()
    {
        if (_player == null || _playerAutoCombatOff) return;
        _playerAutoCombat.Clear();
        var brains = _player.GetComponents<SquadAutoEngage>();
        _playerAutoCombatFound = brains.Length;
        for (var i = 0; i < brains.Length; i++)
        {
            var brain = brains[i];
            if (brain == null) continue;
            var record = new AutoCombatRecord
            {
                Component = brain,
                Name = brain.GetType().Name,
                InstanceId = brain.GetInstanceID(),
                EnabledBefore = brain.enabled
            };
            _playerAutoCombat.Add(record);
            if (!brain.enabled) continue;
            brain.enabled = false;
            record.DisabledByProbe = true;
            _playerAutoCombatDisabled++;
        }
        _playerAutoCombatOff = true;
        _playerAutoCombatWasOff = true;
        _playerAutoCombatReadBackDone = false;
    }

    /// <summary>Every exit path: re-enable exactly the player auto-combat components this probe disabled.</summary>
    private static void RestorePlayerAutoCombat()
    {
        for (var i = 0; i < _playerAutoCombat.Count; i++)
        {
            var record = _playerAutoCombat[i];
            if (record.DisabledByProbe && record.Component != null) record.Component.enabled = true;
        }
        _playerAutoCombatOff = false;
    }

    /// <summary>
    ///     Restore first, then read the LIVE component. A destroyed component (Unity null) reads "destroyed";
    ///     a read with no player left reads "missing" - neither is ever reported as restored.
    /// </summary>
    private static void EnsurePlayerAutoCombatReadBack()
    {
        if (_playerAutoCombatWasOff || _playerAutoCombatOff) RestorePlayerAutoCombat();
        _playerAutoCombatReadbacks.Clear();
        for (var i = 0; i < _playerAutoCombat.Count; i++)
        {
            var record = _playerAutoCombat[i];
            var read = new AutoCombatReadback
            {
                Component = record.Name,
                InstanceId = record.InstanceId,
                EnabledBefore = Bool(record.EnabledBefore),
                DisabledByProbe = record.DisabledByProbe
            };
            if (record.Component == null)
            {
                read.EnabledAfter = "destroyed";
                read.State = "destroyed";
            }
            else if (_player == null)
            {
                read.EnabledAfter = "missing";
                read.State = "missing";
            }
            else
            {
                var after = record.Component.enabled;
                read.EnabledAfter = Bool(after);
                read.State = after == record.EnabledBefore ? "restored" : "mismatch";
            }
            _playerAutoCombatReadbacks.Add(read);
        }
        _playerAutoCombatReadBackDone = true;
    }

    private static int AutoCombatCount(string state)
    {
        var count = 0;
        for (var i = 0; i < _playerAutoCombatReadbacks.Count; i++)
            if (_playerAutoCombatReadbacks[i].State == state) count++;
        return count;
    }

    /// <summary>The safety gate: every found component read back equal to its before value.</summary>
    private static bool PlayerAutoCombatGatePassed()
    {
        if (!_playerAutoCombatReadBackDone || _playerAutoCombatFound <= 0) return false;
        if (_playerAutoCombatReadbacks.Count != _playerAutoCombatFound) return false;
        for (var i = 0; i < _playerAutoCombatReadbacks.Count; i++)
            if (_playerAutoCombatReadbacks[i].State != "restored") return false;
        return true;
    }

    /// <summary>Opens the outbreak gate exactly the way the p6 probe did, capturing the old start day.</summary>
    private static void EnableOutbreak()
    {
        if (!_outbreakCaptured)
        {
            _outbreakStartDay = OutbreakGate.OutbreakStartDay;
            _outbreakCaptured = true;
        }
        if (!_playModeSubscribed)
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            _playModeSubscribed = true;
        }
        OutbreakGate.OutbreakStartDay = 1;
        var clock = DayNightController.Instance;
        if (clock != null && clock.DayNumber < 2) clock.SetDayNumber(2);
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode) return;
        RestoreOutbreak();
        Unsubscribe();
        _recording = false;
        DestroyOwned();
    }

    /// <summary>Every probe-owned object, on every exit path. Each release is idempotent.</summary>
    private static void DestroyOwned()
    {
        ReleaseZombies();
        ReleasePanel();
        ReleasePose();
        ReleaseSubjects();
        // Synchronous for the probe's own root so Collect's ~ root count is read AFTER teardown, not at
        // end of frame. Only probe-owned objects are destroyed here.
        if (_root != null) { UnityEngine.Object.DestroyImmediate(_root); _root = null; }
    }

    private static void BeginRecording()
    {
        Gaps.Clear();
        Errors.Clear();
        Events.Clear();
        _knockoutEnded = _unitFreed = _unitTied = _unitDeath = _zombieDamage = _exceptions = _heals = 0;
        _stopped = false;
        _armed = false;
        _startedAt = Time.time;
        _next = _startedAt + 1f;
        _phase = "select";
        CaptureAutoEngage();
        SuppressAutoEngage();
        DisablePlayerAutoCombat();
        Subscribe();
        _recording = true;
    }

    private static void Subscribe()
    {
        if (!_ticking) { EditorApplication.update += Tick; _ticking = true; }
        Application.logMessageReceived += OnLog;
        var bus = CoreEventBus.Instance;
        if (bus == null) { Gaps.Add("CoreEventBus missing: no KnockoutEnded/UnitTied/UnitFreed/UnitDeathEvent"); return; }
        bus.Subscribe<KnockoutEnded>(OnKnockoutEnded);
        bus.Subscribe<UnitTied>(OnUnitTied);
        bus.Subscribe<UnitFreed>(OnUnitFreed);
        bus.Subscribe<UnitDeathEvent>(OnDeath);
        bus.Subscribe<UnitDamagedEvent>(OnSubjectDamaged);
        bus.Subscribe<CombatTickResolvedEvent>(OnResolved);
        _subscribed = true;
        if (!_playModeSubscribed)
        {
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            _playModeSubscribed = true;
        }
    }

    private static void Unsubscribe()
    {
        if (_ticking) { EditorApplication.update -= Tick; _ticking = false; }
        Application.logMessageReceived -= OnLog;
        if (!_subscribed) return;
        var bus = CoreEventBus.Instance;
        if (bus != null)
        {
            bus.Unsubscribe<KnockoutEnded>(OnKnockoutEnded);
            bus.Unsubscribe<UnitTied>(OnUnitTied);
            bus.Unsubscribe<UnitFreed>(OnUnitFreed);
            bus.Unsubscribe<UnitDeathEvent>(OnDeath);
            bus.Unsubscribe<UnitDamagedEvent>(OnSubjectDamaged);
            bus.Unsubscribe<CombatTickResolvedEvent>(OnResolved);
        }
        _subscribed = false;
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        NoteLootLog(condition, type);
        if (type != LogType.Exception && type != LogType.Error) return;
        // The exception's MESSAGE never names the type; its STACK TRACE does. Read both, or a
        // NullReferenceException thrown inside Zombera.Combat counts as exceptions=0 with errors=[].
        var text = condition + "\n" + stackTrace;
        if (text.IndexOf("KoFlow", StringComparison.OrdinalIgnoreCase) < 0 &&
            text.IndexOf("KoBody", StringComparison.OrdinalIgnoreCase) < 0 &&
            text.IndexOf("Zombera.Combat", StringComparison.OrdinalIgnoreCase) < 0) return;
        _exceptions++;
        if (Events.Count < 24) Events.Add("exception: " + condition);
        Errors.Add("exception: " + condition + (string.IsNullOrEmpty(stackTrace) ? "" : " | " + FirstFrame(stackTrace)));
    }

    private static string FirstFrame(string stackTrace)
    {
        var at = stackTrace.IndexOf(" at ", StringComparison.Ordinal);
        if (at < 0) return stackTrace.Length > 160 ? stackTrace.Substring(0, 160) : stackTrace;
        var end = stackTrace.IndexOf('\n', at);
        var line = end < 0 ? stackTrace.Substring(at) : stackTrace.Substring(at, end - at);
        return line.Length > 200 ? line.Substring(0, 200) : line.Trim();
    }

    private static void Tick()
    {
        if (!_recording) return;
        if (Time.time - _startedAt >= MaxRunSeconds) { TimeOut(); return; }
        SuppressAutoEngage();
        DisablePlayerAutoCombat();
        EndPlayerAndSubjectEncounters();
        KeepSubjectsAlive();
        KeepPlayerAlive();
        try
        {
            RunScenario(Time.time);
        }
        catch (Exception e)
        {
            FailRunningScenario(e);
        }
    }

    /// <summary>
    ///     A fault raised inside a phase is attributed to THAT phase and ends the run with the report
    ///     written. It is not swallowed: the message is counted, and lands in both errors and gaps, so
    ///     "the scenario did not run" can never again be an empty gap list.
    /// </summary>
    private static void FailRunningScenario(Exception e)
    {
        _exceptions++;
        var message = "scenario '" + _phase + "': " + e.GetType().Name + ": " + e.Message;
        Errors.Add(message);
        Gaps.Add(message + " — the run stopped in this phase; later scenarios did not run");
        if (Events.Count < 24) Events.Add("exception in " + _phase + ": " + e.GetType().Name);
        Collect();
        Stop();
    }

    /// <summary>Test-only: restores the live player below 35%; never revives. Counted, never hides a death.</summary>
    private static void KeepPlayerAlive()
    {
        if (_player == null || _player.Health == null) return;
        var fraction = Mathf.Clamp01(_player.Health.CurrentHealth / Mathf.Max(1f, _player.Health.MaxHealth));
        _minHealth = Mathf.Min(_minHealth, fraction);
        if (_player.Health.IsDead || fraction >= 0.35f) return;
        _player.Health.ResetHealthToMax();
        _heals++;
    }

    private static void TimeOut()
    {
        _timedOut = true;
        Gaps.Add("timedOut: scenario sequence did not finish inside MaxRunSeconds=" + F(MaxRunSeconds));
        Collect();
        Stop();
    }

    /// <summary>Ordered pool of world-spawned humans; the probe keeps its own subject per scenario.</summary>
    private static void BuildSubjectPool(UnitManager units)
    {
        _pool.Clear();
        var all = units.GetAllActiveUnits();
        for (var i = 0; i < all.Count; i++)
        {
            var unit = all[i];
            if (unit == null || !unit.IsAlive || unit == _player) continue;
            if (unit.GetComponent<ZombieController>() != null) continue;
            if (_pool.Contains(unit)) continue;
            _pool.Add(unit);
        }
        _pool.Sort((a, b) => SubjectRank(a.Role).CompareTo(SubjectRank(b.Role)));
    }

    private static int SubjectRank(UnitRole role)
    {
        switch (role)
        {
            case UnitRole.Survivor: return 0;
            case UnitRole.SquadMember: return 1;
            case UnitRole.Player: return 2;
            default: return 3;
        }
    }

    private static Unit TakeSubject()
    {
        while (_pool.Count > 0)
        {
            var unit = _pool[0];
            _pool.RemoveAt(0);
            if (unit != null && unit.IsAlive) { _watched.Add(unit); return unit; }
        }
        return null;
    }

    private static string NameOf(Unit unit) => unit != null ? unit.name : "<none>";
    private static string Bool(bool value) => value ? "true" : "false";
    private static string F(float value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static string Escape(string value) => (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static float Window(float now) => _startedAt > 0f && now >= _startedAt ? now - _startedAt : 0f;

    /// <summary>
    ///     run_script compiles a fresh assembly per call, so a later Collect/Stop/Start sees empty statics.
    ///     Forward to the loaded KoFlowProbe type that owns the armed/recording run (p6 contract); a
    ///     finished run is not a forwarding target.
    /// </summary>
    private static bool TryForwardToLiveRecorder(string method, out string result)
    {
        result = null;
        const System.Reflection.BindingFlags statics =
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        Type live = null;
        var liveAt = float.MinValue;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("KoFlowProbe", false);
            if (type == null || type == typeof(KoFlowProbe)) continue;
            var recording = type.GetField("_recording", statics);
            var started = type.GetField("_startedAt", statics);
            var stopped = type.GetField("_stopped", statics);
            var armedField = type.GetField("_armed", statics);
            var isRecording = recording != null && (bool)recording.GetValue(null);
            var startedAt = started != null ? (float)started.GetValue(null) : 0f;
            var isStopped = stopped != null && (bool)stopped.GetValue(null);
            var isArmed = armedField != null && (bool)armedField.GetValue(null);
            var candidate = isRecording || (startedAt > 0f && !isStopped) || isArmed;
            if (!candidate || startedAt <= liveAt) continue;
            live = type;
            liveAt = startedAt;
        }
        if (live == null) return false;
        var call = live.GetMethod(method, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
        if (call == null)
        {
            result = "FORWARD FAILED: live recorder has no public static " + method + "()";
            return true;
        }
        result = "FORWARDED to " + live.Assembly.GetName().Name + ": " + call.Invoke(null, null);
        return true;
    }
}
#endif
