// Play-mode only: proves the v3k firearm cues against the REAL WeaponSystem on the player's unit. Equip() loads an
// existing WeaponData asset by name (Editor AssetDatabase lookup; this probe runs in the Editor), remembers the
// previous weapon, and calls WeaponSystem.EquipWeapon. FireOnce() marks SfxPlaybackLog, calls TryFireAt 5 m ahead
// and records the result; Check() reads the log since that mark. One FireOnce per step: a second press needs a
// later frame. Restore() puts the previous weapon back. The probe never publishes a weapon event itself. ASCII only.
using System;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Zombera.Audio;
using Zombera.Combat;
using Zombera.Data;

public static class GunSfxProbe
{
    private const float MatchRadius = 3f;
    private const float AimDistance = 5f;
    private const float FarAimDistance = 25f;
    private const string WeaponRoot = "Assets/01_Game/05_Combat/Weapons";

    // run_script compiles a fresh assembly per call, so plain statics would reset between steps. SessionState survives.
    private const string KeyPrefix = "GunSfxProbe.";
    private static float _markTime { get => SessionState.GetFloat(KeyPrefix + "mark", 0f); set => SessionState.SetFloat(KeyPrefix + "mark", value); }
    private static int _shotsAtMark { get => SessionState.GetInt(KeyPrefix + "atMark", 0); set => SessionState.SetInt(KeyPrefix + "atMark", value); }
    private static int _shotsFired { get => SessionState.GetInt(KeyPrefix + "fired", 0); set => SessionState.SetInt(KeyPrefix + "fired", value); }
    private static int _lastFireFrame { get => SessionState.GetInt(KeyPrefix + "frame", -1); set => SessionState.SetInt(KeyPrefix + "frame", value); }
    private static bool _hasPrevious { get => SessionState.GetBool(KeyPrefix + "hasPrev", false); set => SessionState.SetBool(KeyPrefix + "hasPrev", value); }
    private static string _previousName { get => SessionState.GetString(KeyPrefix + "prev", string.Empty); set => SessionState.SetString(KeyPrefix + "prev", value); }

    public static string Equip(string dataAssetName)
    {
        if (!Application.isPlaying) return "not in play mode";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        var weapons = FindWeapons(player);
        if (weapons == null) return "no WeaponSystem on the player unit";
        if (string.IsNullOrEmpty(dataAssetName)) return "no data asset name";

        var data = FindWeaponData(dataAssetName);
        if (data == null) return "weapon data not found: " + dataAssetName;

        // Keep the ORIGINAL weapon across repeated Equip calls so Restore always returns to it.
        if (!_hasPrevious)
        {
            _previousName = weapons.EquippedWeapon != null ? weapons.EquippedWeapon.name : string.Empty;
            _hasPrevious = true;
        }

        weapons.EquipWeapon(data);
        return "Equipped " + data.name + " HasFirearmEquipped=" + weapons.HasFirearmEquipped +
               " LoadedRounds=" + weapons.LoadedRounds + " ReserveRounds=" + weapons.ReserveRounds;
    }

    public static string FireOnce()
    {
        return FireAt(AimDistance);
    }

    /// <summary>For the RPR: its blast radius is 6 m and hurts the shooter, so aim well clear of the player.</summary>
    public static string FireFar()
    {
        return FireAt(FarAimDistance);
    }

    private static string FireAt(float distance)
    {
        if (!Application.isPlaying) return "not in play mode";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        var weapons = FindWeapons(player);
        if (weapons == null) return "no WeaponSystem on the player unit";
        if (!weapons.HasFirearmEquipped) return "no firearm equipped (call Equip first)";
        if (Time.frameCount == _lastFireFrame) return "one FireOnce per step (wait a later frame)";

        _lastFireFrame = Time.frameCount;
        _markTime = Time.time;
        _shotsAtMark = _shotsFired;

        var aim = player.position + player.forward * distance;
        var fired = weapons.TryFireAt(aim, true);
        if (fired) _shotsFired++;
        return "FireOnce fired=" + fired + " loaded=" + weapons.LoadedRounds + " reserve=" + weapons.ReserveRounds +
               " t=" + Time.time.ToString("0.000", CultureInfo.InvariantCulture);
    }

    public static string Reload()
    {
        if (!Application.isPlaying) return "not in play mode";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        var weapons = FindWeapons(player);
        if (weapons == null) return "no WeaponSystem on the player unit";

        var started = weapons.TryReload();
        return "Reload started=" + started + " IsReloading=" + weapons.IsReloading +
               " loaded=" + weapons.LoadedRounds + " reserve=" + weapons.ReserveRounds;
    }

    public static string Drain()
    {
        if (!Application.isPlaying) return "not in play mode";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        var weapons = FindWeapons(player);
        if (weapons == null) return "no WeaponSystem on the player unit";
        if (!weapons.HasFirearmEquipped) return "no firearm equipped (call Equip first)";

        // Public API: RestoreAmmo clamps and writes the live magazine, so this empties it without firing.
        weapons.RestoreAmmo(0);
        return "Drain loaded=" + weapons.LoadedRounds + " reserve=" + weapons.ReserveRounds;
    }

