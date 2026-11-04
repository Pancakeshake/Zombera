#if UNITY_EDITOR
// CraftedItemsProbe.cs - P9 in-play probe for the three crafted melee items. Authored outside Assets;
// run with `unity command run_script --file ... --entry CraftedItemsProbe.Arm|Start|Collect|Stop`.
//
// For each of weapon_machete / weapon_spear / weapon_spiked_bat it resolves the definition with
// InventoryRuntime.TryGetDefinition, equips it on the live player through EquipmentSystem.Equip (the real
// equipment path), reads MeleeClassProfiles.For(class) and MeleeWeaponData.ResolveProfile(), then has the
// player take REAL melee swings (CombatEncounterManager.TryRequestSwing) at a real zombie spawned by the p6
// path until one lands or RequestsPerItem is reached. It records raw damage, exception count and whether a
// weapon visual appeared (expected none). A no-weapon control repeats the same swing unarmed. The player's
// original equipment is restored on EVERY exit path. No pass boolean: artifacts/melee/p9/limits.md is the rule.
//
// run_script compiles a FRESH assembly per call, so Collect/Stop from a later call forward to the assembly
// that is actually recording (p6 MeleeBlockProbe.TryForwardToLiveRecorder); with no live recorder Collect
// writes nothing. Safety: no save/delete API, no scene save, no SaveAssets/Refresh, no .meta; every probe
// object is destroyed and every captured equipment binding restored on Collect, Stop, timeout and
// ExitingPlayMode. The p6 test-only heal keeps the player alive and every heal is counted.
using System;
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
using Zombera.Combat.Melee;
using Zombera.Core;
using Zombera.Data;
using Zombera.Inventory;
using Zombera.Systems;

public static partial class CraftedItemsProbe
{
    private const string RunLabel = "crafted-items-p9";
    private const string Worktree = "A:\\Zombera\\.claude\\worktrees\\melee-weapons-da2553";
    private const string ReportPath = Worktree + "\\artifacts\\melee\\p9\\crafted-items-probe.json";
    private const string BootSceneName = "Boot";
    private const float MaxRunSeconds = 170f;
    private const int RequestsPerItem = 6;
    private const float RequestGapSeconds = 1.4f;
    private const float ZombieDistance = 1.0f;

    private static readonly string[] ItemIds = { "weapon_machete", "weapon_spear", "weapon_spiked_bat" };

    private sealed class ItemResult
    {
        public string ItemId = "", Status = "inconclusive", Why = "";
        public bool Resolved, Equipped, Landed, VisualAppeared;
        public int Requests, RequestFailures, Exceptions, Ticks;
        public string RequestRefusal = "", HealthSource = "";
        public float Damage, TickDamage, ZombieHealthBefore, ZombieHealthAfter;
        public float ItemStartHealth, HealthAtRequest, HealthAtTick, HealthDelta, ForeignDamage;
        public bool DamageMatchesTick;
        public int WindupEncounterId = int.MinValue;
        public string WindupAttackStyle = "";
        public bool PlayerInEncounterBefore, ZombieInEncounterBefore;
        public int ClassInt;
        public string WeaponId = "";
        public float WeaponBaseDamage, ClassReach, ClassLightDamage, ClassHeavyDamage, ClassLightSwingSeconds,
            ClassLightStamina, ProfileReach, ProfileLightDamage, ProfileHeavyDamage;
        public bool Control;
    }

    private static Unit _player, _zombie;
    private static ZombieController _zombieController;
    private static CombatEncounterManager _manager;
    private static ZombieManager _zombies;
    private static EquipmentSystem _equipment;
    private static WeaponSystem _weapons;
    private static GameObject _root;
    private static bool _recording, _ticking, _armed, _stopped, _timedOut, _playModeSubscribed, _equipmentCaptured, _outbreakCaptured;
    private static int _index, _heals, _exceptions, _requestFailures, _itemFailuresAtStart, _visualBefore;
    private static int _outbreakStartDay, _outbreakStartAfter, _outbreakRestored;
    private static float _startedAt, _nextActionAt, _healthBefore;
    private static Vector3 _arena;
    private static ItemDefinition _originalRight, _originalLeft;
    private static string _phase = "idle", _preflightSummary = "not run", _spawnApi = "(none)";
    private static int _preflightChecked, _preflightMissing;
    private static readonly List<ItemResult> Results = new List<ItemResult>(4);
    private static readonly List<string> Gaps = new List<string>(16);
    private static readonly List<string> Errors = new List<string>(8);
    private static readonly List<string> Events = new List<string>(16);
    private static readonly List<ZombieController> OwnedZombies = new List<ZombieController>(2);
    private static readonly List<DeathRecord> Deaths = new List<DeathRecord>(4);

