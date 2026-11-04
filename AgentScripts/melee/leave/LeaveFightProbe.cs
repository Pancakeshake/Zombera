#if UNITY_EDITOR
// LeaveFightProbe.cs - P8 in-play probe for bug 9: a real zombie opens a fight on the player at ~1 m, then
// the probe issues the click's leave and samples the real input -> SquadManager/NavMeshAgent -> Animator
// order for 2.5 s. One entry per run_script call: Arm (edit mode, Boot) | Start (playing, joined) |
// Collect (writes leave-probe.json) | Stop (harness abort).
//
// Safety rules copied unchanged from artifacts/melee/p6/MeleeBlockProbe*.cs and p7/KoFlowProbe*.cs:
// never touch save/delete APIs, never save a scene, never call SaveAssets; the player is kept alive by the
// p6 method and every heal is counted; every probe-owned spawn and the ~LeaveFightProbe root is destroyed
// on EVERY exit path (Collect, Stop, a refusing Start, the MaxRunSeconds timeout, ExitingPlayMode); every
// changed static is restored on the same paths; the reflected preflight fails loudly. The report carries
// no pass boolean: artifacts/melee/p8/limits.md is the rule, and notExercised/inconclusive never pass.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEditor;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Environment;
using Zombera.Systems;

public static partial class LeaveFightProbe
{
    private const string RunLabel = "leave-fight-p8";
    private const string Worktree = "A:\\Zombera\\.claude\\worktrees\\melee-weapons-da2553";
    private const string ReportPath = Worktree + "\\artifacts\\melee\\p8\\leave-probe.json";
    private const float MaxRunSeconds = 210f; // hard cap; the 270 s play-run limit keeps a 60 s margin
    private const string BootSceneName = "Boot"; // same value as PlayTestHarness.BootSceneName
    private const float SuppressSeconds = 30f; // keeps the player's own auto-engage out of the setup

    private static Unit _player, _zombie, _member;
    private static ZombieController _zombieController;
    private static CombatEncounterManager _manager;
    private static SquadManager _squad;
    private static PlayerInputController _input;
    private static ZombieManager _zombies;
    private static GameObject _root;
    private static bool _recording, _ticking, _timedOut, _playModeSubscribed, _outbreakCaptured;
    private static bool _dayCaptured, _suppressCaptured, _selectionCaptured, _finished;
    // run_script compiles a FRESH assembly per call, so this assembly's statics are empty on the
    // Collect/Stop call. _armed marks the Arm call, _stopped marks a finished Stop; a fresh
    // assembly forwards to the one that is actually recording instead of writing an empty report.
    private static bool _armed, _stopped;
    private static int _outbreakStartDay, _outbreakStartAfter, _outbreakRestored, _dayNumber, _heals, _exceptions, _realClicks, _clickAttempts, _subjectReplacements;
    private static float _startedAt, _minHealth = 1f, _suppressWas;
    private static string _spawnApi = "(none)", _spawnFault, _squadGap;
    private static GameObject _ownedSquad;
    private static bool _squadCreated;
    private static readonly List<DeathRecord> Deaths = new List<DeathRecord>(4);
    private static readonly List<string> Gaps = new List<string>(24);
    private static readonly List<string> Errors = new List<string>(8);
    private static readonly List<string> Events = new List<string>(24);
    private static readonly List<SquadMember> SelectionBefore = new List<SquadMember>(8);
    private static readonly List<ZombieController> OwnedZombies = new List<ZombieController>(8);

    // The Queue's SquadAutoEngage reading. p8 NEVER writes `enabled`; it reads every component at Start
    // and again when the report is written, so "left on" is a reading and not a claim.
    private sealed class AutoCombatRecord
    {
        public SquadAutoEngage Component;
        public string Name = "";
        public int InstanceId;
        public bool EnabledBefore;
    }

    private sealed class AutoCombatReadback
    {
        public string Component = "", EnabledAtStart = "missing", EnabledAtEnd = "missing", State = "missing";
        public int InstanceId;
    }

    private static readonly List<AutoCombatRecord> _playerAutoCombat = new List<AutoCombatRecord>(2);
    private static readonly List<AutoCombatReadback> _playerAutoCombatReadbacks = new List<AutoCombatReadback>(2);
    private static bool _playerAutoCombatReadBackDone;

