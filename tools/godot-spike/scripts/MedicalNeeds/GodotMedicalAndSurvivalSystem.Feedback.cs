// GodotMedicalAndSurvivalSystem.Feedback.cs — L17 zero-allocation stamina pacing,
// bandaged recovery progression, and bleeding/bandaging/stamina/hunger/thirst visual feedback cues.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMedicalAndSurvivalSystem
    {
        public const float BandagePulseDurationSec = 1.6f;
        public const float BaseStaminaRegenPerSec = 14.5f;

        private MedicalFeedbackCue _feedbackCue;
        private float _feedbackPulseClock;

        public MedicalFeedbackCue FeedbackCue => _feedbackCue;

        public void DrainStamina(float amount, float regenDelaySec = 0.45f)
        {
            if (amount <= 0f) return;
            _needs.Stamina = Mathf.Clamp(_needs.Stamina - amount, 0f, 100f);
            _needs.StaminaRegenDelaySec = MathF.Max(_needs.StaminaRegenDelaySec, MathF.Max(0f, regenDelaySec));
            RefreshFeedbackCue();
        }

        private void StepStaminaAndBandagedRecovery(float dt, float hours)
        {
            _feedbackPulseClock += dt;
            if (_needs.BandageFeedbackSec > 0f)
                _needs.BandageFeedbackSec = MathF.Max(0f, _needs.BandageFeedbackSec - dt);

            var bleedingCount = CountActivelyBleedingZones();
            var effectiveCap = ComputeEffectiveStaminaCap(bleedingCount);
            var regenRate = ComputeStaminaRegenRate(bleedingCount);

            if (_needs.StaminaRegenDelaySec > 0f)
            {
                _needs.StaminaRegenDelaySec = MathF.Max(0f, _needs.StaminaRegenDelaySec - dt);
            }
            else if (_needs.Stamina < effectiveCap)
            {
                _needs.Stamina = MathF.Min(effectiveCap, _needs.Stamina + regenRate * dt);
            }
            else if (_needs.Stamina > effectiveCap)
            {
                _needs.Stamina = MathF.Max(effectiveCap, _needs.Stamina - 6.0f * dt);
            }

            // Steady recovery pacing on bandaged clean zones when fed & hydrated.
            if (hours > 0f && _needs.Hunger >= 45f && _needs.Thirst >= 45f)
            {
                for (var i = 0; i < ZoneCount; i++)
                {
                    var z = _zones[i];
                    if (!z.Bandaged || z.IsActivelyBleeding || z.Has(MedicalCondition.Infected) || z.Has(MedicalCondition.ZombieBite))
                        continue;
                    if (z.Hp < 100f) z.Hp = MathF.Min(100f, z.Hp + 2.2f * hours);
                }
            }

            RefreshFeedbackCue(bleedingCount, effectiveCap, regenRate);
        }

        private void RefreshFeedbackCue()
        {
            var bleedingCount = CountActivelyBleedingZones();
            RefreshFeedbackCue(bleedingCount, ComputeEffectiveStaminaCap(bleedingCount), ComputeStaminaRegenRate(bleedingCount));
        }

        private void RefreshFeedbackCue(int bleedingCount, float effectiveCap, float regenRate)
        {
            var bloodLoss01 = Math.Clamp(_vitals.BloodLost / 100f, 0f, 1f);
            var bleedBase = bleedingCount > 0 ? Math.Clamp(0.45f + 0.22f * bleedingCount + bloodLoss01 * 0.35f, 0f, 1f) : 0f;
            var heartbeat = 0.78f + 0.22f * MathF.Sin(_feedbackPulseClock * 5.8f);
            var bleedIntensity = bleedBase * heartbeat;

            var bandagingPulse = Math.Clamp(_needs.BandageFeedbackSec / BandagePulseDurationSec, 0f, 1f);
            var staminaLow = Math.Clamp((32f - _needs.Stamina) / 32f, 0f, 1f);
            var hungerWarn = Math.Clamp((32f - _needs.Hunger) / 32f, 0f, 1f);
            var thirstWarn = Math.Clamp((32f - _needs.Thirst) / 32f, 0f, 1f);
            var hypo = Math.Clamp((35.5f - _needs.BodyTempC) / 2.5f, 0f, 1f);

            var alert = ResolvePriorityAlert(bleedingCount, hypo, thirstWarn, hungerWarn, staminaLow, bandagingPulse);
            var vignette = ComputeVignetteAlpha(alert, bleedIntensity, bandagingPulse, staminaLow, hungerWarn, thirstWarn, hypo);

            _feedbackCue = new MedicalFeedbackCue
            {
                BleedingIntensity01 = bleedIntensity,
                BandagingPulse01 = bandagingPulse,
                StaminaLow01 = staminaLow,
                HungerWarn01 = hungerWarn,
                ThirstWarn01 = thirstWarn,
                Hypothermia01 = hypo,
                EffectiveStaminaCap = effectiveCap,
                StaminaRegenPerSec = regenRate,
                ActiveAlert = alert,
                VignetteAlpha = vignette
            };
        }

        private int CountActivelyBleedingZones()
        {
            var count = 0;
            for (var i = 0; i < ZoneCount; i++)
                if (_zones[i].IsActivelyBleeding) count++;
            return count;
        }

        private float ComputeEffectiveStaminaCap(int bleedingCount)
        {
            var cap = 100f;
            if (_needs.Fatigue > 30f) cap -= (_needs.Fatigue - 30f) * 0.45f;
            if (_needs.Hunger < 35f) cap -= (35f - _needs.Hunger) * 0.50f;
            if (_needs.Thirst < 35f) cap -= (35f - _needs.Thirst) * 0.65f;
            if (bleedingCount > 0) cap -= 14f * bleedingCount;
            return Math.Clamp(cap, 25f, 100f);
        }

        private float ComputeStaminaRegenRate(int bleedingCount)
        {
            var rate = BaseStaminaRegenPerSec;
            if (_needs.Hunger < 35f) rate *= 0.55f;
            else if (_needs.Hunger < 55f) rate *= 0.80f;
            if (_needs.Thirst < 35f) rate *= 0.45f;
            else if (_needs.Thirst < 55f) rate *= 0.78f;
            if (_needs.Fatigue > 70f) rate *= 0.50f;
            if (bleedingCount > 0) rate *= 0.35f;
            return MathF.Max(1.2f, rate);
        }

        private MedicalAlertKind ResolvePriorityAlert(
            int bleedingCount, float hypo, float thirstWarn, float hungerWarn, float staminaLow, float bandagingPulse)
        {
            if (bleedingCount > 0) return MedicalAlertKind.Bleeding;
            for (var i = 0; i < ZoneCount; i++)
                if (_zones[i].Has(MedicalCondition.ZombieBite) || _zones[i].Has(MedicalCondition.Infected))
                    return MedicalAlertKind.Infected;
            for (var i = 0; i < ZoneCount; i++)
                if (_zones[i].Has(MedicalCondition.Fracture) && !_zones[i].Splinted)
                    return MedicalAlertKind.Fracture;
            if (hypo > 0.2f) return MedicalAlertKind.Hypothermic;
            if (thirstWarn > 0.2f) return MedicalAlertKind.Dehydrated;
            if (hungerWarn > 0.2f) return MedicalAlertKind.Hungry;
            if (staminaLow > 0.2f) return MedicalAlertKind.StaminaLow;
            if (bandagingPulse > 0.05f) return MedicalAlertKind.Bandaging;
            return MedicalAlertKind.None;
        }

        private static float ComputeVignetteAlpha(
            MedicalAlertKind alert, float bleed, float bandage, float stamina, float hunger, float thirst, float hypo) => alert switch
        {
            MedicalAlertKind.Bleeding => Math.Clamp(bleed * 0.26f, 0.06f, 0.28f),
            MedicalAlertKind.Bandaging => Math.Clamp(bandage * 0.20f, 0f, 0.20f),
            MedicalAlertKind.Hypothermic => Math.Clamp(hypo * 0.22f, 0f, 0.22f),
            MedicalAlertKind.Dehydrated => Math.Clamp(thirst * 0.16f, 0f, 0.16f),
            MedicalAlertKind.Hungry => Math.Clamp(hunger * 0.15f, 0f, 0.15f),
            MedicalAlertKind.StaminaLow => Math.Clamp(stamina * 0.16f, 0f, 0.16f),
            MedicalAlertKind.Infected => 0.18f,
            MedicalAlertKind.Fracture => 0.14f,
            _ => 0f
        };
    }
}