    private sealed class DeathRecord
    {
        public string Unit = "", Source = "", SourceRole = "";
        public float At, Health, DamageTotal, LastDamageAt;
    }

    public static string Arm()
    {
        if (_armed) return "ALREADY ARMED label=" + RunLabel;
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
        if (_input == null) return "REFUSED: no PlayerInputController; auto-engage cannot be suppressed.";
        if (_recording) return "ALREADY RECORDING phase=" + _phase;

        // Read-only recipe half: the world is joined here, before any spawn or item action.
        CaptureRecipes();

        var missing = Preflight();
        if (missing.Count > 0)
        {
            for (var i = 0; i < missing.Count; i++) Errors.Add("reflected member missing: " + missing[i]);
            Debug.LogError("[CraftedItemsProbe] preflight FAILED: " + string.Join(", ", missing));
            WriteReport(false);
            return "REFUSED: reflected member missing: " + string.Join(", ", missing);
        }

        if (CoreEventBus.Instance == null) return "REFUSED: no CoreEventBus; swing ticks cannot be observed.";        _manager = CombatEncounterManager.Instance ?? UnityEngine.Object.FindFirstObjectByType<CombatEncounterManager>();
        if (_manager == null) return "REFUSED: no CombatEncounterManager.";
        _equipment = _player.GetComponent<EquipmentSystem>();
        if (_equipment == null) return "REFUSED: player has no EquipmentSystem.";
        _weapons = _player.GetComponent<WeaponSystem>();
        if (_weapons == null) return "REFUSED: player has no WeaponSystem.";
        _zombies = UnityEngine.Object.FindFirstObjectByType<ZombieManager>();
        if (_zombies == null) return "REFUSED: no ZombieManager in the loaded scene.";
        if (!_zombies.IsInitialized) _zombies.Initialize();

        CaptureEquipment();
        if (!TryFindArena(_player.transform.position, out _arena))
        {
            RestoreEquipment();
            return "REFUSED: no outdoor NavMesh point within 32 m of the player.";
        }
        // p6 EnableOutbreak (MeleeBlockProbe.cs:287-297): the spawn gate returns null/empty until the
        // start day is open. Captured here, set to 1, restored on every exit path.
        _outbreakStartDay = OutbreakGate.OutbreakStartDay;
        _outbreakCaptured = true;
        OutbreakGate.OutbreakStartDay = 1;
        _outbreakStartAfter = OutbreakGate.OutbreakStartDay;
        if (!SpawnZombie(out var why))
        {
            RestoreOutbreak();
            RestoreEquipment();
            return "REFUSED: first spawn failed, run stopped: " + why;
        }

        BeginRecording();
        _root = new GameObject("~CraftedItemsProbe") { hideFlags = HideFlags.HideAndDontSave };
        Debug.Log("[CraftedItemsProbe] reflection preflight: " + _preflightSummary);
        return "STARTED player=" + _player.name + " zombie=" + (_zombie != null ? _zombie.name : "<none>") +
               " spawn=" + _spawnApi + " preflight=" + _preflightSummary + " items=" + ItemIds.Length +
               " requestsPerItem=" + RequestsPerItem + " boundSeconds=" + F(RequestsPerItem * RequestGapSeconds);
    }

