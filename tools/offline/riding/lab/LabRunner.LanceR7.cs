// R7 lab scenarios: frame-rate tunnelling, the friendly refusal, the re-couch window and trample rules.
using System;
using Zombera.Riding;

namespace Zombera.RidingLab
{
    internal sealed partial class LabRunner
    {
        private ScenarioResult LanceTunnelling(int fps)
        {
            var result = New("lance-tunnelling", fps);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(1);
            var state = LabMath.Make(
                HorseGait.Gallop,
                effects.GallopTopSpeed,
                yawDegrees: 0f,
                z: LabConfig.LancePassStartZ);

            LanceRules.Tip(
                state.X,
                state.Z,
                state.YawDegrees,
                LabConfig.LanceTipRight,
                LabConfig.LanceTipForward,
                out var previousX,
                out var previousZ);

            var frameSeconds = 1f / Math.Max(1, fps);
            var hit = false;
            var frames = 0;
            var maxStep = 0f;

            for (var i = 0; i < 600 && !hit; i++)
            {
                HorseModel.Advance(ref state, default, tuning, in effects, in TerrainVerdict.Open, frameSeconds);
                frames++;

                LanceRules.Tip(
                    state.X,
                    state.Z,
                    state.YawDegrees,
                    LabConfig.LanceTipRight,
                    LabConfig.LanceTipForward,
                    out var tipX,
                    out var tipZ);

                maxStep = Math.Max(maxStep, (float)LabMath.Moved(previousX, previousZ, tipX, tipZ));
                hit = LanceRules.SweepHits(
                    previousX,
                    previousZ,
                    tipX,
                    tipZ,
                    LabConfig.LanceTunnellingTargetX,
                    LabConfig.LanceTunnellingTargetZ,
                    LabConfig.LanceRadius);

                previousX = tipX;
                previousZ = tipZ;
                if (state.Z > LabConfig.LancePassEndZ)
                {
                    break;
                }
            }

            result.Values["fps"] = fps;
            result.Values["frames"] = frames;
            result.Values["maxTipStep"] = maxStep;
            result.Values["hit"] = hit ? 1 : 0;
            Add(
                result,
                "lance.tunnelling.fps" + fps + ".gallop_target_hit",
                hit,
                "hit=" + hit + ", frames=" + frames + ", maxTipStep=" + LabMath.Fmt(maxStep)
                    + " m (radius " + LabMath.Fmt(LabConfig.LanceRadius) + " m)");
            // Only the coarse frame rates make the point test itself insufficient: at 60 fps a step is
            // shorter than the radius and a point check would pass by luck.
            if (fps <= 30)
            {
                Add(
                    result,
                    "lance.tunnelling.fps" + fps + ".step_exceeds_radius",
                    maxStep > LabConfig.LanceRadius,
                    "max step " + LabMath.Fmt(maxStep) + " m vs radius " + LabMath.Fmt(LabConfig.LanceRadius));
            }

            return result;
        }

        private ScenarioResult LanceFriendly()
        {
            var result = New("lance-friendly", 1);
            var friendlyRefused = !LanceRules.IsValidHit(true, false, false, false);
            var riderRefused = !LanceRules.IsValidHit(true, true, true, false);
            var deadRefused = !LanceRules.IsValidHit(false, false, true, false);
            var coolingRefused = !LanceRules.IsValidHit(true, false, true, true);
            var hostileAllowed = LanceRules.IsValidHit(true, false, true, false);

            result.Values["friendlyRefused"] = friendlyRefused ? 1 : 0;
            result.Values["riderRefused"] = riderRefused ? 1 : 0;
            result.Values["deadRefused"] = deadRefused ? 1 : 0;
            result.Values["coolingRefused"] = coolingRefused ? 1 : 0;
            result.Values["hostileAllowed"] = hostileAllowed ? 1 : 0;

            Add(
                result,
                "lance.friendly_and_squad_refused",
                friendlyRefused && riderRefused && deadRefused && coolingRefused && hostileAllowed,
                "friendly=" + friendlyRefused + ", rider=" + riderRefused + ", dead=" + deadRefused
                    + ", cooling=" + coolingRefused + ", hostile=" + hostileAllowed);
            return result;
        }

        private ScenarioResult LanceRecouch()
        {
            var result = New("lance-recouch", 1);
            var tuning = HorseTuning.Default();
            var state = new LanceState();
            var readyBefore = state.IsCouchReady;
            state.OnHit(tuning);
            var readyAfterHit = state.IsCouchReady;
            var canBeginWhileCooling = LanceRules.CanBeginCouch(true, true, state.IsCouchReady, tuning);
            state.Tick(tuning.LanceRecouchSeconds);
            var readyAfterWindow = state.IsCouchReady;
            var canBeginAfterWindow = LanceRules.CanBeginCouch(true, true, state.IsCouchReady, tuning);

            result.Values["recouchSeconds"] = tuning.LanceRecouchSeconds;
            result.Values["readyBefore"] = readyBefore ? 1 : 0;
            result.Values["readyAfterHit"] = readyAfterHit ? 1 : 0;
            result.Values["readyAfterWindow"] = readyAfterWindow ? 1 : 0;

            Add(
                result,
                "lance.recouch_window_refuses_then_opens",
                readyBefore && !readyAfterHit && !canBeginWhileCooling && readyAfterWindow && canBeginAfterWindow,
                "before=" + readyBefore + ", afterHit=" + readyAfterHit + ", afterWindow="
                    + readyAfterWindow + " (" + LabMath.Fmt(tuning.LanceRecouchSeconds) + " s)");
            return result;
        }

