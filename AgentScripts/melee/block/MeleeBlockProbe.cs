#if UNITY_EDITOR
// MeleeBlockProbe.cs - P6 in-play probe for the one melee path never verified live: a swing that lands
// on a HELD block (BLOCKED / PARRIED / BREAK) plus a no-block control. One entry per run_script call:
// Arm (edit mode, Boot) | Start (playing, joined) | Collect (writes p6-probe.json) | Stop (harness abort).
// No Unity run is performed by this task; this is the compiled deliverable. Never saves a scene, never
// touches the save list, never calls SaveAssets. Spawned zombies are probe-owned and destroyed in Stop.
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
using Zombera.Characters.DirectControl;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Data;
using Zombera.Environment;
using Zombera.Editor.PlayTest;
using Zombera.Systems;

public static partial class MeleeBlockProbe
{
    private const string RunLabel = "melee-block-p6";
    private const string Worktree = "A:\\Zombera\\.claude\\worktrees\\melee-weapons-da2553";
    private const string ReportPath = Worktree + "\\artifacts\\melee\\p6\\p6-probe.json";
    private const float ArenaMargin = 3f, SquadMoveRadius = 25f;
    private const float MaxRunSeconds = 200f; // hard cap; the 270 s play-run limit keeps a 70 s margin
    private const float ZombieDistance = 1.0f; // < CombatSwingAnimator.DefaultWindupDistance (1.6 m)
    private const int AnchorBearings = 12, SpawnOffsets = 8;
    private static readonly float[] AnchorRings = { 8f, 12f, 16f, 24f, 32f };

    private static Unit _anchor, _zombie;
    private static ZombieController _zombieController;
    private static UnitDirectDefense _defense;
    private static CombatEncounterManager _manager;
    private static PlayerInputController _input;
    private static GameObject _root;
    private static Vector3 _arena;
    private static bool _recording, _subscribed, _ticking, _outbreakCaptured, _playModeSubscribed, _timedOut;
    private static int _outbreakStartDay, _outbreakStartDayAfter;
    private static float _startedAt, _minStamina, _minHealthFraction = 1f, _nextRoundAt;
    private static int _heals, _exceptionCount, _requestFailures, _foreignTicks, _roundTimeouts;
    private static string _spawnApi = "(none)";

    // The one reflected member this fix adds: the same auto-engage suppression field LeaveFightProbe uses.
    // Resolved once at Start; a rename refuses the run instead of silently starting a second, foreign swing.
    private static System.Reflection.FieldInfo _autoEngageField;
    private static bool _autoEngageCaptured, _autoEngageObserved;
    private static float _autoEngageSaved, _autoEngageBefore = float.NaN, _autoEngageAfter = float.NaN;
    private static int _reflectionChecked, _reflectionMissing;
    private static string _reflectionSummary = "not run";
    private static readonly List<string> ExceptionSamples = new List<string>(5);

    // P6f (p9 model): PlayerInputController._suppressAutoEngageUntilAt does not stop the player's own
    // SquadAutoEngage, which SquadAutoEngageBootstrap attaches to the player too. That brain calls
    // UnitCombat.Attack and can swing the player at the probe's zombie outside the probe's request. These
    // components are disabled for the run and re-enabled on every exit path. The report carries the value
    // read back from the LIVE component, never a count of writes.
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
    private static readonly List<AutoCombatRecord> _playerAutoCombat = new List<AutoCombatRecord>(2);
    private static readonly List<AutoCombatReadback> _playerAutoCombatReadbacks = new List<AutoCombatReadback>(2);
    private static bool _playerAutoCombatOff, _playerAutoCombatWasOff, _playerAutoCombatReadBackDone;
    private static int _playerAutoCombatFound, _playerAutoCombatDisabled;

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