    public static string Collect()
    {
        if (!ShouldCollect()) 
        {
            if (TryForwardToLiveRecorder("Collect", out var forwarded)) return forwarded;
            return "NO LIVE RECORDER: Collect wrote nothing (no recording in this or any loaded assembly).";
        }
        var had = _startedAt > 0f;
        Unsubscribe();
        _recording = false;
        RestoreEquipment();
        RestoreAutoEngage();
        RestorePlayerAutoCombat();
        RestoreOutbreak();
        var path = WriteReport(had);
        var readBack = AutoCombatReadBackSummary();
        DestroyOwned();
        return "COLLECTED phase=" + _phase + " window=" + F(Window(Time.time)) + "s results=" + Results.Count +
               " landed=" + CountLanded() + " requestFailures=" + _requestFailures + " heals=" + _heals +
               " gaps=" + Gaps.Count + " errors=" + Errors.Count + " squadAutoEngage=[" + readBack + "]" +
               " wrote=" + (path ?? "<write failed>");
    }

    public static string Stop()
    {
        if (!ShouldCollect())
        {
            if (TryForwardToLiveRecorder("Stop", out var forwarded)) return forwarded;
            return "NO LIVE RECORDER: Stop did nothing (nothing to abort in this or any loaded assembly).";
        }
        Unsubscribe();
        _recording = false;
        _stopped = true;
        RestoreEquipment();
        RestoreAutoEngage();
        RestorePlayerAutoCombat();
        RestoreOutbreak();
        DestroyOwned();
        return AbortHarness();
    }

    private static bool ShouldCollect() => _recording || (_startedAt > 0f && !_stopped);

    private static void BeginRecording()
    {
        Results.Clear();
        Gaps.Clear();
        Errors.Clear();
        Events.Clear();
        _index = _heals = _exceptions = _requestFailures = _itemFailuresAtStart = 0;
        Deaths.Clear();
        _timedOut = false;
        _stopped = false;
        _armed = false;
        _startedAt = Time.time;
        _nextActionAt = _startedAt + 0.5f;
        _phase = "items";
        ResetSwingState();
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
        if (CoreEventBus.Instance != null) CoreEventBus.Instance.Subscribe<UnitDeathEvent>(OnUnitDeath);
        if (CoreEventBus.Instance != null) CoreEventBus.Instance.Subscribe<UnitDamagedEvent>(OnAttackerDamaged);
        SubscribeCombat();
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
        if (CoreEventBus.Instance != null) CoreEventBus.Instance.Unsubscribe<UnitDeathEvent>(OnUnitDeath);
        if (CoreEventBus.Instance != null) CoreEventBus.Instance.Unsubscribe<UnitDamagedEvent>(OnAttackerDamaged);
        UnsubscribeCombat();
    }

    /// <summary>Records the source of any subject or attacker death, so a stray kill is never silent.</summary>
    private static void OnUnitDeath(UnitDeathEvent death)    {
        var source = SourceName(death.DamageSource);
        var role = RoleName(death.DamageSource);
        if (_zombie != null && death.UnitObject == _zombie.gameObject)
        {
            // UnitHealth.Died may have written the record a moment earlier; fill its source rather than duplicate.
            if (Deaths.Count > 0 && Deaths[Deaths.Count - 1].Unit.StartsWith("attacker:", StringComparison.Ordinal) &&
                Deaths[Deaths.Count - 1].At >= Time.time - 0.5f)
            {
                Deaths[Deaths.Count - 1].Source = source;
                Deaths[Deaths.Count - 1].SourceRole = role;
                return;
            }
            Deaths.Add(new DeathRecord
            {
                Unit = "attacker:" + _zombie.name, Source = source, SourceRole = role,
                Health = CurrentZombieHealth(), DamageTotal = _damageTotal, LastDamageAt = _lastDamageAt, At = Time.time
            });
        }
        if (_player != null && death.UnitObject == _player.gameObject)
            Deaths.Add(new DeathRecord { Unit = "player:" + _player.name, Source = source, SourceRole = role, At = Time.time });
    }

    private static string RoleName(GameObject source)
    {
        var unit = source != null ? source.GetComponent<Unit>() : null;
        return unit != null ? unit.Role.ToString() : (source != null ? "non-unit" : "(none)");
    }

    private static string SourceName(GameObject source) => source != null ? source.name : "(none)";

    private static string DeathSourceFor(string prefix)
    {
        for (var i = Deaths.Count - 1; i >= 0; i--)
            if (Deaths[i].Unit.StartsWith(prefix, StringComparison.Ordinal)) return Deaths[i].Source;
        return "(none)";
    }