        /// <summary>
        ///     Two hits at a gallop with no braking: the first closes the couch, the 1.5 s window reopens it at
        ///     the same speed, and the second sweep reaches a different target.
        /// </summary>
        private ScenarioResult LanceGallopRecouch()
        {
            var result = New("lance-gallop-recouch", 1);
            var tuning = HorseTuning.Default();
            var effects = RidingSkillEffects.ForLevel(1);
            var state = new LanceState();
            var gallopSpeed = effects.GallopTopSpeed;

            var couchAtGallop = LanceRules.CanBeginCouch(true, true, state.IsCouchReady, tuning);
            var firstHit = LanceRules.SweepHits(0.6f, -1f, 0.6f, 1f, 0.6f, 0f, LabConfig.LanceRadius);

            state.OnHit(tuning);
            var couchDuringWindow = LanceRules.CanBeginCouch(true, true, state.IsCouchReady, tuning);
            var speedAfterHit = LanceModel.SpeedAfterHit(gallopSpeed, tuning);

            state.Tick(tuning.LanceRecouchSeconds);
            var couchAfterWindow = LanceRules.CanBeginCouch(true, true, state.IsCouchReady, tuning);
            var secondHit = LanceRules.SweepHits(0.6f, 20f, 0.6f, 21f, 0.6f, 20.5f, LabConfig.LanceRadius);
            var strikeAfterWindow = LanceRules.CanStrike(couchAfterWindow, speedAfterHit, tuning);

            result.Values["gallopSpeed"] = gallopSpeed;
            result.Values["speedAfterHit"] = speedAfterHit;
            result.Values["minimumStrikeSpeed"] = tuning.LanceMinimumSpeed;
            result.Values["firstHit"] = firstHit ? 1 : 0;
            result.Values["secondHit"] = secondHit ? 1 : 0;

            Add(
                result,
                "lance.gallop_couch_hit_recouch_hit_without_slowing",
                couchAtGallop && firstHit && !couchDuringWindow && couchAfterWindow && secondHit
                    && strikeAfterWindow && speedAfterHit >= tuning.LanceMinimumSpeed,
                "couch@" + LabMath.Fmt(gallopSpeed) + "=" + couchAtGallop
                    + ", hit1=" + firstHit + ", couchDuringWindow=" + couchDuringWindow
                    + ", couchAfter=" + LabMath.Fmt(tuning.LanceRecouchSeconds) + "s=" + couchAfterWindow
                    + ", hit2=" + secondHit + ", speedAfterHit=" + LabMath.Fmt(speedAfterHit)
                    + " >= min " + LabMath.Fmt(tuning.LanceMinimumSpeed));
            return result;
        }

        private ScenarioResult Trample()
        {
            var result = New("trample", 1);
            var tuning = HorseTuning.Default();
            var gallop = TrampleRules.CanTrample(HorseGait.Gallop, 13f, tuning);
            var canter = TrampleRules.CanTrample(HorseGait.Canter, 7.5f, tuning);
            var trot = TrampleRules.CanTrample(HorseGait.Trot, 4f, tuning);
            var front = TrampleRules.InFrontHalf(0.6f, 0.8f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f);
            var rear = !TrampleRules.InFrontHalf(0.6f, -0.8f, 0f, 0f, 0f, 0.45f, 1.1f, 0.3f);
            var gallopDamage = TrampleRules.Damage(13f, tuning);
            var canterDamage = TrampleRules.Damage(7.5f, tuning);
            var speedAfter = TrampleRules.SpeedAfterHit(10f, tuning);
            var friendlyRefused = !TrampleRules.IsValidHit(true, false, true, false);

            result.Values["gallopDamage"] = gallopDamage;
            result.Values["canterDamage"] = canterDamage;
            result.Values["speedAfterHit"] = speedAfter;
            result.Values["speedLossFraction"] = tuning.TrampleSpeedLossFraction;

            Add(
                result,
                "trample.gait_gate_and_front_half",
                gallop && canter && !trot && front && rear,
                "gallop=" + gallop + ", canter=" + canter + ", trot=" + trot + ", front=" + front
                    + ", rearRefused=" + rear);
            Add(
                result,
                "trample.speed_scaled_damage_and_ten_percent_loss",
                gallopDamage > canterDamage && Math.Abs(speedAfter - 9.0) <= 1e-5,
                "gallop " + LabMath.Fmt(gallopDamage) + " > canter " + LabMath.Fmt(canterDamage)
                    + ", 10 m/s -> " + LabMath.Fmt(speedAfter));
            Add(
                result,
                "trample.friendly_refused",
                friendlyRefused,
                "friendly refused=" + friendlyRefused);
            return result;
        }
    }
}
