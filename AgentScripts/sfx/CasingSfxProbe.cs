// Play-mode only: proves the v3p casing cues against the real bridge. Arm() subscribes the landing event
// through CoreEventBus and resets its counters; FireRealUzi() equips the real Uzi, aims 5 m ahead of the
// player on the house floor and fires through WeaponSystem.TryFireAt; CheckRealUzi() waits past the
// 0.55-0.75 s casing flight and reads the event counters plus SfxPlaybackLog. Event-only rows publish one
// CasingLandedEvent at the player and check exactly one play; the last row publishes HardSurface=false and
// requires zero plays. One call per step; SessionState survives the fresh run_script assembly each call.
// The probe never touches saves, save lists, scenes, prefabs or AssetDatabase.SaveAssets. ASCII only.
using System;
using System.Globalization;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.Audio;
using Zombera.Combat;
using Zombera.Combat.Firearms;
using Zombera.Core;
using Zombera.Data;
using Zombera.Systems;

public static class CasingSfxProbe
{
    private const float LandingWaitSeconds = 1.3f;
    private const string KeyPrefix = "CasingSfxProbe.";
    private const float AimDistance = 5f;
    private const string WeaponRoot = "Assets/01_Game/05_Combat/Weapons";

    // Statics reset between run_script calls; every value read across steps lives in SessionState.
    private static bool _subscribed { get => SessionState.GetBool(KeyPrefix + "sub", false); set => SessionState.SetBool(KeyPrefix + "sub", value); }
    private static int _seen { get => SessionState.GetInt(KeyPrefix + "seen", 0); set => SessionState.SetInt(KeyPrefix + "seen", value); }
    private static int _hard { get => SessionState.GetInt(KeyPrefix + "hard", 0); set => SessionState.SetInt(KeyPrefix + "hard", value); }
    private static int _soft { get => SessionState.GetInt(KeyPrefix + "soft", 0); set => SessionState.SetInt(KeyPrefix + "soft", value); }
    private static int _p9Hard { get => SessionState.GetInt(KeyPrefix + "p9hard", 0); set => SessionState.SetInt(KeyPrefix + "p9hard", value); }
    private static float _markTime { get => SessionState.GetFloat(KeyPrefix + "mark", 0f); set => SessionState.SetFloat(KeyPrefix + "mark", value); }
    private static float _fireTime { get => SessionState.GetFloat(KeyPrefix + "fire", 0f); set => SessionState.SetFloat(KeyPrefix + "fire", value); }
    private static bool _fired { get => SessionState.GetBool(KeyPrefix + "fired", false); set => SessionState.SetBool(KeyPrefix + "fired", value); }
    private static bool _hasPrevious { get => SessionState.GetBool(KeyPrefix + "prev?", false); set => SessionState.SetBool(KeyPrefix + "prev?", value); }
    private static string _previousName { get => SessionState.GetString(KeyPrefix + "prev", string.Empty); set => SessionState.SetString(KeyPrefix + "prev", value); }

    // True only in the assembly copy that actually subscribed, so Stop can remove that exact delegate.
    private static bool _armedInThisAssembly;