    /// <summary>Playing and world joined: move the squad outdoors, spawn ONE zombie, then run the rounds.</summary>
    public static string Start()
    {
        // A second Start in a fresh run_script assembly must not begin a second run: forward to the live one.
        if (TryForwardToLiveRecorder("Start", out var forwarded)) return forwarded;
        if (!Application.isPlaying) return "REFUSED: not in play mode.";
        var manager = GameManager.Instance;
        if (manager == null) return "REFUSED: no GameManager in the loaded scene.";
        if (manager.CurrentState != GameState.Playing)
            return "REFUSED: world not joined yet (GameState=" + manager.CurrentState + ").";
        var units = UnitManager.Instance;
        if (units == null) return "REFUSED: no UnitManager; the session has not joined.";
        var anchor = units.FindFirstUnitByRole(UnitRole.Player);
        if (anchor == null) return "REFUSED: no player unit to test against.";
        var zombies = UnityEngine.Object.FindFirstObjectByType<ZombieManager>();
        if (zombies == null) return "REFUSED: no ZombieManager in the loaded scene.";
        _input = UnityEngine.Object.FindFirstObjectByType<PlayerInputController>();
        if (_input == null) return "REFUSED: no PlayerInputController; auto-engage cannot be suppressed.";
        if (!zombies.IsInitialized) zombies.Initialize();
        if (_recording) return "ALREADY RECORDING window=" + F(Time.time - _startedAt) + "s rounds=" + _rounds.Count;

        if (!Preflight()) return "REFUSED: reflected member missing: " + _reflectionSummary;

        var origin = anchor.transform.position;
        if (!TryFindArena(origin, out _arena)) return "REFUSED: no outdoor NavMesh point within 32 m";
        var moved = MoveSquad(units, origin, _arena);

        BeginRecording(anchor);
        EnableOutbreak();
        _root = new GameObject("~MeleeBlockProbe");
        _root.hideFlags = HideFlags.HideAndDontSave;

        var zombieType = zombies.ResolveAmbientZombieTypeForSpawn();
        if (!SpawnAttacker(zombieType, zombies, out var spawnError)) return RefuseStart(spawnError);

        _defense = UnitDirectDefense.Ensure(anchor);
        _defense.SetBlockHeld(false);
        StartRounds();
        return "STARTED spawned=1 api=" + _spawnApi + " anchor=(" + F(_arena.x) + "," + F(_arena.y) + "," + F(_arena.z) +
               ") anchorDist=" + F(Vector3.Distance(origin, _arena)) + " moved=" + moved +
               " manager=" + (_manager != null) + " preflight=" + _reflectionSummary + " recorder=" + (_subscribed ? "subscribed" : "NO EVENT BUS") +
               " rounds=" + _rounds.Count;
    }

    /// <summary>Write p6-probe.json, unsubscribe, stop the rounds. One call, no waiting.</summary>
    public static string Collect()
    {
        if (!_recording && TryForwardToLiveRecorder("Collect", out var forwarded)) return forwarded;
        // No recorder in this assembly and no run here: write NOTHING. A fresh run_script assembly must never
        // overwrite the real p6-probe.json with an empty report.
        if (!_recording && _startedAt <= 0f)
            return "NO LIVE RECORDER: Collect wrote nothing (no recording in this or any loaded assembly).";
        var collectedAt = Time.time;
        var hadRecorder = _startedAt > 0f;
        Unsubscribe();
        _recording = false;
        RestoreOutbreak();
        FinaliseRound();
        var path = WriteReport(collectedAt, hadRecorder);
        return "COLLECTED window=" + F(WindowSeconds(collectedAt)) + "s rounds=" + _rounds.Count +
               " " + RoundsSummary() + " requestFailures=" + _requestFailures + " heals=" + _heals +
               " foreignTicks=" + _foreignTicks + " roundTimeouts=" + _roundTimeouts +
               " missesDiscarded=" + CountMisses() + " inconclusive=" + CountInconclusive() +
               " minHealth=" + F(_minHealthFraction) + " minStamina=" + F(_minStamina) +
               " exceptions=" + _exceptionCount + " disagreements=" + Disagreements.Count +
               " wrote=" + (path ?? "<write failed>");
    }

    /// <summary>End the armed/leave-in-play run and restore every gate this probe touched.</summary>
    public static string Stop()
    {
        if (_startedAt <= 0f && TryForwardToLiveRecorder("Stop", out var forwarded)) return forwarded;
        if (_startedAt <= 0f) return "NO LIVE RECORDER: Stop did nothing (nothing to abort).";
        Unsubscribe();
        _recording = false;
        RestoreOutbreak();
        DestroySpawned();
        return PlayTestHarness.Abort();
    }