    /// <summary>Start: read every SquadAutoEngage on the player. No write here or anywhere in p8.</summary>
    private static void CapturePlayerAutoCombatStart()
    {
        _playerAutoCombat.Clear();
        if (_player == null) return;
        var brains = _player.GetComponents<SquadAutoEngage>();
        for (var i = 0; i < brains.Length; i++)
        {
            var brain = brains[i];
            if (brain == null) continue;
            _playerAutoCombat.Add(new AutoCombatRecord
            {
                Component = brain,
                Name = brain.GetType().Name,
                InstanceId = brain.GetInstanceID(),
                EnabledBefore = brain.enabled
            });
        }
        _playerAutoCombatReadBackDone = false;
    }

    /// <summary>End: read the LIVE component. A destroyed/missing component reads as that, never unchanged.</summary>
    private static void EnsurePlayerAutoCombatReadBack()
    {
        _playerAutoCombatReadbacks.Clear();
        for (var i = 0; i < _playerAutoCombat.Count; i++)
        {
            var record = _playerAutoCombat[i];
            var read = new AutoCombatReadback
            {
                Component = record.Name,
                InstanceId = record.InstanceId,
                EnabledAtStart = Bool(record.EnabledBefore)
            };
            if (record.Component == null)
            {
                read.EnabledAtEnd = "destroyed";
                read.State = "destroyed";
            }
            else if (_player == null)
            {
                read.EnabledAtEnd = "missing";
                read.State = "missing";
            }
            else
            {
                var after = record.Component.enabled;
                read.EnabledAtEnd = Bool(after);
                read.State = after == record.EnabledBefore ? "unchanged" : "changed";
            }
            _playerAutoCombatReadbacks.Add(read);
        }
        _playerAutoCombatReadBackDone = true;
    }

    /// <summary>Edit mode, active scene Boot: arm the leave-in-play harness run (p6 contract).</summary>
    public static string Arm()
    {
        if (_armed) return "ALREADY ARMED label=" + RunLabel + " (this assembly armed the harness; not arming twice).";
        if (TryForwardToLiveRecorder("Arm", out var forwarded)) return forwarded;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: play mode is already active or starting.";
        var active = SceneManager.GetActiveScene();
        if (!active.IsValid() || !string.Equals(active.name, BootSceneName, StringComparison.OrdinalIgnoreCase))
            return "REFUSED: active scene is '" + (active.IsValid() ? active.name : "<invalid>") + "', not Boot.";
        var armed = ArmHarness();
        if (string.IsNullOrEmpty(armed) || !armed.StartsWith("QUEUED", StringComparison.Ordinal))
            return armed ?? "REFUSED: PlayTestHarness.Arm returned no status.";
        _armed = true;
        return armed + " label=" + RunLabel;
    }

    /// <summary>
    ///     Playing and joined: preflight every reflected member (a missing one refuses and writes the error
    ///     report), capture every static/field this probe will change, then start the three subjects.
    /// </summary>
    public static string Start()
    {
        // A second Start in a fresh assembly must not begin a second run: forward to the live one.
        if (TryForwardToLiveRecorder("Start", out var forwarded)) return forwarded;
        if (!Application.isPlaying) return "REFUSED: not in play mode.";
        var game = GameManager.Instance;
        if (game == null) return "REFUSED: no GameManager.";
        if (game.CurrentState != GameState.Playing) return "REFUSED: world not joined (GameState=" + game.CurrentState + ").";
        var units = UnitManager.Instance;
        if (units == null) return "REFUSED: no UnitManager.";
        _player = units.FindFirstUnitByRole(UnitRole.Player);
        if (_player == null) return "REFUSED: no player unit.";
        if (_recording) return "ALREADY RECORDING phase=" + _phase;

        var missing = Preflight();
        if (missing.Count > 0)
        {
            for (var i = 0; i < missing.Count; i++) Errors.Add("reflected member missing: " + missing[i]);
            Debug.LogError("[LeaveFightProbe] preflight FAILED: " + string.Join(", ", missing));
            WriteReport(false);
            return "REFUSED: reflected member missing: " + string.Join(", ", missing);
        }

        _manager = CombatEncounterManager.Instance != null
            ? CombatEncounterManager.Instance
            : UnityEngine.Object.FindFirstObjectByType<CombatEncounterManager>();
        if (_manager == null) return "REFUSED: no CombatEncounterManager.";
        _squad = UnityEngine.Object.FindFirstObjectByType<SquadManager>();
        _input = UnityEngine.Object.FindFirstObjectByType<PlayerInputController>();
        if (_squad == null) return "REFUSED: no SquadManager.";
        if (_input == null) return "REFUSED: no PlayerInputController.";
        _zombies = UnityEngine.Object.FindFirstObjectByType<ZombieManager>();
        if (_zombies == null) return "REFUSED: no ZombieManager in the loaded scene.";
        if (!_zombies.IsInitialized) _zombies.Initialize();

        // The Queue's before read: Start, before FindSquadMember/CreateProbeSquadMember can spawn or clone.
        CaptureReadbackBaseline();
        _member = FindSquadMember(units);
        if (_member == null) _member = CreateProbeSquadMember(out _squadGap);
        CaptureState();
        BeginRecording();
        _root = new GameObject("~LeaveFightProbe") { hideFlags = HideFlags.HideAndDontSave };
        Debug.Log("[LeaveFightProbe] reflection preflight: " + _preflightSummary);
        _stage = "player";
        BeginPlayerRepetition();
        return "STARTED player=" + _player.name + " member=" + NameOf(_member) + " preflight=" + _preflightSummary +
               " subjectPool=" + (_member != null ? "player+squad" : "player only");
    }