    public static string Check(string expectedCueId)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (string.IsNullOrEmpty(expectedCueId)) return "FAIL no expected cue id";
        var player = FindPlayer();
        if (player == null) return "FAIL no player unit";

        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var count = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var fire = 0;
        var impacts = 0;
        var reload = 0;
        var dry = 0;
        var explosions = 0;
        var cueHits = 0;
        var worstDistance = 0f;
        var listenerDistance = 0f;
        for (var i = 0; i < count; i++)
        {
            var entry = buffer[i];
            if (entry.Time < _markTime) continue;
            if (IsFireCue(entry.CueId)) fire++;
            if (IsImpactCue(entry.CueId)) impacts++;
            if (IsReloadCue(entry.CueId)) reload++;
            if (entry.CueId == "Gun.DryFire") dry++;
            if (entry.CueId == "Gun.Explosion") explosions++;
            if (entry.CueId != expectedCueId) continue;

            cueHits++;
            listenerDistance = Mathf.Max(listenerDistance, DistanceToListener(entry.Position));
            var distance = (entry.Position - player.position).magnitude;
            if (distance > worstDistance) worstDistance = distance;
        }

        var shots = _shotsFired - _shotsAtMark;
        // The blast is authored at the impact/max-range Point, not at the shooter: its distance from the
        // player is expected to exceed MatchRadius (up to the RPR's 130 m range), so only the count is gated.
        var distanceOk = expectedCueId == "Gun.Explosion" || worstDistance <= MatchRadius;
        var pass = shots > 0 && fire == shots && cueHits == fire && distanceOk;
        return (pass ? "PASS" : "FAIL") + " fired=" + fire + " impacts=" + impacts + " reload=" + reload +
               " dry=" + dry + " explosions=" + explosions + " cue=" + expectedCueId +
               " distToPlayer=" + worstDistance.ToString("0.0", CultureInfo.InvariantCulture) +
               " listenerDist=" + listenerDistance.ToString("0.0", CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Empty-magazine proof: call FireOnce() on an empty magazine, then Reload(), then wait past the reload
    ///     time before calling this. PASS means exactly one dry fire and exactly one Started + one Completed cue
    ///     were actually played since the FireOnce mark. A culled cue never reaches SfxPlaybackLog, so this is
    ///     the "was it heard" check, not just a request check.
    /// </summary>
    public static string CheckEmpty()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (_markTime <= 0f) return "FAIL no mark (call FireOnce first)";

        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var count = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var dry = 0;
        var started = 0;
        var completed = 0;
        var listenerDistance = 0f;
        for (var i = 0; i < count; i++)
        {
            var entry = buffer[i];
            if (entry.Time < _markTime) continue;
            if (entry.CueId == "Gun.DryFire") dry++;
            if (entry.CueId == "Gun.Reload" || entry.CueId == "Gun.ReloadShotgun") started++;
            if (entry.CueId.StartsWith("Gun.")) listenerDistance = Mathf.Max(listenerDistance, DistanceToListener(entry.Position));
            if (entry.CueId == "Gun.ReloadDone" || entry.CueId == "Gun.Pump") completed++;
        }

        var reload = started + completed;
        var pass = dry == 1 && started == 1 && completed == 1;
        return (pass ? "PASS" : "FAIL") + " dry=" + dry + " reload=" + reload +
               " started=" + started + " completed=" + completed +
               " listenerDist=" + listenerDistance.ToString("0.0", CultureInfo.InvariantCulture);
    }

    public static string Restore()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!_hasPrevious) return "nothing to restore (call Equip first)";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        var weapons = FindWeapons(player);
        if (weapons == null) return "no WeaponSystem on the player unit";

        var previousName = _previousName;
        var previous = previousName.Length > 0 ? FindWeaponData(previousName) : null;
        weapons.EquipWeapon(previous);
        var matches = ReferenceEquals(weapons.EquippedWeapon, previous);
        _previousName = string.Empty;
        _hasPrevious = false;
        _shotsFired = 0;
        _shotsAtMark = 0;
        _markTime = 0f;
        return "Restored " + previousName + " matches=" + matches + " HasFirearmEquipped=" +
               weapons.HasFirearmEquipped;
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

    private static bool IsFireCue(string cueId)
    {
        return cueId == "Gunshot" || cueId == "Gun.PistolFire" || cueId == "Gun.ShotgunFire" ||
               cueId == "Gun.SuppressedFire";
    }

    private static bool IsImpactCue(string cueId)
    {
        return cueId == "Bullet.ImpactWorld" || cueId == "Bullet.ImpactFlesh";
    }

    private static bool IsReloadCue(string cueId)
    {
        return cueId == "Gun.Reload" || cueId == "Gun.ReloadShotgun" || cueId == "Gun.ReloadDone" ||
               cueId == "Gun.Pump";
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
        var manager = Zombera.Systems.UnitManager.Instance;
        var unit = manager != null ? manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player) : null;
        return unit != null ? unit.transform : null;
    }
}
