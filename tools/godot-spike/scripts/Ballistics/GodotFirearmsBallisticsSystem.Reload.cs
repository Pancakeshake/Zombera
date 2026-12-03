// GodotFirearmsBallisticsSystem.Reload.cs — Skill-scaled run-and-reload state machine,
// SimHost combat.reload synchronization without infinite re-trigger loops, Firearms Lv 1-100
// duration/movement scaling, and completion chamber-click audio cues.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Combat;
using Zombera.Combat.Firearms;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFirearmsBallisticsSystem
    {
        private const int DefaultFirearmsSkillLevel = 3;
        private const float RunningReloadThresholdMps = 0.35f;

        private static readonly string[] PistolReloadAnimClips = { "combat/KI_Gun_Reload", "combat/KI_Rifle_Reload", "Reload" };
        private static readonly string[] RifleReloadAnimClips = { "combat/KI_Rifle_Reload", "combat/KI_AR_Reload", "combat/KI_Gun_Reload", "Reload" };
        private static readonly Dictionary<string, JsonElement> EmptyReloadActionArgs = new();

        private double _reloadClockSec;
        private int _lastObservedOverlayReserve = -1;
        private string _lastObservedOverlayWeapon = "";
        private int _cachedSimFirearmsLevel;
        private bool _wasSimReloading;
        private bool _emptyMagAutoReloadLatch;
        private bool _inSelfTest;
        private float _simReloadPollTimer;

        public bool IsReloading => _slots != null && _slots[_equippedIdx].Reload.IsReloading;
        public float ReloadProgress01 => _slots != null && _slots[_equippedIdx].Reload.IsReloading
            ? _slots[_equippedIdx].Reload.Progress01(_reloadClockSec)
            : 0f;
        public int ActiveFirearmsSkillLevel { get; private set; } = DefaultFirearmsSkillLevel;
        public float ActiveReloadMoveSpeedMultiplier => IsReloading
            ? ComputeReloadMoveSpeedMultiplier(ActiveFirearmsSkillLevel)
            : 1.0f;
        public float ActiveReloadProgressRate { get; private set; } = 1.0f;
        public float LastReloadDurationSec { get; private set; }
        public bool ReloadAnimTriggered { get; private set; }
        public int ReloadAnimTriggerCount { get; private set; }
        public int ReloadCompletedCount { get; private set; }
        internal int? DebugFirearmsLevelOverride { get; set; }
        internal float? DebugMoveSpeedMpsOverride { get; set; }

        /// <summary>
        /// Scales base reload time by Firearms skill (Lv 1: 1.22x, Lv 10: 1.00x, Lv 50: 0.78x, Lv 100: 0.58x).
        /// </summary>
        public static float ComputeSkillScaledReloadSec(float baseSec, int firearmsLevel)
        {
            var safeBase = MathF.Max(0.40f, baseSec);
            var lvl = Math.Clamp(firearmsLevel, 1, 100);
            var mult = lvl <= 10
                ? 1.22f - ((lvl - 1) / 9f) * 0.22f
                : (lvl <= 50
                    ? 1.00f - ((lvl - 10) / 40f) * 0.22f
                    : 0.78f - ((lvl - 50) / 50f) * 0.20f);
            return MathF.Max(0.35f, safeBase * mult);
        }

        /// <summary>
        /// Gentle movement speed multiplier while reloading (0.70 at Lv 1 scaling smoothly up to 0.94 at Lv 100).
        /// </summary>
        public static float ComputeReloadMoveSpeedMultiplier(int firearmsLevel)
        {
            var t = (Math.Clamp(firearmsLevel, 1, 100) - 1) / 99f;
            return 0.70f + t * 0.24f;
        }

        /// <summary>
        /// Reload progress rate multiplier: 1.0x standing still, scaling gently down while running
        /// (0.82x at Lv 1 up to 0.98x at Lv 100) so run-and-reload always finishes cleanly.
        /// </summary>
        public static float ComputeReloadProgressRate(float moveSpeedMps, int firearmsLevel)
        {
            if (moveSpeedMps <= RunningReloadThresholdMps) return 1.0f;
            var moveBlend = Math.Clamp((moveSpeedMps - RunningReloadThresholdMps) / 3.65f, 0.25f, 1.0f);
            var skillT = (Math.Clamp(firearmsLevel, 1, 100) - 1) / 99f;
            var minMovingRate = 0.82f + skillT * 0.16f;
            return 1.0f - moveBlend * (1.0f - minMovingRate);
        }

        public bool TryReload()
        {
            if (_slots == null) return false;
            var slot = _slots[_equippedIdx];
            if (slot.IsJammed) { slot.IsJammed = false; return true; }
            if (slot.Reload.IsReloading) return false;

            if (!_inSelfTest) RefreshCachedSimFirearmsLevel();
            var firearmsLvl = ResolvePlayerFirearmsLevel();
            ActiveFirearmsSkillLevel = firearmsLvl;
            var dur = ComputeSkillScaledReloadSec(slot.Profile.ReloadSec, firearmsLvl);

            var ov = !_inSelfTest ? _host?.LastFrame?.PlaytestOverlay : null;
            if (ov != null && ov.MagCapacity > 0 && !IsLikelyMeleeWeaponName(ov.EquippedWeapon ?? ""))
                return TryStartOverlaySyncedReload(slot, ov, dur);

            if (!slot.Reload.TryStart(_reloadClockSec, dur)) return false;
            LastReloadDurationSec = dur;
            NotifyReloadStarted(slot.Profile, dur);
            return true;
        }

        private bool TryStartOverlaySyncedReload(WeaponSlot slot, PlaytestFrameOverlayDto ov, float dur)
        {
            if (ov.MagRounds >= ov.MagCapacity || ov.ReserveRounds <= 0) return false;
            var sim = _host?.SimHost;
            if (sim != null)
            {
                if (_wasSimReloading) return false;
                if (!TryDispatchSimReload(sim)) return false;
                _wasSimReloading = true;
                _simReloadPollTimer = 0.08f;
            }

            EnsureLocalMagazineCanReload(slot, ov.ReserveRounds);
            if (!slot.Reload.TryStart(_reloadClockSec, dur)) return false;
            LastReloadDurationSec = dur;
            NotifyReloadStarted(slot.Profile, dur);
            return true;
        }

        private bool TryDispatchSimReload(GameSimWorldHost sim)
        {
            try
            {
                var res = sim.ExecutePlaytestAction(new PlaytestActionRequest { Action = "combat.reload", Args = EmptyReloadActionArgs });
                return res != null && (res.Ok || res.State?.Combat?.IsReloading == true);
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureLocalMagazineCanReload(WeaponSlot slot, int overlayReserve)
        {
            if (slot.Magazine.IsFull) slot.Magazine.TryConsumeRound();
            if (slot.Magazine.Reserve <= 0 && overlayReserve > 0) slot.Magazine.AddReserve(overlayReserve);
        }

        private BallisticsFireResult HandleEmptyTrigger(WeaponSlot slot, float coneDeg)
        {
            var attempt = EmptyMagazineResponse.ShouldAttemptReload(true, slot.Magazine.IsFull, slot.Reload.IsReloading, slot.Magazine.Reserve);
            var reloaded = false;
            if (attempt)
            {
                var firearmsLvl = ResolvePlayerFirearmsLevel();
                ActiveFirearmsSkillLevel = firearmsLvl;
                var dur = ComputeSkillScaledReloadSec(slot.Profile.ReloadSec, firearmsLvl);
                reloaded = slot.Reload.TryStart(_reloadClockSec, dur);
                if (reloaded)
                {
                    LastReloadDurationSec = dur;
                    NotifyReloadStarted(slot.Profile, dur);
                }
            }

            var dry = EmptyMagazineResponse.ShouldPublishDryFire(reloaded, slot.Reload.IsReloading);
            if (dry) { DryClickCount++; _dryFlashTimer = 0.25f; }
            return new BallisticsFireResult(false, 0, dry, false, reloaded, 0f, 0, coneDeg);
        }

        private void TickReloadState(WeaponSlot slot, float stepDt, float playerSpeedMps)
        {
            var firearmsLvl = ResolvePlayerFirearmsLevel();
            ActiveFirearmsSkillLevel = firearmsLvl;
            ActiveReloadProgressRate = slot.Reload.IsReloading
                ? ComputeReloadProgressRate(playerSpeedMps, firearmsLvl)
                : 1.0f;

            if (slot.Reload.IsReloading)
            {
                _reloadClockSec += stepDt * ActiveReloadProgressRate;
                if (slot.Reload.Tick(_reloadClockSec))
                    NotifyReloadCompleted();
            }

            if (!_inSelfTest)
                SyncExternalReloadFromOverlay(slot, stepDt, firearmsLvl);
        }

        private void SyncExternalReloadFromOverlay(WeaponSlot slot, float dt, int firearmsLvl)
        {
            var ov = _host?.LastFrame?.PlaytestOverlay;
            if (ov == null || ov.MagCapacity <= 0 || IsLikelyMeleeWeaponName(ov.EquippedWeapon ?? ""))
            {
                ResetExternalReloadObservation();
                return;
            }

            var curWeapon = ov.EquippedWeapon ?? "";
            if (!string.Equals(curWeapon, _lastObservedOverlayWeapon, StringComparison.Ordinal))
            {
                _lastObservedOverlayWeapon = curWeapon;
                _emptyMagAutoReloadLatch = false;
                _wasSimReloading = false;
                _simReloadPollTimer = 0f;
            }

            var curMag = ov.MagRounds;
            var curReserve = ov.ReserveRounds;
            if (curMag > 0 || (_lastObservedOverlayReserve >= 0 && curReserve > _lastObservedOverlayReserve))
                _emptyMagAutoReloadLatch = false;

            var simReloading = PollSimReloading(curMag, ov.MagCapacity, dt);
            ApplyOverlayReloadTransition(slot, curMag, curReserve, firearmsLvl, ref simReloading);

            _wasSimReloading = simReloading;
            _lastObservedOverlayReserve = curReserve;
        }

        private void ApplyOverlayReloadTransition(WeaponSlot slot, int curMag, int curReserve, int firearmsLvl, ref bool simReloading)
        {
            if (simReloading && !_wasSimReloading)
            {
                if (slot.Reload.IsReloading) return;
                var dur = ComputeSkillScaledReloadSec(slot.Profile.ReloadSec, firearmsLvl);
                EnsureLocalMagazineCanReload(slot, curReserve);
                if (!slot.Reload.TryStart(_reloadClockSec, dur)) return;
                LastReloadDurationSec = dur;
                NotifyReloadStarted(slot.Profile, dur);
                return;
            }

            if (!simReloading && _wasSimReloading)
            {
                if (slot.Reload.IsReloading)
                {
                    _reloadClockSec += MathF.Max(LastReloadDurationSec, slot.Profile.ReloadSec) + 0.5f;
                    if (slot.Reload.Tick(_reloadClockSec)) NotifyReloadCompleted();
                }
                else
                {
                    ClearReloadVisualState();
                }
                return;
            }

            if (curMag == 0 && curReserve > 0 && !slot.Reload.IsReloading && !simReloading && !_emptyMagAutoReloadLatch)
            {
                _emptyMagAutoReloadLatch = true;
                if (TryReload()) simReloading = _wasSimReloading;
            }
        }

        private bool PollSimReloading(int magRounds, int magCapacity, float dt)
        {
            if (magRounds >= magCapacity) { _simReloadPollTimer = 0f; return false; }
            _simReloadPollTimer -= dt;
            if (_simReloadPollTimer > 0f) return _wasSimReloading;
            _simReloadPollTimer = 0.20f;
            var combat = _host?.SimHost?.GetPlaytestState()?.Combat;
            if (combat?.SkillLevels != null && combat.SkillLevels.TryGetValue("Firearms", out var lvl) && lvl >= 1f)
                _cachedSimFirearmsLevel = Math.Clamp((int)MathF.Round(lvl), 1, 100);
            return combat?.IsReloading == true;
        }

        private void RefreshCachedSimFirearmsLevel()
        {
            var skills = _host?.SimHost?.GetPlaytestState()?.Combat?.SkillLevels;
            if (skills != null && skills.TryGetValue("Firearms", out var lvl) && lvl >= 1f)
                _cachedSimFirearmsLevel = Math.Clamp((int)MathF.Round(lvl), 1, 100);
        }

        private int ResolvePlayerFirearmsLevel()
        {
            if (DebugFirearmsLevelOverride.HasValue)
                return Math.Clamp(DebugFirearmsLevelOverride.Value, 1, 100);

            var jobs = _host?.SquadJobs;
            if (jobs != null && jobs.MemberCount > 0)
            {
                jobs.GetMemberSkillReadout("squad_0", 4, out var draftLvl, out _, out _, out _);
                var best = Math.Max(draftLvl, Math.Max(jobs.Level("squad_0", SquadSkill.Firearms), jobs.Level("player", SquadSkill.Firearms)));
                if (best > 1 || _cachedSimFirearmsLevel <= 0)
                    return Math.Clamp(best > 0 ? best : DefaultFirearmsSkillLevel, 1, 100);
            }

            return _cachedSimFirearmsLevel > 0 ? Math.Clamp(_cachedSimFirearmsLevel, 1, 100) : DefaultFirearmsSkillLevel;
        }

        private float ResolvePlayerMoveSpeedMps()
        {
            if (DebugMoveSpeedMpsOverride.HasValue) return MathF.Max(0f, DebugMoveSpeedMpsOverride.Value);
            var player = _host?.LastFrame?.Player;
            return player != null ? MathF.Max(0f, player.Speed) : 0f;
        }

        private void NotifyReloadStarted(FirearmBallisticsProfile profile, float reloadDurationSec)
        {
            ReloadAnimTriggered = true;
            ReloadAnimTriggerCount++;
            var dur = Math.Clamp(reloadDurationSec, 0.35f, 3.5f);
            if (_host?.Subsystems?.ActorSystem is GodotRealActorSystem realActors)
            {
                var isRifle = profile.FirearmClass is FirearmClass.Rifle or FirearmClass.Shotgun;
                realActors.TriggerOneShotActionClip(isRifle ? RifleReloadAnimClips : PistolReloadAnimClips, dur);
            }
            if (_host?.Subsystems?.GameplaySystem is GodotPlaytestController pt)
                pt.UnitBars?.TriggerLeaderAction("RELOADING", dur, new Color(0.98f, 0.78f, 0.24f, 0.96f));
            PlayReloadAudioCue("reload_click");
        }

        private void NotifyReloadCompleted()
        {
            ReloadCompletedCount++;
            ClearReloadVisualState();
            PlayReloadAudioCue("magazine_click");
        }

        private void ClearReloadVisualState()
        {
            if (_host?.Subsystems?.ActorSystem is GodotRealActorSystem realActors)
                realActors.ClearReloadOneShot();
        }

        private void PlayReloadAudioCue(string cue)
        {
            if (_inSelfTest) return;
            if (_host?.Subsystems?.GameplaySystem is not GodotPlaytestController pt || pt.AudioBridge == null) return;
            var playerRoot = _host.Subsystems.ActorSystem?.PlayerRoot;
            if (playerRoot != null && GodotObject.IsInstanceValid(playerRoot))
                pt.AudioBridge.PlaySpatialCue(cue, playerRoot.GlobalPosition + Vector3.Up * 1.2f);
            else
                pt.AudioBridge.PlayCue(cue);
        }

        private void ResetExternalReloadObservation()
        {
            _wasSimReloading = false;
            _emptyMagAutoReloadLatch = false;
            _simReloadPollTimer = 0f;
            _lastObservedOverlayReserve = -1;
            _lastObservedOverlayWeapon = "";
        }

        private void ResetReloadRuntimeState()
        {
            _reloadClockSec = 0.0;
            ActiveReloadProgressRate = 1.0f;
            LastReloadDurationSec = 0f;
            ResetExternalReloadObservation();
        }
    }
}