    /// <summary>Write leave-probe.json, restore every changed static/field, destroy everything this probe owns.</summary>
    public static string Collect()
    {
        // No recorder in THIS assembly: forward to the assembly that owns the run. With no live
        // recorder, return a status string and write NOTHING - an empty report must never overwrite
        // the real leave-probe.json (run_script compiles a fresh assembly per call).
        if (!LeaveFightProbeGuard.ShouldCollect(_recording, _startedAt, _stopped))
        {
            if (TryForwardToLiveRecorder("Collect", out var forwarded)) return forwarded;
            return "NO LIVE RECORDER: Collect wrote nothing (no recording in this or any loaded assembly).";
        }
        var had = _startedAt > 0f;
        Unsubscribe();
        _recording = false;
        if (_current != null && string.Equals(_current.Status, "recording", StringComparison.Ordinal))
        {
            _current.Status = "inconclusive";
            _current.Why = "collected before the 2.5 s window finished";
        }
        RestoreProbe();
        // Build while the live subjects still exist; the readback placeholder is filled only after
        // DestroyOwned (p7 KoFlowProbe.Collect ordering).
        var report = BuildReport(had);
        DestroyOwned();
        CaptureReadbackEnd();
        var path = WriteReportText(report.Replace(ReadbackPlaceholder, ReadbackJson()));
        return "COLLECTED phase=" + _phase + " window=" + F(Window(Time.time)) + "s reps=" + _reps.Count +
               " recorded=" + CountStatus("recorded") + " notExercised=" + CountStatus("notExercised") +
               " inconclusive=" + CountStatus("inconclusive") + " realClicks=" + _realClicks +
               " heals=" + _heals + " gaps=" + Gaps.Count + " errors=" + Errors.Count +
               " wrote=" + (path ?? "<write failed>");
    }

    /// <summary>End the run and restore every gate this probe touched (p6 Stop contract).</summary>
    public static string Stop()
    {
        if (!LeaveFightProbeGuard.ShouldCollect(_recording, _startedAt, _stopped))
        {
            if (TryForwardToLiveRecorder("Stop", out var forwarded)) return forwarded;
            return "NO LIVE RECORDER: Stop did nothing (nothing to abort in this or any loaded assembly).";
        }
        Unsubscribe();
        _recording = false;
        _stopped = true;
        RestoreProbe();
        DestroyOwned();
        return AbortHarness();
    }