    /// <summary>
    ///     The single idempotent restore for the one session gate this probe opens. Called from Stop,
    ///     Collect, a Start that refuses after the gate opened, the 200 s timeout, and
    ///     EditorApplication.playModeStateChanged (ExitingPlayMode covers harness abort/timeout, the
    ///     user's Play toggle, a user Stop, and teardown after an exception). Safe to call repeatedly.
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
        _outbreakStartDayAfter = OutbreakGate.OutbreakStartDay;
        _outbreakCaptured = false;
    }

    /// <summary>
    ///     Resolves the one reflected field: PlayerInputController._suppressAutoEngageUntilAt, the same
    ///     field LeaveFightProbe sets. Returns false (and refuses Start) when it is gone.
    /// </summary>
    private static bool Preflight()
    {
        var missing = 0;
        _autoEngageField = _input.GetType().GetField("_suppressAutoEngageUntilAt",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic);
        if (_autoEngageField == null || _autoEngageField.FieldType != typeof(float))
        {
            _autoEngageField = null;
            missing++;
        }
        // The gate this fix adds is a component, but its enable switch is still resolved by reflection so a
        // rename/removal refuses the run instead of silently leaving the player's auto-combat alive.
        var autoCombatEnabled = typeof(SquadAutoEngage).GetProperty("enabled",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic);
        if (autoCombatEnabled == null || autoCombatEnabled.PropertyType != typeof(bool)) missing++;
        _reflectionChecked = 2;
        _reflectionMissing = missing;
        _reflectionSummary = _reflectionChecked + " members checked, " + missing + " missing";
        if (missing == 0) return true;
        _autoEngageField = null;
        return false;
    }

    /// <summary>Capture the pre-run suppression value once, before this probe writes it.</summary>
    private static void CaptureAutoEngage()
    {
        if (_autoEngageCaptured || _autoEngageField == null) return;
        _autoEngageSaved = (float)_autoEngageField.GetValue(_input);
        _autoEngageBefore = _autoEngageSaved; // the value BEFORE this probe writes the field
        _autoEngageCaptured = true;
    }

    /// <summary>Hold auto-engage shut for the whole run; called again every tick so it cannot lapse.</summary>
    private static void SuppressAutoEngage()
    {
        if (_autoEngageField == null || _input == null) return;
        _autoEngageField.SetValue(_input, Time.time + MaxRunSeconds + 60f);
    }

    /// <summary>Put the field back to the captured value on every exit path.</summary>
    private static void RestoreAutoEngage()
    {
        if (!_autoEngageCaptured) return;
        if (_autoEngageField != null && _input != null)
        {
            _autoEngageField.SetValue(_input, _autoEngageSaved);
            _autoEngageAfter = (float)_autoEngageField.GetValue(_input); // read back after the restore
            _autoEngageObserved = true;
        }
        _autoEngageCaptured = false;
    }

    /// <summary>
    ///     Stops the player's own auto-combat for the run. SquadAutoEngageBootstrap attaches it to the player
    ///     as well as squad members (SquadAutoEngageBootstrap.cs:24-26,136); Engage calls UnitCombat.Attack
    ///     (SquadAutoEngage.cs:307), which reaches TryRequestDirectSwing (UnitCombat.cs:154-168) and is a
    ///     player-owned hit on the probe's zombie that the auto-engage field cannot see.
    /// </summary>
    private static void DisablePlayerAutoCombat()
    {
        if (_anchor == null || _playerAutoCombatOff) return;
        _playerAutoCombat.Clear();
        var brains = _anchor.GetComponents<SquadAutoEngage>();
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
            else if (_anchor == null)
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

    /// <summary>Leaving play by any route other than our own Stop still restores and unsubscribes.</summary>
    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode) return;
        RestoreOutbreak();
        Unsubscribe();
        _recording = false;
    }

    /// <summary>Abort path for a Start that already opened the gate and subscribed the recorder.</summary>
    private static string RefuseStart(string reason)
    {
        Unsubscribe();
        _recording = false;
        RestoreOutbreak();
        DestroySpawned();
        return "REFUSED: " + reason;
    }

    private static void DestroySpawned()
    {
        UnhookAttacker();
        if (_zombieController != null)
        {
            if (_zombieController.Unit != null) UnityEngine.Object.Destroy(_zombieController.Unit.gameObject);
            else UnityEngine.Object.Destroy(_zombieController.gameObject);
            _zombieController = null;
            _zombie = null;
        }
        if (_root != null)
        {
            UnityEngine.Object.Destroy(_root);
            _root = null;
        }
    }

    private static void BeginRecording(Unit anchor)
    {
        ExceptionSamples.Clear();
        _rounds.Clear();
        Disagreements.Clear();
        _heals = _exceptionCount = _requestFailures = 0;
        _minStamina = anchor.Stats != null ? anchor.Stats.Stamina : 0f;
        _minHealthFraction = 1f;
        _anchor = anchor;
        _manager = CombatEncounterManager.Instance != null
            ? CombatEncounterManager.Instance
            : UnityEngine.Object.FindFirstObjectByType<CombatEncounterManager>();
        _startedAt = Time.time;
        _nextRoundAt = Time.time + 0.5f;
        CaptureAutoEngage();
        SuppressAutoEngage();
        DisablePlayerAutoCombat();
        Subscribe();
        _recording = true;
    }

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

    private static void SpawnFallback(ZombieType zombieType, List<ZombieController> spawned)
    {
        var spawner = UnityEngine.Object.FindFirstObjectByType<ZombieSpawner>();
        if (spawner == null) return;
        for (var i = 0; i < SpawnOffsets && spawned.Count == 0; i++)
        {
            var angle = (Mathf.PI * 2f / SpawnOffsets) * i;
            var near = _arena + new Vector3(Mathf.Cos(angle) * 2f, 0f, Mathf.Sin(angle) * 2f);
            if (!TrySampleOutdoor(near, out var point)) continue;
            var zombie = spawner.SpawnZombie(zombieType, point);
            if (zombie != null) spawned.Add(zombie);
        }
        _spawnApi += " + ZombieSpawner.SpawnZombie(fallback=" + spawned.Count + ")";
    }

    /// <summary>First NavMesh hit on 8..32 m rings that the spawner's own owned-house exclusion accepts.</summary>
    private static bool TryFindArena(Vector3 origin, out Vector3 arena)
    {
        foreach (var radius in AnchorRings)
        {
            for (var i = 0; i < AnchorBearings; i++)
            {
                var angle = (Mathf.PI * 2f / AnchorBearings) * i;
                var candidate = origin + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                if (TrySampleOutdoor(candidate, out arena)) return true;
            }
        }
        arena = origin;
        return false;
    }

    private static bool TrySampleOutdoor(Vector3 candidate, out Vector3 point)
    {
        point = candidate;
        if (!NavMesh.SamplePosition(candidate, out var hit, 2f, NavMesh.AllAreas)) return false;
        if (HomeSpawnExclusion.IsExcluded(hit.position, ArenaMargin)) return false;
        point = hit.position;
        return true;
    }

    private static int MoveSquad(UnitManager units, Vector3 origin, Vector3 arena)
    {
        var squad = units.FindNearbyUnits(origin, SquadMoveRadius);
        var moved = 0;
        for (var i = 0; i < squad.Count; i++)
        {
            if (!IsSquadUnit(squad[i])) continue;
            // Keep the squad out of encounter range: a squad-opened encounter would swing the zombie too.
            Warp(squad[i], arena + Vector3.back * 6f + new Vector3((i % 4) * 0.6f, 0f, (i / 4) * 0.6f));
            moved++;
        }
        return moved;
    }

    private static bool IsSquadUnit(Unit unit)
    {
        return unit != null && unit.IsAlive &&
               (unit.Role == UnitRole.Player || unit.Role == UnitRole.SquadMember || unit.Role == UnitRole.Survivor);
    }

    private static void Warp(Unit unit, Vector3 position)
    {
        var agent = unit.GetComponent<NavMeshAgent>();
        if (agent != null && agent.enabled && agent.isOnNavMesh) agent.Warp(position);
        else unit.transform.position = position;
    }

    private static void Subscribe()
    {
        if (!_ticking)
        {
            EditorApplication.update += Tick;
            _ticking = true;
        }
        Application.logMessageReceived += OnLog;
        var bus = CoreEventBus.Instance;
        if (bus == null) return;
        bus.Subscribe<CombatAttackWindupEvent>(OnWindup);
        bus.Subscribe<CombatTickResolvedEvent>(OnResolved);
        bus.Subscribe<UnitBlockedHitEvent>(OnBlockedHit);
        bus.Subscribe<UnitBlockBrokenEvent>(OnBlockBroken);
        bus.Subscribe<UnitDamagedEvent>(OnAttackerDamaged);
        bus.Subscribe<UnitDeathEvent>(OnUnitDied);
        _subscribed = true;
    }

    private static void Unsubscribe()
    {
        if (_ticking)
        {
            EditorApplication.update -= Tick;
            _ticking = false;
        }
        Application.logMessageReceived -= OnLog;
        if (!_subscribed) return;
        var bus = CoreEventBus.Instance;
        if (bus != null)
        {
            bus.Unsubscribe<CombatAttackWindupEvent>(OnWindup);
            bus.Unsubscribe<CombatTickResolvedEvent>(OnResolved);
            bus.Unsubscribe<UnitBlockedHitEvent>(OnBlockedHit);
            bus.Unsubscribe<UnitBlockBrokenEvent>(OnBlockBroken);
            bus.Unsubscribe<UnitDamagedEvent>(OnAttackerDamaged);
            bus.Unsubscribe<UnitDeathEvent>(OnUnitDied);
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

    private static void Tick()
    {
        if (!_recording) return;
        var now = Time.time;
        SuppressAutoEngage(); // hold auto-engage shut for the whole run, not just at Start
        DisablePlayerAutoCombat(); // and keep the player's own SquadAutoEngage off too
        // P6f: a foreign player-opened encounter can start after BeginRound and before the request; end it
        // every tick, not only at the round boundary. The probe's own TryRequestSwing is the direct route
        // (EncounterId 0), so this cannot end the swing under test.
        EndOpenEncounters();
        if (now - _startedAt >= MaxRunSeconds)
        {
            TimeOut();
            return;
        }
        TickRounds(now);
        if (_anchor != null && _anchor.Stats != null)
            _minStamina = Mathf.Min(_minStamina, _anchor.Stats.Stamina);
        KeepAnchorAlive();
    }

    /// <summary>
    ///     Hard cap: stop requesting rounds, leave unfinished scenarios inconclusive, write the report,
    ///     end the run and restore the gate. The in-flight attempt is abandoned (not finalised), so a
    ///     timeout can never manufacture a resolved round.
    /// </summary>
    private static void TimeOut()
    {
        _timedOut = true;
        _round = null;
        Collect();
        Stop();
    }

    /// <summary>Test-only: restores the live player to full health below 35%; never revives. Counted.</summary>
    private static void KeepAnchorAlive()
    {
        if (!_recording || _anchor == null) return;
        var health = _anchor.Health;
        if (health == null || health.MaxHealth <= 0f) return;
        var fraction = Mathf.Clamp01(health.CurrentHealth / health.MaxHealth);
        _minHealthFraction = Mathf.Min(_minHealthFraction, fraction);
        if (health.IsDead || fraction >= 0.35f) return;
        health.ResetHealthToMax();
        _heals++;
    }

    private static bool TryForwardToLiveRecorder(string method, out string result)
    {
        result = null;
        const System.Reflection.BindingFlags statics =
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        Type live = null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("MeleeBlockProbe", false);
            if (type == null || type == typeof(MeleeBlockProbe)) continue;
            var started = type.GetField("_startedAt", statics);
            if (started != null && (float)started.GetValue(null) > 0f) live = type;
        }
        if (live == null) return false;
        result = "FORWARDED to " + live.Assembly.GetName().Name + ": " + live.GetMethod(method)?.Invoke(null, null);
        return true;
    }

    private static float WindowSeconds(float collectedAt)
    {
        return _startedAt > 0f && collectedAt >= _startedAt ? collectedAt - _startedAt : 0f;
    }

    private static string Bool(bool value) => value ? "true" : "false";
    private static string F(float value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static string Escape(string value) => (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
}

