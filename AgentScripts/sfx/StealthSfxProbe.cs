// Play-mode only: proves the v3n stealth cues reach the REAL SfxGameplayBridge and SfxService. Fire() publishes
// one StealthActionEvent (the exact Kind/Phase/Success the bridge selects on) through CoreEventBus.PublishGlobal at
// the player's position; the real bridge and real SfxService decide whether it plays. Check() reads
// SfxPlaybackLog since that mark. PASS = exactly one play of the cue and listenerDist >= 13 m. The probe never
// runs a real takedown/pickpocket: those mutate units, AI, crime and witnesses, and the only StealthActionEvent
// subscriber in Assets is the SFX bridge, so publishing the event is the safe path. ASCII only.
using System;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using Zombera.AI.Perception.Actions;
using Zombera.Audio;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

public static class StealthSfxProbe
{
    private const float MinListenerDistance = 13f;

    // run_script compiles a fresh assembly per call, so plain statics would reset between steps. SessionState survives.
    private const string KeyPrefix = "StealthSfxProbe.";
    private static float _markTime { get => SessionState.GetFloat(KeyPrefix + "mark", 0f); set => SessionState.SetFloat(KeyPrefix + "mark", value); }

    /// <summary>
    ///     Publishes the real event that selects <paramref name="cueId" />. Actor stays null: the bridge then
    ///     selects the same cue (KnifeStab needs success, Choke needs only Start, Fumble needs Resolved+failure)
    ///     and no gameplay system reads StealthActionEvent.
    /// </summary>
    public static string Fire(string cueId)
    {
        if (!Application.isPlaying) return "not in play mode";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        if (!TryBuild(cueId, out var stealthEvent)) return "unknown cue: " + cueId;
        if (!GameplayActive()) return "not in a gameplay state";
        if (!CoreEventBus.HasInstance) return "no CoreEventBus";
        if (SfxService.Instance == null) return "no SfxService";

        stealthEvent.Position = player.position;
        _markTime = Time.time;
        CoreEventBus.PublishGlobal(stealthEvent);

        var bus = CoreEventBus.Instance;
        return "Fired " + cueId + " kind=" + stealthEvent.Kind + " phase=" + stealthEvent.Phase +
               " success=" + stealthEvent.Success + " tag=stealth." + cueId +
               " pos=" + Format(player.position) + " queued=" + (bus != null && bus.UseQueuedMode) +
               " t=" + Time.time.ToString("0.000", CultureInfo.InvariantCulture);
    }

    /// <summary>Reads SfxPlaybackLog since the Fire mark. A culled cue never reaches the log, so this is the heard check.</summary>
    public static string Check(string cueId)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (string.IsNullOrEmpty(cueId)) return "FAIL no cue id";
        if (_markTime <= 0f) return "FAIL no mark (call Fire first)";

        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var count = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var played = 0;
        var listenerDistance = -1f;
        var tag = string.Empty;
        for (var i = 0; i < count; i++)
        {
            var entry = buffer[i];
            if (entry.Time < _markTime || entry.CueId != cueId) continue;
            played++;
            tag = entry.SourceTag;
            listenerDistance = Mathf.Max(listenerDistance, DistanceToListener(entry.Position));
        }

        var pass = played == 1 && listenerDistance >= MinListenerDistance;
        return (pass ? "PASS" : "FAIL") + " played=" + played + " cue=" + cueId +
               " listenerDist=" + listenerDistance.ToString("0.0", CultureInfo.InvariantCulture) +
               " tag=" + (tag.Length > 0 ? tag : "-");
    }

    private static bool TryBuild(string cueId, out StealthActionEvent stealthEvent)
    {
        stealthEvent = default;
        stealthEvent.Actor = null;
        stealthEvent.Target = null;
        switch (cueId)
        {
            case "Pickpocket.Fumble":
                stealthEvent.Kind = StealthActionKind.Pickpocket;
                stealthEvent.Phase = StealthActionPhase.Resolved;
                stealthEvent.Success = false;
                return true;
            case "Takedown.Choke":
                stealthEvent.Kind = StealthActionKind.TakedownKnockout;
                stealthEvent.Phase = StealthActionPhase.Start;
                stealthEvent.Success = false;
                return true;
            case "Takedown.KnifeStab":
                stealthEvent.Kind = StealthActionKind.TakedownAssassinate;
                stealthEvent.Phase = StealthActionPhase.Resolved;
                stealthEvent.Success = true;
                return true;
            default:
                return false;
        }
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

    private static string Format(Vector3 value)
    {
        return "(" + value.x.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.y.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.z.ToString("0.0", CultureInfo.InvariantCulture) + ")";
    }

    private static Transform FindPlayer()
    {
        var manager = UnitManager.Instance;
        var unit = manager != null ? manager.FindFirstUnitByRole(UnitRole.Player) : null;
        return unit != null ? unit.transform : null;
    }
}