    /// <summary>Step 1: subscribe the landing event once and reset the counters. Call before any row.</summary>
    public static string Arm()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!CoreEventBus.HasInstance) return "no CoreEventBus";
        if (SfxService.Instance == null) return "no SfxService";
        if (!_subscribed)
        {
            CoreEventBus.Instance.Subscribe<CasingLandedEvent>(OnCasingLanded);
            _subscribed = true;
            _armedInThisAssembly = true;
        }

        ResetCounters();
        return "Armed casings subscribed=" + _subscribed + " t=" + F(Time.time);
    }

    /// <summary>
    ///     Step 2 (row 1): equip the real Uzi, keep the previous weapon, then fire once through the live
    ///     WeaponSystem 5 m ahead of the player. The shot's casing port is above the house floor, so the
    ///     solver's downward read lands on a hard surface; CheckRealUzi() proves that with the event.
    /// </summary>
    public static string FireRealUzi()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!_subscribed) return "not armed (call Arm first)";
        if (!GameplayActive()) return "not in a gameplay state";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        var weapons = FindWeapons(player);
        if (weapons == null) return "no WeaponSystem on the player unit";
        var data = FindWeaponData("Uzi_WeaponData");
        if (data == null) return "weapon data not found: Uzi_WeaponData";

        if (!_hasPrevious)
        {
            _previousName = weapons.EquippedWeapon != null ? weapons.EquippedWeapon.name : string.Empty;
            _hasPrevious = true;
        }

        weapons.EquipWeapon(data);
        ResetCounters();
        _fireTime = Time.time;
        var aim = player.position + player.forward * AimDistance;
        _fired = weapons.TryFireAt(aim, true);
        return "Fired uzi=" + _fired + " loaded=" + weapons.LoadedRounds + " reserve=" + weapons.ReserveRounds +
               " aim=ahead " + V(aim) + " t=" + F(_fireTime);
    }

    /// <summary>Step 3 (row 1): wait past the flight, then PASS only on a hard P9 landing and a played Casing.Pistol.</summary>
    public static string CheckRealUzi()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!_fired) return "FAIL fired=0 (call FireRealUzi first)";
        var elapsed = Time.time - _fireTime;
        if (elapsed < LandingWaitSeconds)
            return "WAIT elapsed=" + F(elapsed) + "s (casing flight is 0.55-0.75 s; call CheckRealUzi again)";

        var played = CountCue("Casing.Pistol", out var listenerDistance);
        var common = " fired=1 events=" + _seen + " hard=" + _hard + " soft=" + _soft + " p9hard=" + _p9Hard +
                     " cue=Casing.Pistol played=" + played;
        if (_seen == 0) return "VOID" + common + " reason=no-casing-landed";
        if (_hard == 0) return "VOID" + common + " reason=casing-landed-soft-or-no-hit";
        if (_p9Hard == 0) return "FAIL" + common + " reason=hard-landing-was-not-p9";
        if (played < 1) return "FAIL" + common + " reason=hard-p9-landing-did-not-play";
        return "PASS" + common + " listenerDist=" + F(listenerDistance);
    }

    /// <summary>
    ///     Steps 4-9 (rows 2-4, event-only): publish one landing for the named caliber at the player.
    ///     Accepted names: rifle (R556), shotgun (Sg), heavy/B50 (B50).
    /// </summary>
    public static string PublishEvent(string caliberName, bool hardSurface)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!_subscribed) return "not armed (call Arm first)";
        if (!GameplayActive()) return "not in a gameplay state";
        if (!TryCaliber(caliberName, out var caliber)) return "unknown caliber: " + caliberName;
        var player = FindPlayer();
        if (player == null) return "no player unit";

        ResetCounters();
        CoreEventBus.PublishGlobal(new CasingLandedEvent
        {
            Caliber = caliber,
            Point = player.position,
            HardSurface = hardSurface
        });
        return "Published event-only caliber=" + caliber + " hard=" + hardSurface + " point=" + V(player.position) +
               " t=" + F(_markTime);
    }

    /// <summary>Checks one event-only row: expectedPlayed=1 for rows 2-4, 0 for the soft control.</summary>
    public static string CheckEvent(string cueId, int expectedPlayed)
    {
        if (!Application.isPlaying) return "not in play mode";
        var played = CountCue(cueId, out var listenerDistance);
        var eventOk = expectedPlayed == 0 ? _hard == 0 && _soft == 1 : _hard == 1 && _soft == 0;
        var pass = _seen == 1 && eventOk && played == expectedPlayed;
        return (pass ? "PASS" : "FAIL") + " event-only events=" + _seen + " hard=" + _hard + " soft=" + _soft +
               " cue=" + cueId + " played=" + played + " expected=" + expectedPlayed +
               " listenerDist=" + F(listenerDistance);
    }

    /// <summary>Undeploy: restore the previous weapon, remove the subscription and reset counters.</summary>
    public static string Stop()
    {
        if (TryForwardToLive("Stop", out var forwarded)) return forwarded;
        if (_armedInThisAssembly && _subscribed && CoreEventBus.HasInstance)
            CoreEventBus.Instance.Unsubscribe<CasingLandedEvent>(OnCasingLanded);
        _subscribed = false;
        _armedInThisAssembly = false;
        var restored = RestorePrevious();
        ResetCounters();
        return "Stopped restored=" + restored;
    }

    private static void OnCasingLanded(CasingLandedEvent gameEvent)
    {
        _seen++;
        if (gameEvent.HardSurface) _hard++;
        else _soft++;
        if (gameEvent.HardSurface && gameEvent.Caliber == CasingCaliber.P9) _p9Hard++;
    }

    private static void ResetCounters()
    {
        _seen = 0;
        _hard = 0;
        _soft = 0;
        _p9Hard = 0;
        _markTime = Time.time;
    }

    private static int CountCue(string cueId, out float listenerDistance)
    {
        listenerDistance = -1f;
        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var count = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var played = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = buffer[i];
            if (entry.Time < _markTime || entry.CueId != cueId) continue;
            played++;
            listenerDistance = Mathf.Max(listenerDistance, DistanceToListener(entry.Position));
        }

        return played;
    }

    private static bool RestorePrevious()
    {
        if (!_hasPrevious) return false;
        var player = FindPlayer();
        var weapons = player != null ? FindWeapons(player) : null;
        if (weapons == null) return false;
        var previous = _previousName.Length > 0 ? FindWeaponData(_previousName) : null;
        weapons.EquipWeapon(previous);
        _previousName = string.Empty;
        _hasPrevious = false;
        return true;
    }

    private static bool TryForwardToLive(string method, out string result)
    {
        result = null;
        const BindingFlags statics = BindingFlags.Static | BindingFlags.NonPublic;
        Type live = null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType("CasingSfxProbe", false);
            if (type == null || type == typeof(CasingSfxProbe)) continue;
            var armed = type.GetField("_armedInThisAssembly", statics);
            if (armed != null && (bool)armed.GetValue(null)) live = type;
        }

        if (live == null) return false;
        var target = live.GetMethod(method, BindingFlags.Public | BindingFlags.Static);
        if (target == null) return false;
        result = "FORWARDED to " + live.Assembly.GetName().Name + ": " + target.Invoke(null, null);
        return true;
    }

    private static bool TryCaliber(string name, out CasingCaliber caliber)
    {
        switch ((name ?? string.Empty).ToLowerInvariant())
        {
            case "rifle":
            case "r556":
                caliber = CasingCaliber.R556;
                return true;
            case "shotgun":
            case "sg":
                caliber = CasingCaliber.Sg;
                return true;
            case "heavy":
            case "b50":
            case ".50":
                caliber = CasingCaliber.B50;
                return true;
            default:
                caliber = CasingCaliber.None;
                return false;
        }
    }

    private static WeaponData FindWeaponData(string dataAssetName)
    {
        var guids = AssetDatabase.FindAssets("t:WeaponData", new[] { WeaponRoot });
        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var asset = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            if (asset != null && MatchesName(asset.name, path, dataAssetName)) return asset;
        }

        return null;
    }

    private static bool MatchesName(string assetName, string path, string requested)
    {
        if (string.Equals(assetName, requested, StringComparison.OrdinalIgnoreCase)) return true;
        return string.Equals(System.IO.Path.GetFileNameWithoutExtension(path), requested,
            StringComparison.OrdinalIgnoreCase);
    }

    private static WeaponSystem FindWeapons(Transform player)
    {
        var weapons = player.GetComponent<WeaponSystem>();
        return weapons != null ? weapons : player.GetComponentInChildren<WeaponSystem>(true);
    }

    private static Transform FindPlayer()
    {
        var manager = UnitManager.Instance;
        var unit = manager != null ? manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player) : null;
        return unit != null ? unit.transform : null;
    }

    private static bool GameplayActive()
    {
        if (!GameManager.HasInstance) return false;
        var state = GameManager.Instance.CurrentState;
        return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
    }

    private static float DistanceToListener(Vector3 position)
    {
        var listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
        for (var i = 0; i < listeners.Length; i++)
        {
            if (listeners[i].isActiveAndEnabled) return (listeners[i].transform.position - position).magnitude;
        }

        return -1f;
    }

    private static string V(Vector3 value)
    {
        return "(" + F(value.x) + "," + F(value.y) + "," + F(value.z) + ")";
    }

    private static string F(float value)
    {
        return value.ToString("0.000", CultureInfo.InvariantCulture);
    }
}