    /// <summary>
    ///     The single idempotent restore for every static/field this probe changes. Called from Collect,
    ///     Stop, a refusing Start after capture, TimeOut, FinishRun and ExitingPlayMode. Safe repeatedly.
    /// </summary>
    private static void RestoreProbe()
    {
        if (_playModeSubscribed)
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            _playModeSubscribed = false;
        }
        if (_outbreakCaptured)
        {
            OutbreakGate.OutbreakStartDay = _outbreakStartDay;
            _outbreakRestored = OutbreakGate.OutbreakStartDay;
            _outbreakCaptured = false;
        }
        if (_dayCaptured)
        {
            var clock = DayNightController.Instance;
            if (clock != null) clock.SetDayNumber(_dayNumber);
            _dayCaptured = false;
        }
        if (_suppressCaptured)
        {
            SetAutoEngageSuppress(_suppressWas);
            _suppressCaptured = false;
        }
        if (_selectionCaptured && _squad != null) _squad.SetSelectedMembers(SelectionBefore);
        _selectionCaptured = false;
    }

    /// <summary>Leaving play by any route other than our own Stop still restores and unsubscribes.</summary>
    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode) return;
        RestoreProbe();
        Unsubscribe();
        _recording = false;
        DestroyOwned();
    }

    private static void CaptureState()
    {
        _outbreakStartDay = OutbreakGate.OutbreakStartDay;
        _outbreakCaptured = true;
        // p6 EnableOutbreak (MeleeBlockProbe.cs:287-297): opening the start day is what lets
        // SpawnZombieWave/SpawnZombie produce a controller at all. The live world read 8 after load;
        // the day number alone never opens the gate. Captured above, set to 1, restored in RestoreProbe.
        OutbreakGate.OutbreakStartDay = 1;
        _outbreakStartAfter = OutbreakGate.OutbreakStartDay;
        var clock = DayNightController.Instance;
        if (clock != null)
        {
            _dayNumber = clock.DayNumber;
            _dayCaptured = true;
            if (clock.DayNumber < 2) clock.SetDayNumber(2); // p6 EnableOutbreak: the day the ambush gate opens
        }
        SelectionBefore.Clear();
        for (var i = 0; i < _squad.SelectedMembers.Count; i++) SelectionBefore.Add(_squad.SelectedMembers[i]);
        _selectionCaptured = true;
        _suppressWas = GetAutoEngageSuppress();
        _suppressCaptured = true;
    }

    private static void BeginRecording()
    {
        Gaps.Clear();
        Errors.Clear();
        Events.Clear();
        _reps.Clear();
        _finished = false;
        _stopped = false;
        _armed = false;
        _heals = _exceptions = _realClicks = _clickAttempts = _subjectReplacements = 0;
        _spawnFault = null;
        Deaths.Clear();
        _playerRep = _controlRep = _squadRep = 0;
        _stage = "player";
        _current = null;
        _minHealth = 1f;
        Routes.Clear();
        _routeEvents = _encounterRouteEvents = _directRouteEvents = 0;
        _startedAt = Time.time;
        Subscribe();
        _recording = true;
    }

    private static void Subscribe()
    {
        if (!_ticking) { EditorApplication.update += Tick; _ticking = true; }
        Application.logMessageReceived += OnLog;
        if (CoreEventBus.Instance != null)
        {
            CoreEventBus.Instance.Subscribe<UnitDeathEvent>(OnUnitDeath);
            // P8f: passive route evidence only. The measured fight stays live (no disengage/disable here).
            CoreEventBus.Instance.Subscribe<CombatAttackWindupEvent>(OnRouteWindup);
            CoreEventBus.Instance.Subscribe<CombatTickResolvedEvent>(OnRouteTick);
        }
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
        if (CoreEventBus.Instance != null)
        {
            CoreEventBus.Instance.Unsubscribe<UnitDeathEvent>(OnUnitDeath);
            CoreEventBus.Instance.Unsubscribe<CombatAttackWindupEvent>(OnRouteWindup);
            CoreEventBus.Instance.Unsubscribe<CombatTickResolvedEvent>(OnRouteTick);
        }
    }

    /// <summary>Records who died and the event's DamageSource, so a stray death is never a silent change.</summary>
    private static void OnUnitDeath(UnitDeathEvent death)
    {
        if (_subject != null && death.UnitObject == _subject.gameObject)
            Deaths.Add(new DeathRecord { Unit = "subject:" + _subject.name, Source = SourceName(death.DamageSource), At = Time.time });
        if (_zombie != null && death.UnitObject == _zombie.gameObject)
            Deaths.Add(new DeathRecord { Unit = "attacker:" + _zombie.name, Source = SourceName(death.DamageSource), At = Time.time });
    }

    private static string SourceName(GameObject source) => source != null ? source.name : "(none)";

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error) return;
        if (condition.IndexOf("LeaveFight", StringComparison.OrdinalIgnoreCase) < 0 &&
            condition.IndexOf("CombatEncounterManager", StringComparison.OrdinalIgnoreCase) < 0 &&
            condition.IndexOf("Zombera.Combat", StringComparison.OrdinalIgnoreCase) < 0) return;
        _exceptions++;
        if (Events.Count < 24) Events.Add("exception: " + condition);
    }

    private static void Tick()
    {
        if (!_recording) return;
        var now = Time.time;
        if (now - _startedAt >= MaxRunSeconds) { TimeOut(); return; }
        KeepPlayerAlive();
        KeepSubjectAlive();
        SetAutoEngageSuppress(now + SuppressSeconds); // keep the player's own auto-start out of the run
        TickScenario(now);
        KeepPlayerAlive();
    }

    /// <summary>P6 method: test-only heal of the live player below 35 %; never revives; counted.</summary>
    private static void KeepPlayerAlive()
    {
        if (!_recording || _player == null || _player.Health == null) return;
        var fraction = Mathf.Clamp01(_player.Health.CurrentHealth / Mathf.Max(1f, _player.Health.MaxHealth));
        _minHealth = Mathf.Min(_minHealth, fraction);
        if (_player.Health.IsDead || fraction >= 0.35f) return;
        _player.Health.ResetHealthToMax();
        _heals++;
    }

    /// <summary>The squad subject is kept alive by the same p6 method; counted separately in the json.</summary>
    private static void KeepSubjectAlive()
    {
        if (!_recording || _subject == null || _subject == _player || _subject.Health == null) return;
        var fraction = Mathf.Clamp01(_subject.Health.CurrentHealth / Mathf.Max(1f, _subject.Health.MaxHealth));
        if (_subject.Health.IsDead || fraction >= 0.35f) return;
        _subject.Health.ResetHealthToMax();
        _subjectHeals++;
    }

    private static void TimeOut()
    {
        _timedOut = true;
        Gaps.Add("timedOut: the scenario sequence did not finish inside MaxRunSeconds=" + F(MaxRunSeconds));
        if (_current != null && string.Equals(_current.Status, "recording", StringComparison.Ordinal))
        {
            _current.Status = "inconclusive";
            _current.Why = "timedOut";
        }
        Collect();
        Stop();
    }

    /// <summary>Every probe-owned object, on every exit path. Each release is idempotent.</summary>
    private static void DestroyOwned()
    {
        for (var i = 0; i < OwnedZombies.Count; i++) DestroyZombie(OwnedZombies[i]);
        OwnedZombies.Clear();
        _zombieController = null;
        _zombie = null;
        if (_ownedSquad != null)
        {
            var member = _ownedSquad.GetComponent<SquadMember>();
            if (member != null && _squad != null) _squad.UnregisterMember(member);
            // Synchronous so Collect's ~ root count is read after teardown, not at end of frame.
            UnityEngine.Object.DestroyImmediate(_ownedSquad);
            _ownedSquad = null;
        }
        if (_root != null) { UnityEngine.Object.DestroyImmediate(_root); _root = null; }
    }

    private static void DestroyZombie(ZombieController zombie)
    {
        if (zombie == null) return;
        if (zombie.Unit != null) UnityEngine.Object.Destroy(zombie.Unit.gameObject);
        else UnityEngine.Object.Destroy(zombie.gameObject);
    }

    private static Unit FindSquadMember(UnitManager units)
    {
        var all = units.GetAllActiveUnits();
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < all.Count; i++)
            {
                var unit = all[i];
                if (unit == null || !unit.IsAlive || unit == _player) continue;
                if (unit.GetComponent<ZombieController>() != null) continue;
                if (pass == 0 && unit.Role != UnitRole.SquadMember) continue;
                if (pass == 1 && unit.Role != UnitRole.Survivor) continue;
                if (unit.GetComponent<SquadMember>() == null) continue;
                return unit;
            }
        }
        return null;
    }

    private static string NameOf(Unit unit) => unit != null ? unit.name : "<none>";
    private static string Bool(bool value) => value ? "true" : "false";
    private static string F(float value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static string Escape(string value) => (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
    private static float Window(float now) => _startedAt > 0f && now >= _startedAt ? now - _startedAt : 0f;

    /// <summary>
    ///     run_script compiles a fresh assembly per call, so a Collect/Stop/Start in a later call sees
    ///     empty statics. Forward to the loaded LeaveFightProbe type that is actually armed/recording
    ///     (p6 MeleeBlockProbe.TryForwardToLiveRecorder). A finished run is not a forwarding target.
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
            var type = assembly.GetType("LeaveFightProbe", false);
            if (type == null || type == typeof(LeaveFightProbe)) continue;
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
