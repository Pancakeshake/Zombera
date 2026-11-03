// Play-mode only: proves the v3v VFX impact sink and the one-voice rule against the real bridge. State() reads
// VfxService's sink/listener; Hit() publishes one WeaponHitEvent 5 m ahead of the player and then calls the
// installed VFX sink with the same id at the same point in the same frame; HitOnly() publishes the event alone;
// Count() reports the impact-tagged SfxService voices since that arm. Statics reset between run_script calls, so
// every cross-step value lives in SessionState. Read-only for saves, settings and scenes. ASCII only.
using System;
using System.Globalization;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.Audio;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Systems;
using Zombera.Vfx;

public static class ImpactSinkProbe
{
    private const float AimDistance = 5f;
    private const string KeyPrefix = "ImpactSinkProbe.";
    private const string ImpactWorldTag = "weapon.Bullet.ImpactWorld";
    private const string ImpactFleshTag = "weapon.Bullet.ImpactFlesh";

    private static float _markTime
    {
        get => SessionState.GetFloat(KeyPrefix + "mark", 0f);
        set => SessionState.SetFloat(KeyPrefix + "mark", value);
    }

    private static string _armLabel
    {
        get => SessionState.GetString(KeyPrefix + "arm", string.Empty);
        set => SessionState.SetString(KeyPrefix + "arm", value);
    }

    /// <summary>Is VfxService.SoundSink the bridge's sink, and is a footstep listener installed?</summary>
    public static string State()
    {
        if (!Application.isPlaying) return "not in play mode";
        var bridge = UnityEngine.Object.FindFirstObjectByType<SfxGameplayBridge>();
        var bridgeSink = ReadSink(bridge);
        var current = VfxService.SoundSink;
        var isBridge = bridgeSink != null && ReferenceEquals(current, bridgeSink);
        var listener = VfxService.FootstepListener;
        return "sink=" + TypeName(current) + " sinkIsBridge=" + isBridge +
               " bridgeSink=" + TypeName(bridgeSink) + " footstepListener=" + TypeName(listener);
    }

    /// <summary>One WeaponHitEvent plus one same-frame sink call, both at the same point 5 m ahead.</summary>
    public static string Hit(string cueId)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (string.IsNullOrEmpty(cueId)) return "FAIL no cue id";
        var sink = VfxService.SoundSink;
        if (sink == null) return "FAIL no VfxService.SoundSink (call State first)";
        if (!CoreEventBus.HasInstance) return "FAIL no CoreEventBus";
        if (!TryAimPoint(out var point)) return "FAIL no player unit";

        _markTime = Time.time;
        _armLabel = cueId;
        CoreEventBus.PublishGlobal(new WeaponHitEvent { Point = point, HitUnit = true });
        sink.PlayImpactSound(cueId, point);
        return "Hit cueId=" + cueId + " point=" + V(point) + " sink=" + sink.GetType().Name +
               " t=" + F(Time.time);
    }

    /// <summary>One WeaponHitEvent alone; the end-of-frame flush must play its own flesh cue.</summary>
    public static string HitOnly()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!CoreEventBus.HasInstance) return "FAIL no CoreEventBus";
        if (!TryAimPoint(out var point)) return "FAIL no player unit";

        _markTime = Time.time;
        _armLabel = "own";
        CoreEventBus.PublishGlobal(new WeaponHitEvent { Point = point, HitUnit = true });
        return "HitOnly point=" + V(point) + " t=" + F(Time.time);
    }

    /// <summary>Impact-tagged voices played since the arm; must be exactly one.</summary>
    public static string Count()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (_markTime <= 0f) return "FAIL no mark (call Hit or HitOnly first)";

        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var entries = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var voices = 0;
        var cue = "none";
        var tag = "none";
        for (var i = 0; i < entries; i++)
        {
            var entry = buffer[i];
            if (entry.Time < _markTime || !IsImpactTag(entry.SourceTag)) continue;
            voices++;
            cue = entry.CueId;
            tag = entry.SourceTag;
        }

        var pass = voices == 1;
        return (pass ? "PASS" : "FAIL") + " count=" + voices + " cue=" + cue + " tag=" + tag +
               " arm=" + _armLabel + " expected=1";
    }

    private static bool TryAimPoint(out Vector3 point)
    {
        point = default;
        var manager = UnitManager.Instance;
        var unit = manager != null ? manager.FindFirstUnitByRole(UnitRole.Player) : null;
        if (unit == null) return false;
        point = unit.transform.position + unit.transform.forward * AimDistance;
        return true;
    }

    private static object ReadSink(SfxGameplayBridge bridge)
    {
        if (bridge == null) return null;
        var field = typeof(SfxGameplayBridge).GetField("_impactSink",
            BindingFlags.Instance | BindingFlags.NonPublic);
        return field != null ? field.GetValue(bridge) : null;
    }

    private static bool IsImpactTag(string tag)
    {
        return string.Equals(tag, ImpactWorldTag, StringComparison.Ordinal) ||
               string.Equals(tag, ImpactFleshTag, StringComparison.Ordinal);
    }

    private static string TypeName(object value)
    {
        return value != null ? value.GetType().Name : "null";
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
