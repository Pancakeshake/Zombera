// SpecialityPlayProbe - combat-specialities play probe. Authored as partials so every file stays
// under 500 lines; run_script compiles ONE source, so tools/offline-specialities/Merge-Probe.ps1
// merges the partials into artifacts/combat-specialities/slot/deploy/SpecialityPlayProbe.cs.
//   Arm (edit mode, Boot) | Start (playing, joined) | Collect (after the report is written) | Stop.
// Every stat it changes is snapshotted and restored; the equipped weapon, OutbreakStartDay and the
// day number are restored too. It never calls save code, never touches the save list and never saves
// a scene or an asset. run_script compiles a new assembly per call, so Collect/Stop forward to the
// copy that ran Start by reflection. JsonUtility cannot read types local to the script, so the report
// is written as plain JSON text.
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
    private const string RunLabel = "speciality-play";
    private const int SettleSeconds = 5, ZombieCount = 6, MinimumZombies = 3;
    private const float ZombieRadius = 5f, ArenaMargin = 3f, SquadMoveRadius = 25f, MoveRadius = 2f;
    // Deadline budget: hostile waits 5 x 4 s, rifle 8 s, two melee cases 10 s each, six reload
    // measurements 4 s each (reload x2, reload.regrip x4), six 1 s arms-back waits (one per ReloadOnce),
    // the three 0.5 s reload.regrip settles, swing.speed hit wait 3 s, two stamina swing retries 3 s
    // each = 88.5 s of explicit deadlines. Joining can take ~84 s and the operator's wrapper stops
    // 250 s after arm, so the case total must stay well under 120 s and leave room for the swing clips
    // (which have no deadline of their own).
    private const float HostileWaitSeconds = 4f, RifleWindowSeconds = 8f, MeleeCaseSeconds = 10f;
    private const float ReloadTimeoutSeconds = 4f, SwingHitWaitSeconds = 3f, SwingRetrySeconds = 3f;
    private const int Bearings = 12, MoveOffsets = 8;
    private const float SwingTargetDistance = 1.0f, AutoEngageHoldSeconds = 60f;
    private static readonly float[] ArenaRings = { 8f, 12f, 16f, 24f, 32f };
    private const string DefaultOutDir = @"A:\Zombera\.claude\worktrees\peaceful-wozniak-bb3d15\artifacts\combat-specialities\slot";
    private const string M14ItemPath = "Assets/01_Game/05_Combat/Weapons/Rifle/M14/Data/M14.asset";
    private const string GlockItemPath = "Assets/01_Game/05_Combat/Weapons/Pistol/Glock/Data/Glock.asset";
    private const string KatanaItemPath = "Assets/01_Game/05_Combat/Weapons/Melee/Katana/Data/Katana.asset";
    private const string FryingPanItemPath = "Assets/01_Game/05_Combat/Weapons/Melee/FryingPan/Data/FryingPan.asset";

    private sealed class CaseRow
    {
        public string Case, Expected, Actual, Status, Note;
        public bool Pass;
    }

    private sealed class StatSnapshot
    {
        public UnitStatKey[] Keys;
        public int[] Levels;
        public float[] Xp;
        public float Stamina;
        public bool HadStore;
    }

    private static readonly List<CaseRow> Rows = new List<CaseRow>();
    private static readonly List<string> Exceptions = new List<string>();
    private static readonly List<ZombieController> Zombies = new List<ZombieController>();
    private static Unit _player;
    private static UnitStats _stats;
    private static WeaponSystem _weapon;
    private static EquipmentSystem _equipment;
    private static CombatEncounterManager _manager;
    private static CoreEventBus _bus;
    private static CombatSwingAnimator _swingAnimator;
    private static Animator _animator;
    private static ItemDefinition _originalItem;
    private static WeaponData _originalWeapon;
    private static StatSnapshot _snapshot;
    private static Vector3 _originalPosition;
    private static bool _running, _done, _statsRestored, _weaponRestored, _outbreakRestored;
    private static bool _ammoRestored, _outbreakCaptured, _subscribed, _recordingWeaponHits;
    // A restore that ran must not be repeated by Stop: a second restore of a player who started
    // empty-handed would re-run Unequip (false with no binding) and turn a good restore into a FAIL.
    private static bool _restoreRan;
    private static int _outbreakStartDay = -1, _dayNumber = -1, _exceptionCount, _meleeHits, _weaponHits, _spawnedZombies;
    private static bool _meleeHitPending, _hitPending, _hitSeen, _captureWindup;
    private static float _windupTime, _hitTime, _windupSeconds, _windupSpeed, _windupHitAt, _attackSpeed;
    private static float _reloadSeconds;
    private static float _reloadMaxFrameDelta;
    private static float _reloadClipFraction = -1f;
    private static CombatAttackStyle _windupStyle;
    private static string _attackStateName, _reportPath, _failure;
    // swing.speed evidence: the animator the component actually plays on, the state read, and the gate/request distance.
    private static readonly MethodInfo SwingAnimatorResolver =
        typeof(CombatSwingAnimator).GetMethod("ResolveAnimator", BindingFlags.Instance | BindingFlags.NonPublic);
    private static string _attackStateRead = "none", _attackFailureReason, _swingPlacementFailure;
    private static int _attackFallbackHash;
    private static float _attackSwingFloat = float.NaN, _swingRequestDistance = -1f;
    private static float _windupGate = CombatSwingAnimator.DefaultWindupDistance;
    private static bool _attackSwingActive, _attackSameAnimator, _swingFloatAvailable;
    private static bool _swingHighRefused, _swingHighOk;
    private static string _swingHighActual = string.Empty;
    private static Animator _swingFloatAnimator;
    private static Coroutine _routine;
    // The swing case warps its hostile to 1 m, inside the controller's 2 m auto-engage. HoldAutoEngage
    // sets PlayerInputController._suppressAutoEngageUntilAt and RestoreAutoEngage puts the old value back.
    private static PlayerInputController _inputController;
    private static FieldInfo _autoEngageField;
    private static bool _autoEngageLooked, _autoEngageCaptured, _autoEngageHeld, _autoEngageRestored;
    private static float _autoEngageOldValue;

    // ── Entry points ───────────────────────────────────────────────────────────────────────────

    /// <summary>Edit mode, active scene Boot: arm the leave-in-play harness run.</summary>
    public static string Arm()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return "REFUSED: play mode is already active or starting.";
        var active = SceneManager.GetActiveScene();
        if (!active.IsValid() || !string.Equals(active.name, PlayTestHarness.BootSceneName, StringComparison.OrdinalIgnoreCase))
            return "REFUSED: active scene is '" + (active.IsValid() ? active.name : "<invalid>") + "', not Boot.";
        Directory.CreateDirectory(OutDir);
        var result = PlayTestHarness.Arm(RunLabel, SettleSeconds, false, false, false, true);
        if (string.IsNullOrEmpty(result) || !result.StartsWith("QUEUED", StringComparison.Ordinal))
            return result ?? "REFUSED: PlayTestHarness.Arm returned no status.";
        return result + " label=" + RunLabel + " out=" + OutDir;
    }

    /// <summary>Playing and world joined: snapshot, spawn a hostile arena and start every case.</summary>
    public static string Start() { return StartRun(false); }

    /// <summary>The short slot: day-one reads and swing.speed only, same restore and report path as Start.</summary>
    public static string StartSwingOnly() { return StartRun(true); }

    private static string StartRun(bool swingOnly)
    {
        if (!_running && !_done && TryForwardToLive(swingOnly ? "StartSwingOnly" : "Start", out var live)) return live;
        if (!Application.isPlaying) return "REFUSED: not in play mode.";
        if (_running) return "ALREADY RUNNING " + Progress();
        if (_done) return "ALREADY DONE " + Summary();

        var game = GameManager.Instance;
        if (game == null) return "REFUSED: no GameManager in the loaded scene.";
        if (game.CurrentState != GameState.Playing) return "REFUSED: world not joined yet (GameState=" + game.CurrentState + ").";
        var units = UnitManager.Instance;
        if (units == null) return "REFUSED: no UnitManager; the session has not joined.";
        var player = units.FindFirstUnitByRole(UnitRole.Player);
        if (player == null || player.Stats == null) return "REFUSED: no player unit with stats.";

        BindPlayer(player);
        BeginRun();
        Subscribe();
        var arenaReason = BuildArena();
        if (arenaReason != null) _failure = arenaReason;
        _routine = _player.StartCoroutine(RunCases(swingOnly));
        return "STARTED " + (arenaReason == null ? "arena=" + _originalPosition.ToString() : arenaReason) + " spawned=" +
               _spawnedZombies + " cases=" + (swingOnly ? "swing-only" : "all");
    }

    private static void BindPlayer(Unit player)
    {
        _player = player;
        _stats = player.Stats;
        _weapon = player.GetComponent<WeaponSystem>();
        _equipment = player.GetComponent<EquipmentSystem>();
        _manager = CombatEncounterManager.Instance != null
            ? CombatEncounterManager.Instance
            : UnityEngine.Object.FindFirstObjectByType<CombatEncounterManager>();
        _swingAnimator = player.GetComponentInChildren<CombatSwingAnimator>();
        _animator = player.GetComponentInChildren<Animator>();
        _originalItem = _equipment != null ? _equipment.GetEquippedItem(EquipmentSlot.RightHand) : null;
        _originalWeapon = _weapon != null ? _weapon.EquippedWeapon : null;
        _originalAmmoState = CaptureAmmo();
        _originalPosition = player.transform.position;
    }

    private static void BeginRun()
    {
        _snapshot = Snapshot();
        _reportPath = Path.Combine(OutDir, "speciality-probe.json");
        _failure = null;
        Rows.Clear();
        Exceptions.Clear();
        _exceptionCount = 0;
        _running = true;
        _done = false;
        _statsRestored = _weaponRestored = _outbreakRestored = _ammoRestored = _autoEngageRestored = false;
        _restoreRan = false;
        _spawnedZombies = _spawnedByWave = _spawnedByFallback = 0;
        _zombieType = null;
        _activeReloadSnapshot = null;
        _reloadTestSource = null;
        BeginOutbreak();
    }

    private static void Subscribe()
    {
        Application.logMessageReceived += OnLog;
        _subscribed = true;
        _bus = CoreEventBus.Instance;
        if (_bus == null) return;
        _bus.Subscribe<CombatAttackWindupEvent>(OnWindup);
        _bus.Subscribe<CombatTickResolvedEvent>(OnResolved);
        _bus.Subscribe<WeaponHitEvent>(OnWeaponHit);
    }

    /// <summary>No-op while the coroutine runs; returns the case summary once the report is written.</summary>
    public static string Collect()
    {
        if (!_running && !_done && TryForwardToLive("Collect", out var live)) return live;
        if (!_done) return "RUNNING " + Progress();
        return Summary();
    }

    /// <summary>End the armed run and restore everything the probe changed.</summary>
    public static string Stop()
    {
        if (!_running && !_done && TryForwardToLive("Stop", out var live)) return live;
        if (_running && _player != null && _routine != null) _player.StopCoroutine(_routine);
        _routine = null;
        // A completed run already restored; keep its result. A stopped mid-run has not, so restore now.
        if (!_restoreRan) Restore();
        _running = false;
        _done = true;
        return "STOPPED " + Summary() + " harness=" + PlayTestHarness.Abort();
    }

    private static void BeginOutbreak()
    {
        if (!_outbreakCaptured)
        {
            _outbreakStartDay = OutbreakGate.OutbreakStartDay;
            var clock = DayNightController.Instance;
            _dayNumber = clock != null ? clock.DayNumber : -1;
            _outbreakCaptured = true;
        }
        OutbreakGate.OutbreakStartDay = 1;
        var day = DayNightController.Instance;
        if (day != null && day.DayNumber < 2) day.SetDayNumber(2);
    }

    private static bool TryForwardToLive(string method, out string result)
    {
        result = null;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("SpecialityPlayProbe", false);
            if (type == null || type == typeof(SpecialityPlayProbe)) continue;
            var running = type.GetField("_running", statics);
            var done = type.GetField("_done", statics);
            var live = (running != null && (bool)running.GetValue(null)) || (done != null && (bool)done.GetValue(null));
            if (!live) continue;
            var target = type.GetMethod(method, BindingFlags.Public | BindingFlags.Static);
            if (target == null) continue;
            result = "FORWARDED to " + assembly.GetName().Name + ": " + target.Invoke(null, null);
            return true;
        }
        return false;
    }

    // ── Swing animator reads ─────────────────────────────────────────────────────────────────

    /// <summary>ResolveAnimator is private, and only the component's own animator can show the played state.</summary>
    private static Animator ResolveSwingAnimator()
    {
        if (_swingAnimator == null || SwingAnimatorResolver == null) return null;
        try { return SwingAnimatorResolver.Invoke(_swingAnimator, null) as Animator; }
        catch (Exception) { return null; }
    }

    /// <summary>GetFloat warns on a missing parameter, so it is only called when the animator actually has it.</summary>
    private static float ReadSwingSpeedFloat(Animator animator)
    {
        if (animator == null) return float.NaN;
        if (!ReferenceEquals(animator, _swingFloatAnimator))
        {
            _swingFloatAnimator = animator;
            _swingFloatAvailable = HasAnimatorFloat(animator, CombatSwingAnimator.SwingSpeedParameter);
        }
        return _swingFloatAvailable ? animator.GetFloat(CombatSwingAnimator.SwingSpeedParameter) : float.NaN;
    }

    private static bool HasAnimatorFloat(Animator animator, string parameterName)
    {
        var parameters = animator.parameters;
        if (parameters == null) return false;
        for (var i = 0; i < parameters.Length; i++)
            if (parameters[i].type == AnimatorControllerParameterType.Float && parameters[i].name == parameterName)
                return true;
        return false;
    }

    /// <summary>
    ///     Moves the target inside the component's windup gate. The spawn ring is 2 m out and the gate is 1.6 m, so
    ///     a swing requested on a freshly topped-up hostile is refused by HandleWindup and plays nothing.
    /// </summary>
    private static bool PlaceInsideWindupGate(Unit target)
    {
        if (target == null) return false;
        _windupGate = ReadPrivateFloat(_swingAnimator, "maxWindupDistance", CombatSwingAnimator.DefaultWindupDistance);
        var from = _player.transform.position;
        var direction = target.transform.position - from;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) direction = _player.transform.forward;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) direction = Vector3.forward;
        var point = from + direction.normalized * SwingTargetDistance;
        var placement = NavMesh.SamplePosition(point, out var hit, 0.5f, NavMesh.AllAreas) ? hit.position : point;
        WarpOrPlace(target, placement);
        var delta = target.transform.position - _player.transform.position;
        delta.y = 0f;
        return _windupGate <= 0f || delta.sqrMagnitude <= _windupGate * _windupGate;
    }

    private static float ReadPrivateFloat(object target, string fieldName, float fallback)
    {
        var field = target != null ? target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic) : null;
        return field != null && field.GetValue(target) is float value ? value : fallback;
    }

    // ── Auto-engage hold ─────────────────────────────────────────────────────────────────────

    /// <summary>
    ///     Holds the player's 2 m auto-engage off for the rest of the run. The swing case warps a hostile to
    ///     1 m, inside that radius, and the fight it opened used to refuse the probe's own Blades 1 request.
    ///     The controller is resolved once from the game's ActiveInstances list and the private field is set
    ///     by reflection; a missing controller or field is not a case failure, only autoEngageHeld=false.
    ///     Re-entrant: the original value is captured once, so a second call in the same run refreshes the
    ///     hold without overwriting what RestoreAutoEngage puts back.
    /// </summary>
    private static bool HoldAutoEngage()
    {
        if (_autoEngageHeld) return true;
        if (!_autoEngageLooked)
        {
            _autoEngageLooked = true;
            _inputController = FindPlayerInputController();
            _autoEngageField = _inputController != null
                ? typeof(PlayerInputController).GetField("_suppressAutoEngageUntilAt",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                : null;
        }
        if (_inputController == null || _autoEngageField == null) return false;
        if (!_autoEngageCaptured)
        {
            _autoEngageOldValue = (float)_autoEngageField.GetValue(_inputController);
            _autoEngageCaptured = true;
        }
        var holdUntil = Time.time + AutoEngageHoldSeconds;
        _autoEngageField.SetValue(_inputController, holdUntil);
        _autoEngageHeld = _autoEngageField.GetValue(_inputController) is float held && held >= holdUntil - 0.01f;
        return _autoEngageHeld;
    }

    /// <summary>The controller lives on the player unit; the game keeps every active one in ActiveInstances.</summary>
    private static PlayerInputController FindPlayerInputController()
    {
        var controllers = PlayerInputController.ActiveInstances;
        if (controllers == null || controllers.Count == 0) return null;
        var unitField = typeof(PlayerInputController).GetField("playerUnit", BindingFlags.Instance | BindingFlags.NonPublic);
        for (var i = 0; i < controllers.Count; i++)
        {
            var controller = controllers[i];
            if (controller == null) continue;
            if (unitField == null || ReferenceEquals(unitField.GetValue(controller), _player)) return controller;
        }
        return null;
    }

    // ── Blades 100 swing measurement ────────────────────────────────────────────────────────

    /// <summary>
    ///     The Blades 100 half of swing.speed: the windup speed/seconds, the animator multiplier and the hit
    ///     frame offset. The row text and the pass flag are stored so the caller can still report them when
    ///     the later Blades 1 request is refused. Extracted to keep CaseSwingSpeed under the complexity limit.
    /// </summary>
    private static IEnumerator MeasureHighSwing(Unit target)
    {
        _swingHighRefused = false;
        _swingHighOk = false;
        _swingHighActual = string.Empty;
        _swingPlacementFailure = null;
        yield return OneSwing(target, 100, true);
        if (_windupStyle == CombatAttackStyle.Unknown) { _swingHighRefused = true; yield break; }
        var speed100 = _windupSpeed;
        var seconds100 = _windupSeconds;
        var style100 = _windupStyle;
        var hitAt100 = _windupHitAt;
        var windupTime = _windupTime;
        var distance100 = _swingRequestDistance;
        yield return WaitAttackState(style100);
        var anim100 = _attackSpeed;
        var state100 = _attackStateName;
        var stateRead100 = _attackStateRead;
        var sameAnimator100 = _attackSameAnimator;
        var swingActive100 = _attackSwingActive;
        var swingFloat100 = _attackSwingFloat;
        var fallback100 = _attackFallbackHash;
        var gate100 = _windupGate;
        var failure100 = _attackFailureReason ?? _swingPlacementFailure;
        var deadline = Time.time + SwingHitWaitSeconds;
        while (!_hitSeen && Time.time < deadline) yield return null;
        var hitSeen = _hitSeen;
        var deltaFrames = hitSeen ? (_hitTime - (windupTime + hitAt100)) / Mathf.Max(0.0001f, Time.deltaTime) : 999f;
        var authored = CombatSwingCatalog.SecondsFor(CombatSwingAttackerKind.PlayerSword, style100);
        var speedOk = Mathf.Abs(speed100 - 1.10f) <= 0.011f;
        var secondsExpected = authored / 1.10f;
        var secondsOk = Mathf.Abs(seconds100 - secondsExpected) <= Mathf.Max(0.0001f, secondsExpected * 0.01f);
        var stateSeen = stateRead100 == "current" || stateRead100 == "next";
        var animOk = stateSeen && Mathf.Abs(anim100 - 1.10f) <= 0.011f;
        var hitOk = hitSeen && Mathf.Abs(deltaFrames) <= 2.05f;
        _swingHighOk = speedOk && secondsOk && animOk && hitOk && failure100 == null;
        _swingHighActual = "high speed=" + F(speed100) + " seconds=" + F(seconds100) + " authored=" + F(authored) +
                           " expectedSeconds=" + F(secondsExpected) + " animator=" + F(anim100) + " state=" + state100 +
                           " stateRead=" + stateRead100 + " fallback=" + (stateRead100 == "none" ? "hash" + fallback100 : "none") +
                           " sameAnimator=" + Bool(sameAnimator100) + " swingActive=" + Bool(swingActive100) +
                           " swingSpeedFloat=" + FloatOrNa(swingFloat100) + " gate=" + F(gate100) + "m dist=" + F(distance100) + "m" +
                           " hitFrames=" + F(deltaFrames) +
                           (failure100 != null ? " FAIL=" + failure100 : string.Empty);
    }

    // ── Case driver ──────────────────────────────────────────────────────────────────────────

    private static IEnumerator RunCases(bool swingOnly)
    {
        yield return Drive(swingOnly ? RunCasesSwingOnlyCore() : RunCasesCore());
        Restore();
        WriteReport();
        _running = false;
        _done = true;
    }

    private static IEnumerator RunCasesCore()
    {
        // Let the probe's own spawn and the animator settle before the first read.
        yield return null;
        yield return null;
        CaseDayOne();
        yield return CaseRifle();
        yield return CaseBlade();
        yield return CaseImprovised();
        CaseBow();
        yield return CaseReload();
        yield return CaseReloadRegrip();
        yield return CaseStamina();
        yield return CaseSwingSpeed();
    }

    private static IEnumerator RunCasesSwingOnlyCore()
    {
        // Same settle as the full run, then the two cases the short slot needs.
        yield return null;
        yield return null;
        CaseDayOne();
        yield return CaseSwingSpeed();
    }

    /// <summary>
    ///     Drives nested case coroutines so an exception in any of them is caught and still reaches
    ///     Restore/WriteReport. C# forbids yield inside a try with a catch, hence the explicit drive.
    /// </summary>
    private static IEnumerator Drive(IEnumerator nested)
    {
        while (true)
        {
            var moved = false;
            object current = null;
            try
            {
                moved = nested.MoveNext();
                if (moved) current = nested.Current;
            }
            catch (Exception exception)
            {
                _failure = Describe(exception);
                yield break;
            }
            if (!moved) yield break;
            if (current is IEnumerator child)
            {
                yield return Drive(child);
                if (_failure != null) yield break;
            }
            else
            {
                yield return current;
            }
        }
    }
}