    /// <summary>The item in progress is not a clean reading when a death landed inside its window.</summary>
    private static void MarkCurrentInconclusive(string why)
    {
        if (Results.Count == 0) return;
        var result = Results[Results.Count - 1];
        result.Status = "inconclusive";
        result.Why = why;
    }

    private static void RestoreOutbreak()
    {
        if (!_outbreakCaptured) return;
        OutbreakGate.OutbreakStartDay = _outbreakStartDay;
        _outbreakRestored = OutbreakGate.OutbreakStartDay;
        _outbreakCaptured = false;
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode) return;
        RestoreAutoEngage();
        RestorePlayerAutoCombat();
        RestoreEquipment();
        RestoreOutbreak();
        Unsubscribe();
        _recording = false;
        DestroyOwned();
    }

    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Exception && type != LogType.Error) return;
        if (condition.IndexOf("CraftedItems", StringComparison.OrdinalIgnoreCase) < 0 &&
            condition.IndexOf("Zombera.Combat", StringComparison.OrdinalIgnoreCase) < 0 &&
            condition.IndexOf("EquipmentSystem", StringComparison.OrdinalIgnoreCase) < 0) return;
        _exceptions++;
        if (Events.Count < 16) Events.Add("exception: " + condition);
    }

    private static void Tick()
    {
        if (!_recording) return;
        var now = Time.time;
        SuppressAutoEngage(); // hold the player's auto-engage shut for the whole run, not just at Start
        EndOpenEncounters();  // no encounter may own this pair on any frame, not only at a request
        if (now - _startedAt >= MaxRunSeconds) { TimeOut(); return; }
        KeepPlayerAlive();
        if (_zombie == null || !_zombie.IsAlive)
        {
            var source = DeathSourceFor("attacker");
            if (!EnsureAttackerAvailable(out var why))
            {
                Gaps.Add("attacker unavailable before item " + (_index + 1) + " (source " + source + "): " + why);
                MarkCurrentInconclusive("the attacker died during the item (source " + source + ")");
                FinishRun();
                return;
            }
            // p6e: keep the same item alive on the fresh body instead of losing it (and the control) to
            // an earlier item's hits. Discard the in-flight swing and re-read the new body's health.
            if (_swing != null && !_swing.Finalised) { _swing.Discarded = true; _swing.Finalised = true; _swing = null; }
            if (Results.Count > 0)
            {
                var current = Results[Results.Count - 1];
                current.ItemStartHealth = CurrentZombieHealth();
                current.ZombieHealthBefore = current.ItemStartHealth;
                current.HealthSource = "replacement " + _attackerReplacements + ": UnitHealth.CurrentHealth read back";
                current.Why = "attacker replaced during the item; health re-based and the item retried";
            }
            _nextActionAt = now + 0.3f;
            return;
        }
        if (_player == null || !_player.IsAlive || (_player.Health != null && _player.Health.IsDead))
        {
            var source = DeathSourceFor("player");
            Gaps.Add("player dead before item " + (_index + 1) + " (source " + source + "); remaining repetitions inconclusive");
            MarkCurrentInconclusive("the player died during the item (source " + source + ")");
            _index = ItemIds.Length + 1;
            FinishRun();
            return;
        }
        if (_index >= ItemIds.Length + 1) { FinishRun(); return; }
        if (now < _nextActionAt) return;
        if (_phase == "items")
        {
            BeginItem(_index < ItemIds.Length ? ItemIds[_index] : "unarmed-control");
            return;
        }
        TickSwing(now);
    }

    private static void BeginItem(string itemId)
    {
        if (!EnsureAttackerAvailable(out var why))
        {
            Gaps.Add("attacker unavailable before " + itemId + ": " + why);
            FinishRun();
            return;
        }
        var result = new ItemResult { ItemId = itemId, Control = itemId == "unarmed-control" };
        Results.Add(result);
        _phase = "swing";
        _itemFailuresAtStart = _requestFailures;
        var health = _zombie.Health;
        _healthBefore = health != null ? health.CurrentHealth : 0f;
        result.ItemStartHealth = _healthBefore;
        result.ZombieHealthBefore = _healthBefore;
        result.HealthSource = "UnitHealth.CurrentHealth read back after EnsureAttackerAvailable (replacement=" +
                              _attackerReplacements + ")";
        _visualBefore = CountRenderers(_weapons != null ? _weapons.transform : null);

        if (result.Control)
        {
            // A 2H item can bind both hands; unequip both so the control really is unarmed.
            _equipment.Unequip(EquipmentSlot.RightHand);
            _equipment.Unequip(EquipmentSlot.LeftHand);
            result.Resolved = true;
            result.Equipped = true;
            FillProfile(result, null, MeleeClass.Unarmed);
        }
        else
        {
            if (!InventoryRuntime.TryGetDefinition(itemId, out var item) || item == null)
            {
                result.Status = "inconclusive";
                result.Why = "InventoryRuntime.TryGetDefinition('" + itemId + "') returned false";
                Gaps.Add(result.Why);
                AdvanceItem(result);
                return;
            }
            result.Resolved = true;
            result.WeaponId = item.equippedWeaponData != null ? item.equippedWeaponData.weaponId : "";
            result.WeaponBaseDamage = item.equippedWeaponData != null ? item.equippedWeaponData.baseDamage : 0f;
            result.Equipped = _equipment.Equip(EquipmentSlot.RightHand, item);
            if (!result.Equipped)
            {
                result.Status = "inconclusive";
                result.Why = "EquipmentSystem.Equip(RightHand, " + itemId + ") returned false";
                Gaps.Add(result.Why);
                AdvanceItem(result);
                return;
            }
            FillProfile(result, item.equippedWeaponData != null ? item.equippedWeaponData.meleeWeaponData : null, MeleeClass.Unarmed);
        }

        result.VisualAppeared = CountRenderers(_weapons.transform) > _visualBefore;
        _nextActionAt = Time.time + 0.4f;
    }

    private static void FillProfile(ItemResult result, MeleeWeaponData melee, MeleeClass fallback)
    {
        var cls = melee != null ? melee.meleeClass : fallback;
        result.ClassInt = (int)cls;
        var classProfile = MeleeClassProfiles.For(cls);
        result.ClassReach = classProfile.ReachMeters;
        result.ClassLightDamage = classProfile.LightDamage;
        result.ClassHeavyDamage = classProfile.HeavyDamage;
        result.ClassLightSwingSeconds = classProfile.LightSwingSeconds;
        result.ClassLightStamina = classProfile.LightStaminaCost;
        var resolved = melee != null ? melee.ResolveProfile() : classProfile;
        result.ProfileReach = resolved.ReachMeters;
        result.ProfileLightDamage = resolved.LightDamage;
        result.ProfileHeavyDamage = resolved.HeavyDamage;
    }

    private static void TickSwing(float now)
    {
        var result = Results[Results.Count - 1];
        if (_swing != null && !_swing.Finalised)
        {
            // A tick is the only evidence; wait for it inside this swing's own deadline.
            if (_swing.Ticks > 0)
            {
                if (now >= _swing.ResolvedAt + PostTickSettleSeconds) FinaliseSwing(result, now);
                return;
            }
            if (now > _swing.Deadline) TimeoutSwing(now);
            return;
        }
        if (result.Requests >= RequestsPerItem)
        {
            result.ZombieHealthAfter = CurrentZombieHealth();
            result.Status = "recorded";
            if (result.Ticks == 0)
            {
                // No accepted swing produced a tick: the only honest change is health lost between the
                // item's read-back start and here. It is foreign, reported raw, never the item's damage.
                var lost = result.ItemStartHealth - result.ZombieHealthAfter;
                result.HealthDelta = lost > 0f ? lost : 0f;
                result.Damage = 0f;
                result.DamageMatchesTick = P9SwingGate.HealthMatchesTick(result.HealthDelta, 0f);
                result.ForeignDamage = result.DamageMatchesTick ? 0f : result.HealthDelta;
                if (!result.DamageMatchesTick)
                {
                    result.Status = "inconclusive";
                    result.Why = "no own tick; health fell " + F(result.HealthDelta) +
                                 " (foreign damage, requests=" + result.Requests + ")";
                }
            }
            if (!result.Landed)
                result.Why = "no damage in " + RequestsPerItem + " requests; ticks=" + result.Ticks +
                            " foreignTicks=" + _foreignTicks + " swingTimeouts=" + _swingTimeouts;
            AdvanceItem(result);
            return;
        }
        if (now < _nextActionAt) return;
        // No encounter may own this pair while the probe's own swing is measured (p6d-cause.md).
        EndOpenEncounters();
        if (SwingClockBusy(now)) return;
        RequestSwing(result);
    }

    private static void AdvanceItem(ItemResult result)
    {
        result.Exceptions = _exceptions;
        result.RequestFailures = _requestFailures - _itemFailuresAtStart;
        _index++;
        _phase = "items";
        _nextActionAt = Time.time + 0.3f;
        if (_index >= ItemIds.Length + 1) FinishRun();
    }

    private static void FinishRun()
    {
        _phase = "done";
        _recording = false;
        Unsubscribe();
        RestoreEquipment();
        RestoreAutoEngage();
        RestorePlayerAutoCombat();
        RestoreOutbreak();
        WriteReport(_startedAt > 0f);
        DestroyOwned();
        _stopped = true;
        AbortHarness();
    }

    private static void TimeOut()
    {
        _timedOut = true;
        Gaps.Add("timedOut: item sequence did not finish inside MaxRunSeconds=" + F(MaxRunSeconds));
        _recording = false;
        Unsubscribe();
        RestoreEquipment();
        RestoreAutoEngage();
        RestorePlayerAutoCombat();
        RestoreOutbreak();
        WriteReport(true);
        DestroyOwned();
        _stopped = true;
        AbortHarness();
    }

    private static void KeepPlayerAlive()
    {
        if (_player == null || _player.Health == null) return;
        var fraction = Mathf.Clamp01(_player.Health.CurrentHealth / Mathf.Max(1f, _player.Health.MaxHealth));
        if (_player.Health.IsDead || fraction >= 0.35f) return;
        _player.Health.ResetHealthToMax();
        _heals++;
    }

    private static void CaptureEquipment()
    {
        _originalRight = _equipment.GetEquippedItem(EquipmentSlot.RightHand);
        _originalLeft = _equipment.GetEquippedItem(EquipmentSlot.LeftHand);
        _equipmentCaptured = true;
    }

    /// <summary>Every exit path: put the exact pre-probe bindings back (equip the original, else unequip).</summary>
    private static void RestoreEquipment()
    {
        if (!_equipmentCaptured || _equipment == null) return;
        try
        {
            if (_originalRight != null) _equipment.Equip(EquipmentSlot.RightHand, _originalRight);
            else _equipment.Unequip(EquipmentSlot.RightHand);
            if (_originalLeft != null) _equipment.Equip(EquipmentSlot.LeftHand, _originalLeft);
            else _equipment.Unequip(EquipmentSlot.LeftHand);
        }
        catch (Exception error)
        {
            Errors.Add("equipment restore threw: " + error.Message);
            Debug.LogError("[CraftedItemsProbe] equipment restore threw: " + error);
        }
        _equipmentCaptured = false;
    }

    private static void DestroyOwned()
    {
        UnhookAttacker();
        for (var i = 0; i < OwnedZombies.Count; i++)
        {
            var zombie = OwnedZombies[i];
            if (zombie == null) continue;
            if (zombie.Unit != null) UnityEngine.Object.Destroy(zombie.Unit.gameObject);
            else UnityEngine.Object.Destroy(zombie.gameObject);
        }
        OwnedZombies.Clear();
        _zombieController = null;
        _zombie = null;
        if (_root != null) { UnityEngine.Object.Destroy(_root); _root = null; }
    }

    private static int CountRenderers(Transform root) => root == null ? 0 : root.GetComponentsInChildren<Renderer>(true).Length;
    private static int CountLanded()
    {
        var count = 0;
        for (var i = 0; i < Results.Count; i++) if (Results[i].Landed) count++;
        return count;
    }

    private static string F(float value) => value.ToString("0.000", CultureInfo.InvariantCulture);
    private static string Bool(bool value) => value ? "true" : "false";
    private static string Escape(string value) => (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
    private static float Window(float now) => _startedAt > 0f && now >= _startedAt ? now - _startedAt : 0f;
}
#endif
